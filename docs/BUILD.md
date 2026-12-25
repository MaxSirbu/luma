# Building and testing Luma

Needs 64-bit Windows and the .NET 8 SDK. There are no third-party packages. NuGet is used only for Microsoft's runtime packs. Run the commands in PowerShell from the repository folder.

## Release

```powershell
./build.ps1
```

This writes `dist/Luma-<version>-win-x64.zip` with the program, the guide and the license notices, and prints the SHA-256 values.

## Simulated tests

```powershell
dotnet build src/Luma.csproj -c QA -p:DefineConstants=QA -p:OutputType=Exe
dotnet src/bin/QA/net8.0-windows/win-x64/Luma.dll work/qa
```

The QA build runs the engine, backup, interface and module checks on sample data, draws every page in both languages and exits. It does not read or change Windows settings. The folders `tests/apps`, `tests/health`, `tests/storage` and `tests/drive` hold smaller programs for single modules. Run `tests/apps` from a folder that contains `src/Theme.xaml` and an empty folder named `ui`.

`Luma.exe --demo` opens the app with sample data. `Luma.exe --verify` builds every page off screen and returns 0 when all is well.

## Real tests

`tests/live` applies real changes: every setting, a backup and its restore, stability and device settings, a service, a power plan and a restore point. It is meant for a throwaway virtual machine and refuses to run unless the BIOS product name is `Luma-Isolated-QA` and the computer is named `LUMA-TEST-VM`. **Never run it on a computer you use.**
