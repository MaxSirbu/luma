# Stability report

Open Stability, choose 24 hours, 7 days or 30 days, then select **Scan locally**. The live page never starts a scan by itself. All reads run outside the UI thread under the signed-in account. Leaving the page requests cancellation. The last completed report stays in process memory until it is cleared, replaced, or the app exits. The demo page uses a separate, fixed example and disables export and Windows shortcuts.

Each bar covers one hour in the 24-hour view or 24 hours in the longer views. Times indicate when Windows logged an event. The shutdown itself can precede the next boot record. Bar colors separate System and Application. The issue list groups related records and shows the most severe Windows level in each group. A single incident may generate multiple records. These counts do not represent unique incidents or a health score.

## What the scan reads

- The local System and Application event logs are queried through the .NET Windows Event Log API. Luma reads selected provider names, event IDs, levels and times. It does not request formatted descriptions, XML or user payloads. Each channel has a 20,000-record cap on critical, error and warning entries and a soft 12-second time budget. The latest entries are processed first. Failures and partial reads are labeled. The oldest retained entry provides a coverage hint. A cleared log or missing provider can hide events. [Event log query syntax](https://learn.microsoft.com/en-us/windows/win32/wes/consuming-events) and [EventLogReader](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.eventing.reader.eventlogreader)
- The Windows volume card uses available space for the current user and total size. A note at less than 10% available is a Luma reminder. Quotas can affect available space. Other volumes are outside this check. [DriveInfo.AvailableFreeSpace](https://learn.microsoft.com/en-us/dotnet/api/system.io.driveinfo.availablefreespace) and [Microsoft storage guidance](https://support.microsoft.com/en-us/windows/experience/storage-filemanagement/free-up-drive-space-in-windows)
- A fixed Windows PowerShell command with profiles and interactivity disabled reads the local Windows Update Agent restart property and the Windows storage provider's physical disk health classification. It does not initiate an update search. The child process uses the Windows system directory, accepts no user-supplied script text, and has a 14-second deadline. No vendor names, disk serials, drive labels or hardware identifiers enter the report. The provider may be blocked, unavailable, or unable to see storage behind a controller. The health classification is a snapshot and does not replace device diagnostics. [MSFT_PhysicalDisk HealthStatus](https://learn.microsoft.com/en-us/windows-hardware/drivers/storage/msft-physicaldisk) and [Windows Update system information](https://learn.microsoft.com/en-us/windows/win32/api/wuapi/nn-wuapi-isysteminformation)
- Luma queries only the type and size of the Session Manager value `PendingFileRenameOperations`. A nonempty marker is a hint that file changes may be queued for startup. It can be stale. Neither this marker nor the Windows Update flag covers every request for a restart. [MoveFileExW](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-movefileexw)

## Event selection and interpretation

| Source and ID | What to investigate |
| --- | --- |
| Kernel-Power 41, EventLog 6008 | Unexpected shutdown. Both records may describe the same restart. Event 41 alone cannot establish a power supply fault. [Microsoft's event 41 guide](https://learn.microsoft.com/en-us/windows/client-management/troubleshoot-event-id-41-restart) |
| WER-SystemErrorReporting 1001 | Windows stop error after a bug check. Application log reports with ID 1001 are excluded. [Restart event guide](https://learn.microsoft.com/en-us/troubleshoot/windows-server/performance/troubleshoot-unexpected-reboots-system-event-logs) |
| WHEA-Logger, levels 1–3 | Hardware records may include corrected errors. Read the event locally before inferring a cause. [WHEA reports](https://learn.microsoft.com/en-us/windows-hardware/drivers/whea/whea-hardware-error-events) |
| NTFS 55 and 98, disk 7, 51, 153 and 157, selected storage driver events 129 | File system and device errors, I/O retries, unexpected removal, or timeouts. Informational NTFS records are excluded. [Disk troubleshooting](https://learn.microsoft.com/en-us/troubleshoot/windows-server/backup-and-storage/troubleshoot-data-corruption-and-disk-errors) and [event 51](https://learn.microsoft.com/en-us/troubleshoot/windows-server/backup-and-storage/event-id-51-information) |
| Service Control Manager 7031 and 7034, WindowsUpdateClient 20 | Unexpected service exit or update installation failure. Check whether a later retry succeeded. |
| Application Error 1000, Application Hang 1002, .NET Runtime 1026 | Crashes, hangs and runtime reports. Related reports can describe a single failure. The group covers all apps. [Microsoft crash investigation guidance](https://learn.microsoft.com/en-us/troubleshoot/windows-server/performance/troubleshoot-application-service-crashing-behavior) |

Provider, log, level and ID are checked together. Some drivers or Windows versions use different providers, so the report is necessarily selective. Event Viewer, Reliability Monitor, Update history and Storage open only on explicit requests. They remain separate Windows tools.

## Privacy and verification

**Preview export** assembles the report from an allowlist of localized labels, counts, coverage states, selected interval length and restart flags. It omits exact times, event messages, directory paths, user and machine names, application names, device IDs and volume sizes. Saving creates a new UTF-8 text file at the chosen location. Existing files cannot be overwritten. A generic export confirmation may appear in Luma history. No upload is performed. Selecting a synchronized destination can trigger that folder's own sync client.

The standalone .NET 8 WPF harness exercised 114 synthetic checks and rendered the demo in English and Romanian. Checks cover timestamp boundaries, provider collisions, partial reads, severity filters, disk response parsing, unknown status, timeline totals, privacy omissions and localized advice. The PowerShell command was syntax-checked without running it. The live event, storage, registry, update, file export and native shortcut paths were not exercised on the development computer. Test those paths on isolated Windows 11 VMs before relying on the results.

## Pe scurt

În pagina Stabilitate, alege un interval și apasă **Scanează local**. Rezultatul arată înregistrările găsite, spațiul disponibil pe volumul Windows, starea generală raportată de discuri și două indicii privind repornirea. Un incident poate produce mai multe înregistrări. Lipsa evenimentelor selectate nu garantează că sistemul funcționează fără probleme. Verifică semnalele în jurnalele locale înainte de a lua măsuri.

Datele rămân în memorie până la ștergerea sau înlocuirea raportului ori până la închiderea aplicației. **Vezi exportul** arată exact textul care va fi salvat. Alege un fișier nou și evită un folder sincronizat dacă vrei să păstrezi rezultatul strict local. Testele de dezvoltare folosesc date simulate.
