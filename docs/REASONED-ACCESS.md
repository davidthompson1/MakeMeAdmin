# Make Me Admin — Reasoned Access 2.4.3

Custom edition modified 7 December 2026, based on Sinclair Community College's
Make Me Admin commit `955e3b9`. Distributed under GPL version 3. Keep LICENSE,
CONTRIBUTORS.md and corresponding source with distributed builds. This edition
is maintained separately from upstream and is identified in assembly product
information and the Windows installed-program name.

## Architecture and security

The upstream code uses C#/.NET Framework 4.8, WinForms, Windows-authenticated WCF
named pipes for the local UI and optionally transport-secured WCF TCP for the
remote UI. A privileged Windows service changes local Administrators membership;
the UI remains unprivileged. The service obtains the caller SID from WCF's
Windows identity, never from request data. Local allow/deny lists apply to all
requests; remote requests additionally require remote enablement and the remote
allow/deny lists. Deny rules take precedence; upstream null/empty allow-list
semantics are retained. Windows UAC configuration requirements remain as
documented in the upstream wiki.

Session state remains in the upstream machine-DPAPI-protected
`%ProgramData%\Make Me Admin\users.xml`. New sessions persist an original UTC
start, expiry and renewal count. State saves atomically replace a flushed file so
an interrupted save cannot truncate the sole recovery record. Audit delimiters are escaped as well as line breaks. Reasons are recorded only in the existing
Windows Application event log (source `Make Me Admin`) and any administrator
configured syslog destinations. Event 102 records caller SID, UTC request time,
action, bounded reason, outcome and resulting UTC expiry. Invalid reasons are
replaced with a marker, and line/control characters cannot inject audit lines.
Do not put passwords, tokens or personal information in reasons; apply your
organization's access and retention rules to its existing logs. A local audit
attempt must succeed before a requested privilege mutation is attempted.

The reason requirement is mandatory even if the old `Prompt For Reason` setting
is None or Optional. The existing maximum reason length remains effective
(default 333, hard ceiling 2,000; invalid nonpositive values use 333).
`Allow Free Text Reason` and `Canned Reasons` still constrain accepted reasons.
If free text is disabled, a nonblank configured canned reason is required.
Cancel submits nothing. The original no-argument WCF grant operation now refuses
all calls, so older clients must be upgraded with the service. Remote requests
also require reasons. The remote UI accepts text and the target enforces its own
reason policy; for a target restricted to canned reasons, enter one exactly.

The service's ten-second removal timer remains authoritative. Its old reasonless
post-expiry renewal dialog is replaced by an explicit, audited extension before
expiry. Expired sessions cannot be revived by extensions. All service hosts,
timer callbacks, logon handlers and membership mutations share a transaction
lock across load/check/save. Expected expiry acts as a concurrency token:
simultaneous requests for the same expiry can succeed only once. There is no
request parameter for a desired duration or another user's identity. Extensions
recheck current eligibility, the original remote origin, renewal count and total
session cap. Lowering a cap blocks further extension. New requested sessions are also bounded
by the maximum, including user/group timeout overrides. Existing active sessions
retain their already-granted expiry when the policy changes. A new request cannot reset a still-tracked session.

Existing administrator-configured automatic grants on logon remain automatic,
without a user request or fabricated reason. Their non-expiring sessions cannot
be extended. Legacy persisted sessions without a known start cannot be extended.

The main window now includes a read-only countdown panel beneath the Grant and
Remove buttons, matching their width, height and themed outline. It stays open
after a successful grant. Its HH:MM:SS value updates with the tray from the same
service timestamp and shows explicit inactive, unavailable and pending-removal
states.

The tray uses the existing lock icon with an `HH:MM:SS` tooltip and menu item;
small tray icons cannot legibly display a full countdown. Left/right click opens
the menu, double-click opens the main form. It refreshes service state every five
seconds and renders each second using the service UTC sample plus elapsed time.
It refreshes after resume and extension, and reconstructs state on UI launch.
Stale/unreachable status is explicitly unknown and disables extensions. At zero
it reports pending service removal, rather than claiming membership was revoked.
Windows may place the tray icon in its overflow area.

Closing the UI never cancels service expiry. A normal service stop/restart,
upgrade or uninstall removes tracked access as upstream does. Recovery after a
crash reconciles persisted state before opening endpoints. Sleep expiry is
processed when the service timer runs after resume. Removing group membership
does not invalidate existing elevated process tokens; preserve the existing
logoff policy if your deployment requires ending those sessions.

## Configuration

Use the 64-bit HKLM registry view. Group Policy values under
`SOFTWARE\Policies\Sinclair Community College\Make Me Admin` override preferences
under `SOFTWARE\Sinclair Community College\Make Me Admin`. New settings are DWORDs:

| Value | Default | Meaning |
| --- | --- | --- |
| Allow Extensions | 0 | Only 1 enables explicit extensions. |
| Extension Duration Minutes | 5 | Added to current expiry, clamped to total cap; valid 1–1,440. |
| Maximum Session Minutes | 30 | Bounds both initial grants and original-start-to-revised-expiry duration; valid 1–10,080. |
| Renewals Allowed (existing) | 0 | Additional count limit; must be positive to permit an extension. |

Invalid extension durations or caps disable extensions; an invalid total cap
also refuses new requested grants. An initial timeout override longer than the
cap is reduced to the cap. Changes apply on the
next request/status check. Existing timeout, user/group overrides, remote access,
authentication prompts, removal, logoff and outside-process override settings
remain in effect. The existing authentication prompt remains a UI check, as in
upstream; WCF always authenticates callers. This change does not add a credential
or MFA verification protocol to the service.

Example configuration, run by an administrator on a test VM only:

```powershell
$key = 'HKLM:\SOFTWARE\Sinclair Community College\Make Me Admin'
New-Item $key -Force | Out-Null
New-ItemProperty $key 'Allow Extensions' -PropertyType DWord -Value 1 -Force
New-ItemProperty $key 'Extension Duration Minutes' -PropertyType DWord -Value 5 -Force
New-ItemProperty $key 'Maximum Session Minutes' -PropertyType DWord -Value 30 -Force
New-ItemProperty $key 'Renewals Allowed' -PropertyType DWord -Value 2 -Force
```

The shipped ADMX/English ADML expose these policies. Install both Sinclair base
and Make Me Admin templates in your policy store. Review existing settings before
deployment; do not overwrite your allow/deny lists with generic examples.

## Build and package

Build on x64 Windows with Visual Studio 2022 Community or Build Tools 2022,
the **.NET desktop development** workload, .NET Framework 4.8 targeting pack,
Windows SDK, Git and .NET SDK 10. Run in Developer PowerShell for VS 2022:

```powershell
git clone https://github.com/davidthompson1/MakeMeAdmin.git
Set-Location MakeMeAdmin
git checkout codex/reasons-countdown-extensions
./scripts/Build-Windows.ps1
```

NuGet restore obtains the existing dependencies and pinned WiX SDK/Util extension
6.0.2. No WiX 3 install or paid dependency is needed. The obsolete, unreferenced
WiX 3 custom-action project remains in source for history but has been removed
from the solution. Build Setup/Setup.wixproj to build all shipping components.
The installer includes service, both UIs, shared libraries, runtime components,
translations, policy templates, attribution and this guide.

`Installers/MakeMeAdmin-ReasonedAccess-2.4.3-x64.msi` is the release installer.
WiX can produce localized MSI subdirectories; the script collects them and
verifies their database version and required payload without installation.
The root MSI is English; localized MSIs are retained in culture subfolders.
The directory also contains a matching source archive, SHA-256 checksums and test
evidence. The script requires a committed, clean checkout so the source archive matches.
The script runs both test harnesses and packages their output. Portable policy
tests alone can be run on .NET SDK 10 with
`dotnet run --project Tests/PolicyTests.csproj --configuration Release`.

The **Windows installer** GitHub Actions workflow runs the same policy tests,
build, Windows tests and MSI database checks. Open the successful run on the
feature branch and download **MakeMeAdmin-ReasonedAccess-x64-unsigned**. A run
failure is not a usable installer. No workflow installs or deploys the product.
For subsequent releases update CommonAssemblyInfo.cs, Setup/Package.wxs,
Setup/Setup.wixproj, the expected version in Build-Windows.ps1 and this guide;
increase all three MSI version fields as appropriate. Rebuild and repeat the VM
checks below. Keep the existing UpgradeCode for in-place major upgrades.

## Supported targets and deployment

This edition targets x64 Windows 10/11 and Windows Server 2016 or later with
.NET Framework 4.8 installed. Treat older Windows versions, x86 and native ARM64
as unsupported for this custom build. Upstream's policy templates may retain
older minimum-OS metadata; that is not this edition's support claim. Validate
your actual managed OS images before rollout. The MSI requires administrator
rights or managed deployment running as SYSTEM; .NET 4.8 is a prerequisite,
not an embedded redistributable.

On a disposable VM, with an independent administrator account available:

```powershell
# Install or upgrade; exit codes 0 and 3010 mean success / success requiring reboot.
msiexec.exe /i "MakeMeAdmin-ReasonedAccess-2.4.3-x64.msi" /qn /norestart /L*v "install.log"
# Install optional remote UI shortcut (does not enable the remote service policy).
msiexec.exe /i "MakeMeAdmin-ReasonedAccess-2.4.3-x64.msi" INSTALLREMOTESHORTCUT=1 /qn /norestart /L*v "install.log"
# Uninstall using the cached source MSI or its installed ProductCode.
msiexec.exe /x "MakeMeAdmin-ReasonedAccess-2.4.3-x64.msi" /qn /norestart /L*v "uninstall.log"
# Service detection; use installed-program ProductCode/version for package detection.
Get-Service MakeMeAdmin
```

The MSI retains upstream UpgradeCode `9c690479-3987-48a8-8bda-118ef1f93cdd`
and service name `MakeMeAdmin`. It replaces upstream rather than installing
side by side. Upgrading from a higher product version requires a deliberate
version increase. ServiceControl stops the service and waits during upgrade and
uninstall, allowing its removal handler to revoke tracked users. Upstream removes
the preference registry key on uninstall and cleans its ProgramData directory;
back up preferences for an upstream-to-custom major upgrade and reapply through
your management policy after reviewing the upgrade log. Group Policy is managed
separately. Avoid upgrades while administrators are actively working.

No signing certificate is supplied. CI produces unsigned **test** packages.
For production, first run the unsigned build/test script. Sign your own shipping
EXEs/DLLs in their `bin/Release x64` output folders using your organization's
code-signing certificate. Include your satellite resource assemblies and logging
manifest DLL; retain third-party attribution and verify dependencies separately.
Then repackage without rebuilding those signed assemblies:

```powershell
msbuild Setup/Setup.wixproj /p:Configuration=Release /p:Platform=x64 /p:BuildProjectReferences=false
```

Sign each resulting localized MSI under `Setup/bin/Release x64/<culture>`:


```powershell
signtool sign /sha1 YOUR_CERTIFICATE_THUMBPRINT /fd SHA256 /tr YOUR_RFC3161_TIMESTAMP_URL /td SHA256 "package.msi"
signtool verify /pa /all /v "package.msi"
```

Use the certificate store or your protected signing pipeline. Do not commit
certificates, passwords or keys. Copy the signed packages into the matching `Installers` culture folders (and
English package into its root). Recompute the published checksums after signing.

## Verification and Windows test checklist

Policy tests execute production reason/authorization/expiry calculations,
including concurrency and limit boundaries. Windows tests cover actual caller
allow/deny semantics, missing WCF identity rejection, UI reason/cancel controls,
state serialization and a harmless authenticated WCF contract probe. The probe
does not exercise actual native membership changes. Build checks inspect MSI
payload; they do not prove install/upgrade/uninstall behavior. Real service,
WinForms tray behavior, sleep and MSI lifecycle require a disposable Windows VM.

- [ ] Request as an allowed standard user; cancel, blank and whitespace input
      leave membership unchanged. A valid reason grants the service timeout.
      Test maximum length and target canned-only policy. Check event 102 contains
      SID, reason, request time, success/failure and expiry; denied attempts are
      logged, and entered newlines do not become forged log fields/lines.
- [ ] Call the old no-argument operation and the new operation with missing or
      overlong reasons using a separate authenticated WCF client: both refuse
      access. A denied user/group cannot grant or extend. For TCP test local and
      remote policy intersection; a local-only allowed user remains denied
      remotely. Remote UI cancel sends no grant.
- [ ] Compare the main-window panel, tray tooltip and menu with event expiry/service status. Check
      one-second countdown, click/menu, hidden main window, multiple UI instances,
      UI exit and restart. Service expiry must continue with every UI closed.
- [ ] Extensions disabled by default; enable all four settings above. Cancel
      leaves expiry unchanged. Success logs revised expiry and immediately
      updates countdown. Rapid and simultaneous requests against one expiry
      succeed at most once. Repeated fresh requests reach renewal or total cap.
- [ ] Disable extensions, deny the caller or lower a cap during a session;
      subsequent extensions fail. Test zero/negative/oversized policies, automatic
      non-expiring users and pre-edition records. Initial timeout overrides retain
      shorter duration, and overrides longer than the cap are clamped for new
      grants. Existing active sessions keep their already-granted expiry.
- [ ] At expiry the timer removes membership within its next normal ten-second
      tick (allow service load/removal retries). Test user-request removal,
      externally removed membership with both outside-process policies, configured
      logoff, remote-session cleanup and logout behavior.
- [ ] Restart UI: reconstruct existing expiry. Stop/restart service: tracked
      users removed. Simulate a service crash: persisted expired membership
      reconciled at recovery; never reset original start or renewal count.
- [ ] Sleep before/through expiry and resume; refresh and service removal occur
      without reopening UI. Check stale/unavailable tooltip during service outage;
      no extension is claimed successful without a service response.
- [ ] Install clean; upgrade upstream 2.4.1 during a tracked session; upgrade a
      prior custom version; uninstall during a tracked session. Check installed
      version, service/files, log evidence, revoked membership, preferences/GPO
      and data cleanup. Repeat localized installer cases before managed rollout.

No application installation or deployment is performed by this repository's
build/test automation. Record VM results and any signing evidence separately.


## Build evidence and remaining limits

Windows CI compiles both interfaces and the service, executes the policy and
Windows assertion harnesses, generates all four localized x64 MSIs and inspects
the MSI version and required payload. The artifact includes the exact source
commit, corresponding source and assertion output. Use those files and the
successful run conclusion to associate a verified binary with its source.

The build retains upstream warnings for native interop fields populated by
Windows and ICE69 for the optional remote shortcut referring to a file in a
separate component of the same feature. Upstream's ICE57 suppression remains.
These are not evidence of successful installation or upgrade. Interactive tray,
actual administrator-group changes, service/OS lifecycle, MSI install/upgrade/
uninstall and signing have not been exercised by the automated build. Complete
the checklist above on your managed Windows images before production rollout.
