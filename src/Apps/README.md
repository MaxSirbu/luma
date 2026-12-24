# Applications and startup

## App inventory

This module reads the main Appx/MSIX packages for the active account and desktop programs registered in the user and machine Uninstall keys, including the 32-bit machine view. It omits hidden system components and child entries from the desktop list. Portable apps, framework packages and registrations outside these locations can be missing. Some suites have several registrations.

Only 36 optional package families qualify for removal, including several retired apps found on upgraded systems. There is no default selection. Clearing or changing a search retains selections until the user clears them, rescans or leaves the page. Review displays the entire plan and exact package versions. Back up unsynced information first. There is no automatic undo.

* Luma filters by name, publisher ID, family, full package name, architecture and version. It requires a single main package with a Store signature, a healthy status and explicit flags indicating it is removable, fully staged and outside the framework, resource, bundle and development categories.
* After confirmation, Windows PowerShell re-reads each identity just before removal and repeats the eligibility checks. The script targets that exact package for this account. It leaves machine provisioning, other users and desktop uninstall commands untouched. A failed check stops the remaining batch. Earlier verified removals stay in effect.
* A fresh lookup must confirm absence before an item is counted as removed. When the command fails or times out, check the rescanned inventory and Windows Settings. Deployment may finish asynchronously. Store links open searches by product name. Check the publisher. The Store can discontinue an app and cannot restore lost local data.
* The Apps page uses the system Windows PowerShell installation. Scripts are fixed at build time. Package identifiers travel as process environment values. No network scripts are fetched. Restricted PowerShell or unavailable Appx services can prevent enumeration.

## Startup

Filter registrations by account and source. Hover over an entry for its registry path, standard Startup location or manifest category. On managed devices a redirected Startup folder can differ from the standard location. Search includes both the path hint and the localized explanation.

The list combines user and machine Run registrations, files in user and common Startup folders, and declared StartupTask elements found in main package manifests. It includes inactive declarations. Task Scheduler, services, drivers, RunOnce and network Startup paths are outside this scan. Registry command lines and shortcut targets are neither displayed nor executed. Explanations for familiar names describe their typical purposes. Verify identity separately.

Use **Manage startup in Windows** to see the effective status and enable or disable supported entries. Windows manages those changes. Luma does not write undocumented StartupApproved flags. Ctrl + Shift + Esc opens Task Manager for startup impact details.

## App updates

**Check for updates** starts a network-capable WinGet check. Opening the live page alone does not launch WinGet. The check can refresh source caches and create WinGet logs. Store updates and [App Installer](https://apps.microsoft.com/detail/9nblggh4nns1) are separate Microsoft Store links. The simulated page shows synthetic entries, versions and hashes. Its controls never launch WinGet or open external links.

1. A fixed Windows PowerShell query locates the current account's healthy, Store-signed x64 App Installer package. The executable must be in its exact registered package folder under Program Files. Luma does not search PATH or execute an application alias. Custom locations, other architectures and blocked package folders are unsupported.
2. The JSON from [WinGet source export](https://learn.microsoft.com/en-us/windows/package-manager/winget/source) must identify the default community source, the Microsoft CDN cache endpoint, the expected pre-indexed package, and both trust flags. Luma never resets or edits source settings.
3. [WinGet list](https://learn.microsoft.com/en-us/windows/package-manager/winget/list) queries upgrades from that source only. Parsing uses the ID and numeric version fields at the right of the table and avoids localized headings. The [WinGet table implementation](https://github.com/microsoft/winget-cli/blob/master/src/AppInstallerCLICore/Workflows/WorkflowBase.cpp) can change. Truncated, duplicate or unrecognized entries can be omitted. Unsupported IDs are shown for manual updates when identifiable. The results are a subset of available updates.
4. Review checks that each exact ID and version is still offered, finds a unique user or machine installation, and uses [WinGet show](https://learn.microsoft.com/en-us/windows/package-manager/winget/show) to inspect the x64 installer. The review shows the version, scope, type, source, catalog-reported URL and SHA-256. Supported packages have a fixed installer type and a narrow HTTPS filename pattern. The [metadata layout](https://github.com/microsoft/winget-cli/blob/master/src/AppInstallerCLICore/Workflows/ShowFlow.cpp) must match. Ambiguous output, unexpected providers, visible dependency lists, unsupported formats or paths require manual updating.
5. Installation requires explicit confirmation. Before each [WinGet upgrade](https://learn.microsoft.com/en-us/windows/package-manager/winget/upgrade), Luma repeats the checks and compares the result with the approved plan. Each request specifies one ID, version, scope, x64 architecture, installer type and source. It requests an interactive installer, skips automatic dependency actions and passes no terms acceptance, forced installation, hash bypass, reboot, pinned override or unknown-version switches. If an agreement is required, review it using the publisher's own updater or WinGet directly.
6. Luma stops on the first error. **Stop after current app** leaves an active installer running and cancels the rest. A zero exit status and an exact version match in a fresh query are required for confirmation. Check the app manually after an inconclusive result. There is no automatic rollback. WinGet handles installer selection, downloading and integrity verification. A metadata recheck cannot guarantee the same file across a subsequent source refresh. An installer may prompt for elevation, close applications or request a reboot. A machine installation can affect other accounts.

### Supported package families

These sample [community repository manifests](https://github.com/microsoft/winget-pkgs) document the routes used in fixtures. Versions below are historical examples, never hard-coded installation targets. A changed release layout may temporarily disable in-app updates for that ID.

* [7zip.7zip 26.04](https://github.com/microsoft/winget-pkgs/blob/master/manifests/7/7zip/7zip/26.04/7zip.7zip.installer.yaml)
* [Git.Git 2.54.0](https://github.com/microsoft/winget-pkgs/blob/master/manifests/g/Git/Git/2.54.0/Git.Git.installer.yaml)
* [Microsoft.VisualStudioCode 1.136.0](https://github.com/microsoft/winget-pkgs/blob/master/manifests/m/Microsoft/VisualStudioCode/1.136.0/Microsoft.VisualStudioCode.installer.yaml)
* [Microsoft.PowerToys 0.78.0](https://github.com/microsoft/winget-pkgs/blob/master/manifests/m/Microsoft/PowerToys/0.78.0/Microsoft.PowerToys.installer.yaml)
* [Microsoft.PowerShell 7.5.4.0](https://github.com/microsoft/winget-pkgs/blob/master/manifests/m/Microsoft/PowerShell/7.5.4.0/Microsoft.PowerShell.installer.yaml)
* [VideoLAN.VLC 3.0.20](https://github.com/microsoft/winget-pkgs/blob/master/manifests/v/VideoLAN/VLC/3.0.20/VideoLAN.VLC.installer.yaml)
* [Notepad++.Notepad++ 8.8.9](https://github.com/microsoft/winget-pkgs/blob/master/manifests/n/Notepad%2B%2B/Notepad%2B%2B/8.8.9/Notepad%2B%2B.Notepad%2B%2B.installer.yaml)
* [OpenJS.NodeJS.LTS 24.17.0](https://github.com/microsoft/winget-pkgs/blob/master/manifests/o/OpenJS/NodeJS/LTS/24.17.0/OpenJS.NodeJS.LTS.installer.yaml)
* [BlenderFoundation.Blender 4.1.0](https://github.com/microsoft/winget-pkgs/blob/master/manifests/b/BlenderFoundation/Blender/4.1.0/BlenderFoundation.Blender.installer.yaml)
* [SumatraPDF.SumatraPDF 3.5.2](https://github.com/microsoft/winget-pkgs/blob/master/manifests/s/SumatraPDF/SumatraPDF/3.5.2/SumatraPDF.SumatraPDF.installer.yaml)
* [Audacity.Audacity 3.7.4](https://github.com/microsoft/winget-pkgs/blob/master/manifests/a/Audacity/Audacity/3.7.4/Audacity.Audacity.installer.yaml)
* [ShareX.ShareX 17.0.0](https://github.com/microsoft/winget-pkgs/blob/master/manifests/s/ShareX/ShareX/17.0.0/ShareX.ShareX.installer.yaml)
* [Python.Python.3.12 3.12.0](https://github.com/microsoft/winget-pkgs/blob/master/manifests/p/Python/Python/3/12/3.12.0/Python.Python.3.12.installer.yaml)
* [Python.Python.3.13 3.13.0](https://github.com/microsoft/winget-pkgs/blob/master/manifests/p/Python/Python/3/13/3.13.0/Python.Python.3.13.installer.yaml)

## Validation

`AppsPage.SelfTest()` checks synthetic identities, registration filters, source trust, installer route examples, malformed data and exact version verification. The update tests inject an in-memory command runner. Ten command sequences cover success, stale and moved packages, blocked updates, altered hashes and sources, license refusal, uncertain results, duplicate scopes and missing installers. Expected [WinGet return codes](https://github.com/microsoft/winget-cli/blob/master/doc/windows/package-manager/winget/returnCodes.md) are checked without relying on English error strings.

Offscreen English and Romanian checks exercised search, selection, inventory, Store links, startup filters, simulated update review, consent and completion. Four PowerShell scripts passed syntax parsing. A separate harness replaced Appx calls and the Appx import with in-memory dummy functions for 15 PowerShell scenarios. Real WinGet commands and package removals were not executed. Live package access, installed versions, UAC, permissions, command compatibility and installer behavior still require validation in a disposable Windows 11 VM.

## References and credits

The first English line for each removal option comes from [Win11Debloat's English app catalog](https://github.com/Raphire/Win11Debloat/blob/master/Config/Languages/en-US/Apps.json). The 36 selected descriptions are bundled in AppText.cs under the [MIT license](NOTICE.txt), copyright 2020 Raphire. The additional Luma notes, Romanian explanations and removal checks are maintained independently. The reviewed English JSON has SHA-256 `4D2076100FC39A798CF78108FF0C1037D24144227485B6041780A1F2A58B9A69`. The selection was compared against the project's [removal inventory](https://github.com/Raphire/Win11Debloat/wiki/App-Removal) and [default app list](https://github.com/Raphire/Win11Debloat/wiki/Default-Settings).

The underlying Windows interfaces are documented by Microsoft in [Get-AppxPackage](https://learn.microsoft.com/en-us/powershell/module/appx/get-appxpackage), [Remove-AppxPackage](https://learn.microsoft.com/en-us/powershell/module/appx/remove-appxpackage), [Get-AppxPackageManifest](https://learn.microsoft.com/en-us/powershell/module/appx/get-appxpackagemanifest), [StartupTask](https://learn.microsoft.com/en-us/uwp/schemas/appxpackage/uapmanifestschema/element-desktop-startuptask), [Uninstall key metadata](https://learn.microsoft.com/en-us/windows/win32/msi/uninstall-registry-key), [Store links](https://learn.microsoft.com/en-us/windows/apps/develop/launch/launch-store-app), [Windows Settings links](https://learn.microsoft.com/en-us/windows/apps/develop/launch/launch-settings) and [startup configuration](https://support.microsoft.com/en-gb/windows/experience/startup-boot/configure-startup-applications-in-windows).

Additional compatibility references cover [package identities](https://learn.microsoft.com/en-us/windows/application-management/remove-provisioned-apps-during-update), [Teams](https://learn.microsoft.com/en-us/microsoftteams/new-teams-vdi-requirements-deploy) and [Clipchamp project media](https://support.microsoft.com/en-us/clipchamp/why-does-clipchamp-store-temporary-files-on-my-computer).

