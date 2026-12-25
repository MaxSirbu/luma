# Windows 11 preferences in Luma

`Catalog.cs` contains 120 unique per-user preferences. Each record defines a single path relative to HKEY_CURRENT_USER, a value name, two typed alternatives, a likely refresh action, English and Romanian descriptions, a risk indicator and a source link. The file contains data and no registry access. All device changes go through the application engine.

| Category | Entries |
| --- | ---: |
| Personalization | 77 |
| Privacy | 12 |
| Performance | 10 |
| Debloat | 11 |
| Devices | 10 |

The four profiles select only lower-risk options. Balanced includes 6 preferences, Gaming 8, Privacy 6 and Minimal 13 before build and availability checks. Performance preferences explain specific tradeoffs. No frame-rate or boot-time gains have been measured.

## How to interpret a control

On selects the behavior in the title. For example, On for “Hide Task View” writes zero. Off selects the documented alternative. Some Windows settings have more than two legitimate values. For those, a third value may appear as Custom. Undo uses the original stored value, including a missing value, instead of assuming Off was the previous choice. The stored preference cannot restore erased activity lists, clipboard content or prior advertising IDs.

Windows may ignore a setting because of an administrative policy, staged feature rollout, theme, missing hardware or required app. Reading a registry value back verifies the write only. It cannot by itself establish that Explorer or another component honored the preference. Build filters use the major Windows build. For example, battery percentage requires the newer battery indicator even within build 26100. Older and redesigned Start menus also differ within the same build family. The interface describes these conditions where relevant.

| Windows build | Entries inside the configured build range |
| --- | ---: |
| 22000 | 94 |
| 22621 | 102 |
| 22631 | 110 |
| 26100 | 119 |
| 26200 | 119 |

## Later additions

The first 85 IDs and registry addresses remain unchanged. The 26 additions cover Explorer, the taskbar, desktop icons, virtual desktops, window placement, the lock screen, notifications and accessibility. All are opt-in. No existing profile gained additional actions.

Version 1.1 added nine preferences for the mouse, keyboard and sound, and moved `hover-scroll` from Personalization to Devices. The Gaming profile gained five of them. Mouse and keyboard values are also passed to the running session through SystemParametersInfo, so they work without signing out. Settings outside the account registry are described in `SystemOptions.cs` and are not part of profiles or settings backups.

- The [Wintoys changelog](https://bogdan-patraucean.github.io/about/wintoys/changelog.html) guided feature selection, including startup registration alerts and the Spotlight information icon. It also documents the later rollouts of Explorer preloading on 24H2 and 25H2. Check for the visible Folder Options control on the target Windows revision.
- The [Winhance notification reference](https://winhance.net/docs/features/optimizations/notifications.html) and Windows 11 walkthroughs were cross-checked for notification sounds, clock changes, lock-screen calls and reminders. The ordinary [lock-screen notification switch](https://www.elevenforum.com/t/enable-or-disable-notifications-on-lock-screen-in-windows-11.823/) coordinates two values. Use Windows Settings for that switch. Luma's lock-screen call control affects only reminders and internet calls.
- [Lock-screen widgets](https://www.elevenforum.com/t/enable-or-disable-widgets-on-lock-screen-in-windows-11.33140/) and [smaller taskbar icons](https://www.elevenforum.com/t/change-size-of-taskbar-icons-in-windows-11.45/) require the refreshed controls on updated Windows 11 releases. The Spotlight shortcut preference changes only the desktop visibility bit. It does not remove or recreate a shell namespace.
- The [Snap windows control](https://www.elevenforum.com/t/turn-on-or-off-snap-windows-in-windows-11.1300/) governs the separate drag, layout, suggestion and group preferences. Selecting a dependent option leaves its parent choice intact. Similarly, showing [Explorer recommendations](https://www.elevenforum.com/t/enable-or-disable-show-recommended-section-in-file-explorer-home-in-windows-11.25224/) may require the account-based Explorer Home setting. Sharing cloud activity remains a separate decision.

## Selection and cross-checks

- [Microsoft’s Windows 11 reference](https://learn.microsoft.com/en-us/windows/apps/develop/settings/settings-windows-11) and [shared settings reference](https://learn.microsoft.com/en-us/windows/apps/develop/settings/settings-common) provide the behavior and data model. The backup schema sometimes uses serialized field names or types that differ from live Explorer preferences.
- [Win11Debloat’s feature guide](https://github.com/Raphire/Win11Debloat/wiki/Features), [WinUtil’s tweak definitions](https://github.com/ChrisTitusTech/winutil/blob/main/config/tweaks.json), [ConfigJon’s verification list](https://github.com/ConfigJon/Windows-Customizations/blob/master/docs/Verification.md) and the linked ElevenForum walkthroughs were used to cross-check individual mappings. Luma executes no downloaded code from these projects.
- During development, 22 matching Explorer value names were checked against the installed build 26100 Folder Options definitions under `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced`, read only. For example, the local two radio controls use 1 and 2 for Hidden. Luma therefore pairs 1 with 2 even where a third-party tool specifies 0 as an alternative. TypeAhead also has two radio definitions. The [letter-before-name option](https://www.elevenforum.com/t/show-drive-letters-before-or-after-drive-name-in-windows-11.6602/) uses 4 instead of the hide-letters value of 2.
- Settings requiring a group of coordinated changes, an opaque binary layout, protected keys, or undocumented workarounds were left out of the single-value catalog. Examples include auto-hide taskbar layout blobs, a classic context menu override, and the cluster of promotional switches in Settings. The three touch-keyboard autocorrect and capitalization controls with conflicting storage locations were also left out.
- For credits, original text and redistribution notices see [NOTICE.txt](NOTICE.txt). The English extensions description and the opening sentence of the hidden-files description retain WinUtil’s wording. Other descriptions were written for Luma, including the Romanian translations. The links identify references for behavior or values.

## Verification status

Static checks covered all 120 IDs, case-insensitive path and name pairs, differing target values, both languages, profile counts and build filters. In a virtual machine with Windows 11 build 26100, all 119 supported preferences were written, verified and undone. Whether each one has a visible effect was not checked one by one.

For each future VM test, record the Windows build and update revision, edition, prerequisites, original value and Windows UI state. Apply one preference, perform the indicated refresh, inspect both the stored value and visible behavior, then undo and repeat the check. Include unset, nonstandard and policy-managed cases. Record partial or ignored behavior separately from write failures.

## Pe scurt

Cele 120 preferințe vizează contul Windows curent. Activ aplică acțiunea din titlu, iar Inactiv alege alternativa afișată în detalii. Pentru a reveni la starea inițială folosește istoricul. Anularea unei preferințe nu recuperează conținutul șters din istoric sau din clipboard. Compatibilitatea efectivă depinde și de actualizări, politicile administratorului, aplicații și echipamente.  Testarea efectelor vizibile în mașini virtuale rămâne de făcut.
