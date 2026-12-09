#requires -Version 7.0
param(
    [Parameter(Mandatory = $true)][string]$InstallerPath,
    [Parameter(Mandatory = $true)][string]$PackageDirectory,
    [Parameter(Mandatory = $true)][string]$ProductName
)
$ErrorActionPreference = 'Stop'
$env:PYTHONUTF8 = '1'
$env:PYTHONIOENCODING = 'utf-8'
$env:CI = 'true'
if ($ProductName -cnotmatch '^SaruEditorSmoke-[0-9a-f]{8,64}$') { throw 'Use a unique SaruEditorSmoke-<8 to 64 lowercase hex digits> test identity.' }
$installer = (Resolve-Path -LiteralPath $InstallerPath).Path
$package = (Resolve-Path -LiteralPath $PackageDirectory).Path
if ([Diagnostics.FileVersionInfo]::GetVersionInfo($installer).ProductName -cne $ProductName) {
    throw 'Installer ProductName must exactly match the isolated smoke identity. Production installers cannot be tested by this script.'
}
$repoRoot = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $repoRoot 'artifacts'
$fixture = Join-Path $artifacts ('installer-smoke-' + $ProductName)
$installDirectory = [IO.Path]::GetFullPath((Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) ('Programs\' + $ProductName)))
$menuDirectory = Join-Path ([Environment]::GetFolderPath('Programs')) $ProductName
$shortcutPath = Join-Path $menuDirectory ($ProductName + '.lnk')
$uninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\' + $ProductName
$settingsKey = 'Software\' + $ProductName
$installedExe = Join-Path $installDirectory 'SaruEditor.exe'
$installedUninstaller = Join-Path $installDirectory 'Uninstall.exe'
$copiedUninstaller = Join-Path $fixture 'Uninstall.exe'
$sentinel = Join-Path $installDirectory 'smoke-user-file.txt'
$ownedProcess = $null
$installationAttempted = $false
$payloadNames = @('SaruEditor.exe', 'SaruEditor.Updater.exe', 'LICENSE', 'third-party-licenses.txt', 'update.json')
$manifest = Get-Content -LiteralPath (Join-Path $package 'update.json') -Raw | ConvertFrom-Json
$expectedHashes = @{}
foreach ($name in $payloadNames) { $expectedHashes[$name] = (Get-FileHash -LiteralPath (Join-Path $package $name) -Algorithm SHA256).Hash }
$result = [ordered]@{
    success = $false; productName = $ProductName; version = $manifest.version
    installDirectory = $installDirectory; fixture = $fixture; checks = @(); error = $null; cleanupErrors = @()
}

function Get-TestRegistry([string]$KeyName) {
    $hive = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::CurrentUser, [Microsoft.Win32.RegistryView]::Registry64)
    try {
        $key = $hive.OpenSubKey($KeyName)
        if ($null -eq $key) { return $null }
        try {
            $values = @{}
            foreach ($name in $key.GetValueNames()) { $values[$name] = $key.GetValue($name) }
            return $values
        } finally { $key.Dispose() }
    } finally { $hive.Dispose() }
}
function Remove-TestRegistry([string]$KeyName) {
    if ($KeyName -ne $uninstallKey -and $KeyName -ne $settingsKey) { throw 'Refusing to remove an unrelated registry key.' }
    $hive = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::CurrentUser, [Microsoft.Win32.RegistryView]::Registry64)
    try { $hive.DeleteSubKeyTree($KeyName, $false) } finally { $hive.Dispose() }
}
function Same-Path([string]$Left, [string]$Right) {
    if (-not $Left -or -not $Right) { return $false }
    return [IO.Path]::GetFullPath($Left).TrimEnd('\').Equals([IO.Path]::GetFullPath($Right).TrimEnd('\'), [StringComparison]::OrdinalIgnoreCase)
}
function Check([bool]$Condition, [string]$Description) {
    if (-not $Condition) { throw $Description }
    $result.checks += $Description
    Write-Output "PASS $Description"
}
function Assert-Payload {
    foreach ($name in $payloadNames) {
        $path = Join-Path $installDirectory $name
        if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $expectedHashes[$name]) {
            throw "Installed payload mismatch: $name"
        }
    }
}
function Run-TestExecutable([string]$Executable, [string]$RawArguments = '/S') {
    $start = [Diagnostics.ProcessStartInfo]::new($Executable)
    $start.UseShellExecute = $false
    $start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    # NSIS _?= must be the last unquoted argument. This is a direct CreateProcess invocation, never a shell command.
    $start.Arguments = $RawArguments
    $start.WorkingDirectory = [IO.Path]::GetDirectoryName($Executable)
    $process = [Diagnostics.Process]::Start($start)
    try {
        if (-not $process.WaitForExit(60000)) {
            $process.Kill()
            $null = $process.WaitForExit(5000)
            throw 'The isolated installer or uninstaller exceeded 60 seconds.'
        }
        return $process.ExitCode
    } finally { $process.Dispose() }
}
function Stop-OwnedApp {
    if ($null -eq $ownedProcess) { return }
    if (-not $ownedProcess.HasExited) {
        if (-not (Same-Path $ownedProcess.MainModule.FileName $installedExe)) { throw 'Unexpected test process executable; refusing to stop it.' }
        # This fresh test process only displays an unchanged fixture. No user document is opened or edited.
        $ownedProcess.Kill()
        if (-not $ownedProcess.WaitForExit(10000)) { throw 'The isolated application did not stop.' }
    }
}

if (Test-Path -LiteralPath $fixture) { throw 'The test artifact fixture already exists. Use a fresh unique identity.' }
if (Test-Path -LiteralPath $installDirectory) { throw 'The isolated installation directory already exists.' }
if (Test-Path -LiteralPath $menuDirectory) { throw 'The isolated Start Menu folder already exists.' }
if ($null -ne (Get-TestRegistry $uninstallKey) -or $null -ne (Get-TestRegistry $settingsKey)) { throw 'The isolated product has existing registry state.' }
New-Item -ItemType Directory -Path $fixture | Out-Null
try {
    $installationAttempted = $true
    Check ((Run-TestExecutable $installer) -eq 0) 'silent per-user installation completed'
    Assert-Payload
    Check $true 'all five installed payload hashes match the ZIP package'
    Check (Test-Path -LiteralPath $installedUninstaller -PathType Leaf) 'uninstaller was installed'
    $registration = Get-TestRegistry $uninstallKey
    Check ($null -ne $registration -and $registration.DisplayName -ceq $ProductName -and $registration.DisplayVersion -eq $manifest.version) 'HKCU uninstall identity and version match the test package'
    Check (Same-Path $registration.InstallLocation $installDirectory) 'HKCU InstallLocation is the isolated per-user directory'
    Check ($registration.UninstallString -eq ('"' + $installedUninstaller + '"')) 'UninstallString quotes the isolated uninstaller path'
    Check ($registration.QuietUninstallString -eq ('"' + $installedUninstaller + '" /S')) 'QuietUninstallString uses the isolated silent uninstaller'
    Check (Test-Path -LiteralPath $shortcutPath -PathType Leaf) 'current-user Start Menu shortcut exists'
    $shell = New-Object -ComObject WScript.Shell
    try {
        $link = $shell.CreateShortcut($shortcutPath)
        try { Check (Same-Path $link.TargetPath $installedExe) 'Start Menu shortcut targets the installed application' }
        finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($link) }
    } finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) }
    Copy-Item -LiteralPath $installedUninstaller -Destination $copiedUninstaller

    $sample = Join-Path $fixture 'sample.py'
    [IO.File]::WriteAllText($sample, "# Installer smoke test`r`nprint('hello')`r`n", [Text.UTF8Encoding]::new($false))
    $sampleHash = (Get-FileHash -LiteralPath $sample -Algorithm SHA256).Hash
    $sessionPath = Join-Path $fixture 'session.json'
    [IO.File]::WriteAllText($sessionPath, (ConvertTo-Json -InputObject @([ordered]@{ Path = $sample; IsEditMode = $false; Zoom = 100; Width = 950; Height = 650; Left = 80; Top = 80 })), [Text.UTF8Encoding]::new($false))
    $ready = Join-Path $fixture 'app-ready'
    $start = [Diagnostics.ProcessStartInfo]::new($installedExe)
    $start.UseShellExecute = $false
    $start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    $start.WorkingDirectory = $installDirectory
    foreach ($argument in @('--restore-session', $sessionPath, '--update-ready', $ready)) { $start.ArgumentList.Add($argument) }
    $ownedProcess = [Diagnostics.Process]::Start($start)
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    while (-not (Test-Path -LiteralPath $ready)) {
        if ($ownedProcess.HasExited -or [DateTime]::UtcNow -gt $deadline) { throw 'The installed application did not confirm startup.' }
        Start-Sleep -Milliseconds 100
    }
    Check (-not $ownedProcess.HasExited -and (Get-Content -LiteralPath $ready -Raw) -eq $manifest.version) 'installed application opened the fixture and confirmed readiness'
    Check ((Run-TestExecutable $installer) -eq 2) 'reinstallation is rejected while the installed application is running'
    Assert-Payload
    Check $true 'running-app guard leaves every payload file unchanged'
    Check ((Run-TestExecutable $copiedUninstaller ('/S _?=' + $installDirectory)) -eq 2) 'uninstallation is rejected while the installed application is running'
    Assert-Payload
    Stop-OwnedApp
    Check ((Run-TestExecutable $installer) -eq 0) 'the same version can be reinstalled after the application closes'
    Assert-Payload

    $lockPath = Join-Path $installDirectory '.sarueditor-update.lock'
    $updateLock = [IO.FileStream]::new($lockPath, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    try {
        Check ((Run-TestExecutable $installer) -eq 2) 'reinstallation is rejected while the updater lock is held'
        Check ((Run-TestExecutable $copiedUninstaller ('/S _?=' + $installDirectory)) -eq 2) 'uninstallation is rejected while the updater lock is held'
        Assert-Payload
        Check $true 'update-lock guard leaves every payload file unchanged'
    } finally { $updateLock.Dispose() }
    [IO.File]::WriteAllText($sentinel, 'This unrelated user file must survive uninstall.', [Text.UTF8Encoding]::new($false))
    $sentinelHash = (Get-FileHash -LiteralPath $sentinel -Algorithm SHA256).Hash
    Check ((Run-TestExecutable $copiedUninstaller ('/S _?=' + $installDirectory)) -eq 0) 'silent uninstallation completed'
    foreach ($name in @($payloadNames) + @('Uninstall.exe', '.sarueditor-update.lock')) {
        if (Test-Path -LiteralPath (Join-Path $installDirectory $name)) { throw "Uninstaller left owned file: $name" }
    }
    Check $true 'uninstaller removed only the known application files'
    Check ((Get-FileHash -LiteralPath $sentinel -Algorithm SHA256).Hash -eq $sentinelHash) 'uninstaller preserved the unrelated user file'
    Check ($null -eq (Get-TestRegistry $uninstallKey) -and $null -eq (Get-TestRegistry $settingsKey)) 'uninstaller removed its isolated registry keys'
    Check (-not (Test-Path -LiteralPath $shortcutPath)) 'uninstaller removed its Start Menu shortcut'
    Check ((Get-FileHash -LiteralPath $sample -Algorithm SHA256).Hash -eq $sampleHash) 'document fixture bytes remained unchanged'
    [IO.File]::Delete($sentinel)
    [IO.Directory]::Delete($installDirectory, $false)
    if (Test-Path -LiteralPath $menuDirectory) { [IO.Directory]::Delete($menuDirectory, $false) }
    $result.success = $true
} catch {
    $result.error = $_.Exception.Message
    throw
} finally {
    try { Stop-OwnedApp } catch { $result.cleanupErrors += $_.Exception.Message }
    if ($null -ne $ownedProcess) { $ownedProcess.Dispose() }
    if ($installationAttempted -and -not $result.success) {
        try {
            # Preflight proved this exact unique product had no prior state. Only known test-owned files are removed.
            if (Test-Path -LiteralPath $installDirectory) {
                if ([IO.File]::GetAttributes($installDirectory).HasFlag([IO.FileAttributes]::ReparsePoint)) { throw 'Refusing cleanup of a redirected test installation.' }
                foreach ($name in @($payloadNames) + @('Uninstall.exe', '.sarueditor-update.lock', 'smoke-user-file.txt')) {
                    $file = Join-Path $installDirectory $name
                    if (Test-Path -LiteralPath $file) { [IO.File]::Delete($file) }
                }
                [IO.Directory]::Delete($installDirectory, $false)
            }
            if (Test-Path -LiteralPath $shortcutPath) { [IO.File]::Delete($shortcutPath) }
            if (Test-Path -LiteralPath $menuDirectory) { [IO.Directory]::Delete($menuDirectory, $false) }
            Remove-TestRegistry $uninstallKey
            Remove-TestRegistry $settingsKey
        } catch { $result.cleanupErrors += $_.Exception.Message }
    }
    [IO.File]::WriteAllText((Join-Path $artifacts 'installer-smoke-result.json'), ($result | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($false))
    Write-Output ($result | ConvertTo-Json -Depth 5)
}
