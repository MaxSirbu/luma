# Luma

A Windows 11 app to tidy up, personalize and look after your PC, with a preview before every change and a backup you can return to. English and Romanian.

![Luma, the Overview page](docs/overview.png)

## Download

Get `Luma-1.0.0-win-x64.zip` from [Releases](../../releases), unpack it and open `Luma.exe`. Nothing to install. To look around first, open `Demo.cmd`: it uses sample data and changes nothing.

Needs Windows 11, 64-bit. Open Luma as a normal user, not as administrator. The program is not digitally signed, so Windows SmartScreen may warn you the first time. You can compare the SHA-256 value from the release page.

## What it does

- **111 settings** for privacy, File Explorer, Start, the taskbar, gaming and suggestions. Each shows its registry value, its source and any trade-off. Not all exist on every Windows version.
- **Review first.** Choices gather in a plan. Nothing is written until you apply it, and every write is checked.
- **Backups.** Before each change Luma saves all the settings it manages, with the date, the time and the list of changed settings. Restore everything, or only the settings from that change.
- **Restore points.** For five or more settings at once, for sensitive settings and for services, Luma suggests a Windows restore point. You choose when.
- **Profiles** you can compare, save, import and export.
- **Storage**: free space, Recycle Bin, temporary files and links to the Windows cleanup tools. Luma does not delete files.
- **Apps**: remove optional Store apps, review what starts with Windows, update a set of desktop apps through WinGet.
- **OneDrive** removal with Microsoft's own uninstaller, after checking that your files are safe.
- **System**: services, power plans, a stability report, DISM, SFC and CHKDSK.

![The Backups page](docs/backups.png)

## Before you rely on it

In a virtual machine with Windows 11 build 26100, settings, power plans and one service were changed and changed back, backups were restored, a restore point was created, and DISM, SFC and CHKDSK ran to the end. These parts are checked only with simulated data so far: removing a Store app, updating through WinGet and uninstalling OneDrive. Keep your own copy of important files.

- A settings backup covers the settings Luma manages in your Windows account. It does not cover files, removed apps or repairs.
- Windows makes at most one restore point in 24 hours. Luma tells you when it kept the earlier one. If System Protection is off, Luma says so and does not turn it on for you.
- Some settings need you to sign out or restart, and a company policy can override them.

Backups, history and preferences are in `%LocalAppData%\Luma11`.

## Build

You need the .NET 8 SDK on Windows. See [docs/BUILD.md](docs/BUILD.md).

```powershell
dotnet build src/Luma.csproj
```

## License

[MIT](LICENSE). Third-party notices are in [NOTICE.txt](docs/NOTICE.txt).

## Credits

Some descriptions and reference values come from [WinUtil](https://github.com/ChrisTitusTech/winutil) and [Win11Debloat](https://github.com/Raphire/Win11Debloat), both under the MIT License. See [NOTICE.txt](docs/NOTICE.txt).

[Ghid în română](docs/Ghid.md)
