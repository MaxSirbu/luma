using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32.SafeHandles;
using FileTime = System.Runtime.InteropServices.ComTypes.FILETIME;

namespace Luma;

internal static class DriveNative
{
    // WIN32_FIND_DATA exposes the reparse tag without opening file contents.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FindData
    {
        public uint Attributes;
        public FileTime Created, Accessed, Written;
        public uint SizeHigh, SizeLow, Tag, Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string ShortName;
    }
    private sealed class Search : SafeHandleZeroOrMinusOneIsInvalid
    {
        public Search() : base(true) { }
        protected override bool ReleaseHandle() => FindClose(handle);
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern Search FindFirstFileW(string name, out FindData data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool FindNextFileW(Search search, out FindData data);
    [DllImport("kernel32.dll")]
    private static extern bool FindClose(IntPtr search);

    internal readonly record struct Entry(string Name, uint Flags, uint Tag)
    {
        public bool Directory => (Flags & 0x10) != 0;
        public bool Reparse => (Flags & 0x400) != 0;
        public bool Cloud => Reparse && (Tag & 0xFFFF0FFF) == 0x9000001A;
        public bool Online => (Flags & (0x1000 | 0x40000 | 0x400000)) != 0;
    }

    public static IEnumerable<Entry> Find(string path, bool tolerateMissingPath = true)
    {
        using var search = FindFirstFileW(@"\\?\" + path, out var data);
        var error = Marshal.GetLastWin32Error();
        if (search.IsInvalid)
        {
            if (error == 2 || (tolerateMissingPath && error == 3)) yield break;
            throw new Win32Exception(error);
        }
        do
        {
            if (data.Name is not ("." or ".."))
                yield return new Entry(data.Name, data.Attributes, data.Tag);
        } while (FindNextFileW(search, out data));
        error = Marshal.GetLastWin32Error();
        if (error != 18) throw new Win32Exception(error);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TrustFile
    {
        public uint Size;
        [MarshalAs(UnmanagedType.LPWStr)] public string Path;
        public IntPtr Handle, Subject;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public uint Size;
        public IntPtr Policy, Callback;
        public uint UI, Revocation, Union;
        public IntPtr File;
        public uint StateAction;
        public IntPtr State, Url;
        public uint ProviderFlags, Context;
        public IntPtr Settings;
    }
    [DllImport("wintrust.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref TrustData data);

    [StructLayout(LayoutKind.Sequential)]
    private struct ProviderSigner
    {
        public uint Size;
        public FileTime VerifiedAt;
        public uint CertCount;
        public IntPtr Certificates;
        public uint Type;
        public IntPtr SignerInfo;
        public uint Error, CounterSigners;
        public IntPtr Counters, Chain;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ProviderCertPrefix
    {
        public uint Size;
        public IntPtr Certificate;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct PolicyStatus
    {
        public uint Size, Error;
        public int ChainIndex, ElementIndex;
        public IntPtr Details;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct PolicyOptions
    {
        public uint Size, Flags;
        public IntPtr Extra;
    }
    [DllImport("wintrust.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);
    [DllImport("wintrust.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr data, uint index, bool counter, uint counterIndex);
    [DllImport("crypt32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool CertVerifyCertificateChainPolicy(IntPtr policy, IntPtr chain, ref PolicyOptions options, ref PolicyStatus result);

    private static bool MicrosoftSigner(IntPtr state)
    {
        // Bind the publisher and root checks to the signer Windows verified, not
        // an independently selected certificate from the PE certificate table.
        if (state == IntPtr.Zero) return false;
        var data = WTHelperProvDataFromStateData(state);
        if (data == IntPtr.Zero) return false;
        var address = WTHelperGetProvSignerFromChain(data, 0, false, 0);
        if (address == IntPtr.Zero || Marshal.ReadInt32(address) < Marshal.SizeOf<ProviderSigner>()) return false;
        var signer = Marshal.PtrToStructure<ProviderSigner>(address);
        if (signer.Error != 0 || signer.CertCount == 0 || signer.Certificates == IntPtr.Zero ||
            signer.Chain == IntPtr.Zero || Marshal.ReadInt32(signer.Certificates) < Marshal.SizeOf<ProviderCertPrefix>())
            return false;
        var cert = Marshal.PtrToStructure<ProviderCertPrefix>(signer.Certificates).Certificate;
        if (cert == IntPtr.Zero) return false;
        bool TrustedRoot(uint flags)
        {
            var options = new PolicyOptions { Size = (uint)Marshal.SizeOf<PolicyOptions>(), Flags = flags };
            var policy = new PolicyStatus { Size = (uint)Marshal.SizeOf<PolicyStatus>() };
            return CertVerifyCertificateChainPolicy(new IntPtr(7), signer.Chain, ref options, ref policy)
                && policy.Error == 0;
        }
        // Microsoft application root (2011), or Microsoft product root. No test roots.
        if (!TrustedRoot(0x20000) && !TrustedRoot(0)) return false;
        using var leaf = new X509Certificate2(cert);
        // Product-specific code signing certificates can use the product for CN.
        // The organization attribute is the publisher, OID 2.5.4.10.
        return Publisher(leaf.SubjectName);
    }

    internal static bool Publisher(X500DistinguishedName subject)
    {
        bool seen = false;
        foreach (var attribute in subject.EnumerateRelativeDistinguishedNames())
        {
            if (attribute.HasMultipleElements) return false;
            if (attribute.GetSingleElementType().Value != "2.5.4.10") continue;
            if (seen || attribute.GetSingleElementValue() != "Microsoft Corporation") return false;
            seen = true;
        }
        return seen;
    }

    internal static bool ValidLayout() => IntPtr.Size == 8 && Marshal.SizeOf<ProviderSigner>() == 64 &&
        Marshal.OffsetOf<ProviderSigner>(nameof(ProviderSigner.Chain)).ToInt64() == 56 &&
        Marshal.SizeOf<ProviderCertPrefix>() == 16 && Marshal.SizeOf<PolicyStatus>() == 24 &&
        Marshal.SizeOf<FindData>() == 592 && Marshal.SizeOf<TrustFile>() == 32 &&
        Marshal.SizeOf<TrustData>() == 88;

    // Existing Windows trust only. Network retrieval is disabled. The caller holds
    // a read-only sharing lock until launch, then releases it for the uninstaller.
    public static bool IsMicrosoftFile(string path, FileStream locked, string expectedName)
    {
        var id = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
        var file = new TrustFile { Size = (uint)Marshal.SizeOf<TrustFile>(), Path = path,
            Handle = locked.SafeFileHandle.DangerousGetHandle() };
        var data = new TrustData { Size = (uint)Marshal.SizeOf<TrustData>(), UI = 2,
            Union = 1, StateAction = 1, ProviderFlags = 0x1000 | 0x2000, File = Marshal.AllocHGlobal((int)file.Size) };
        bool marshaled = false;
        try
        {
            Marshal.StructureToPtr(file, data.File, false);
            marshaled = true;
            if (WinVerifyTrust(new IntPtr(-1), ref id, ref data) != 0 || !MicrosoftSigner(data.State)) return false;
            return string.Equals(FileVersionInfo.GetVersionInfo(path).OriginalFilename, expectedName, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (marshaled)
            {
                data.StateAction = 2;
                WinVerifyTrust(new IntPtr(-1), ref id, ref data);
                Marshal.DestroyStructure<TrustFile>(data.File);
            }
            Marshal.FreeHGlobal(data.File);
            GC.KeepAlive(locked);
        }
    }
}
