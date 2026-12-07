$Configuration = 'Release'
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    if (-not (Get-Command msbuild -ErrorAction SilentlyContinue)) {
        throw 'Run this script in Developer PowerShell for Visual Studio 2022 with the .NET desktop build tools and .NET Framework 4.8 targeting pack installed.'
    }
    $sourceChanges = & git status --porcelain
    if ($LASTEXITCODE -ne 0 -or $sourceChanges) { throw 'Build from a clean, committed checkout so the source archive matches the binaries.' }
    New-Item artifacts, Installers -ItemType Directory -Force | Out-Null
    & dotnet run --project Tests/PolicyTests.csproj --configuration Release | Tee-Object artifacts/policy-tests.txt
    if ($LASTEXITCODE -ne 0) { throw 'Policy tests failed.' }
    & msbuild Setup/Setup.wixproj /restore /m /p:Configuration=$Configuration /p:Platform=x64 /bl:artifacts/installer.binlog
    if ($LASTEXITCODE -ne 0) { throw 'Application or WiX installer build failed.' }
    & msbuild Tests/WindowsTests.csproj /restore /m /p:Configuration=$Configuration /p:Platform=x64 /bl:artifacts/tests.binlog
    if ($LASTEXITCODE -ne 0) { throw 'Windows test build failed.' }
    & ".\Tests\bin\$Configuration x64\WindowsTests.exe" | Tee-Object artifacts/windows-tests.txt
    if ($LASTEXITCODE -ne 0) { throw 'Windows tests failed.' }
    $packages = @(Get-ChildItem "Setup/bin/$Configuration x64" -Filter '*.msi' -Recurse)
    if ($packages.Count -eq 0) { throw 'No installer was produced.' }
    # Inspect the MSI database without installing anything.
    $windowsInstaller = New-Object -ComObject WindowsInstaller.Installer
    foreach ($package in $packages) {
        $database = $windowsInstaller.OpenDatabase($package.FullName, 0)
        $view = $database.OpenView('SELECT `Value` FROM `Property` WHERE `Property` = ''ProductVersion''')
        $view.Execute()
        $record = $view.Fetch()
        if (-not $record -or $record.StringData(1) -ne '2.4.3') { throw 'Unexpected MSI version.' }
        $files = $database.OpenView('SELECT `FileName` FROM `File`')
        $files.Execute()
        $names = @()
        while ($entry = $files.Fetch()) { $names += $entry.StringData(1) }
        foreach ($required in @('MakeMeAdminService.exe', 'MakeMeAdminService.exe.config', 'MakeMeAdminUI.exe', 'MakeMeAdminUI.exe.config',
            'MakeMeAdminRemoteUI.exe', 'MakeMeAdminRemoteUI.exe.config', 'ProcessCommunication.dll', 'Settings.dll',
            'UserList.dll', 'Logging.dll', 'Enumerations.dll', 'LsaLogonSessions.dll', 'LICENSE.txt')) {
            if (-not ($names | Where-Object { ($_ -split '\|')[-1] -eq $required })) { throw "MSI is missing $required" }
        }
        $localeDirectory = Join-Path Installers $package.Directory.Name
        New-Item $localeDirectory -ItemType Directory -Force | Out-Null
        Copy-Item $package.FullName $localeDirectory -Force
    }
    # The convenient root package is always English; preserve all localized packages too.
    $english = @($packages | Where-Object { $_.Directory.Name -eq 'en-us' })
    if ($english.Count -ne 1) { throw 'Expected one English release installer.' }
    Copy-Item $english[0].FullName Installers -Force
    & git archive --format=zip --output=Installers/MakeMeAdmin-ReasonedAccess-source.zip HEAD
    if ($LASTEXITCODE -ne 0) { throw 'Corresponding source archive failed.' }
    $commit = & git rev-parse HEAD
    @("Source commit: $commit", "Configuration: $Configuration x64", 'Unsigned test build; not installed or deployed.',
        'MSI database checked for product version and required files.') | Set-Content Installers/BUILD-INFO.txt
    Copy-Item artifacts/windows-tests.txt, artifacts/policy-tests.txt, docs/REASONED-ACCESS.md, LICENSE Installers
    Copy-Item artifacts/main-ui-countdown.png Installers
    $installerRoot = (Resolve-Path Installers).Path
    Get-ChildItem Installers -File -Recurse | Where-Object Name -ne SHA256SUMS.txt | Get-FileHash -Algorithm SHA256 |
        ForEach-Object { "$($_.Hash.ToLowerInvariant())  $($_.Path.Substring($installerRoot.Length + 1).Replace('\', '/'))" } |
        Set-Content Installers/SHA256SUMS.txt
} finally { Pop-Location }
