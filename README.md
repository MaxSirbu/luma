# Luma

A Windows 11 app to tidy up, personalize and look after your PC, with a preview before every change and a backup you can return to. English and Romanian.

![Luma, the Overview page](docs/overview.png)

## Download

Get `Luma-1.1.0-win-x64.zip` from [Releases](../../releases), unpack it and open `Luma.exe`. Nothing to install. To look around first, open `Demo.cmd`: it uses sample data and changes nothing.

Needs Windows 11, 64-bit. Open Luma as a normal user, not as administrator. The program is not digitally signed, so Windows SmartScreen may warn you the first time. You can compare the SHA-256 value from the release page.

## What it does

- **120 settings** for privacy, File Explorer, Start, the taskbar, gaming, devices and suggestions. Each shows its registry value, its source and any trade-off. Not all exist on every Windows version.
- **Review first.** Choices gather in a plan. Nothing is written until you apply it, and every write is checked.
- **Backups.** Before each change Luma saves all the settings it manages, with the date, the time and the list of changed settings. Restore everything, or only the settings from that change.
- **Restore points.** For five or more settings at once, for sensitive settings, for services and for stability settings, Luma suggests a Windows restore point. You choose when.
- **Profiles** you can compare, save, import and export.
- **Stability settings**: System Protection, a periodic registry backup, Fast Startup, the page file, crash reports, driver updates and PCI Express power saving. Apply the recommended ones together or one at a time, and restore them from the same page. System Protection is the exception: Windows turns it off, because that deletes restore points. A quick check lists devices without a working driver.
- **Devices**: mouse, keyboard, headphones and microphone.
  - Settings: pointer without acceleration, no Sticky Keys prompts, no accidental language switch, sound enhancements, exclusive control, microphone level, volume during calls and USB power saving.
  - Tests: mouse report rate, worn buttons and keys, keys pressed together, left and right sound, microphone level. Nothing you type or say is saved.
- **Storage**: free space, Recycle Bin, temporary files and links to the Windows cleanup tools. Luma does not delete files.
- **Apps**: remove optional Store apps, review what starts with Windows, update a set of desktop apps through WinGet.
- **OneDrive** removal with Microsoft's own uninstaller, after checking that your files are safe.
- **System**: services, power plans, a stability report, a memory test, the recovery environment, DISM, SFC and CHKDSK.

![The Backups page](docs/backups.png)

## Before you rely on it

In a virtual machine with Windows 11 build 26100, settings, power plans and one service were changed and changed back, backups were restored, a restore point was created, and DISM, SFC and CHKDSK ran to the end. Stability and device settings were applied and restored there too, with a simulated mouse, keyboard and sound card. Real headsets, Bluetooth and wireless devices were not available. These parts are checked only with simulated data so far: removing a Store app, updating through WinGet and uninstalling OneDrive. Keep your own copy of important files.

- A settings backup covers the settings Luma manages in your Windows account. It does not cover files, removed apps or repairs.
- Windows makes at most one restore point in 24 hours. Luma tells you when it kept the earlier one. If System Protection is off, Luma says so. You can turn it on from Stability settings.
- Sound enhancements and exclusive control go through the interface behind the Windows sound panel, which Microsoft does not document. Luma reads each value back after writing it.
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
