#requires -Version 7.0
param([Parameter(Mandatory = $true)][string]$PackageDirectory)
$ErrorActionPreference = 'Stop'
$env:PYTHONUTF8 = '1'
$env:PYTHONIOENCODING = 'utf-8'
$env:CI = 'true'
$repoRoot = Split-Path -Parent $PSScriptRoot
$source = (Resolve-Path -LiteralPath $PackageDirectory).Path
$manifest = Get-Content -LiteralPath (Join-Path $source 'update.json') -Raw | ConvertFrom-Json
$artifacts = Join-Path $repoRoot 'artifacts'
$runDirectory = Join-Path $artifacts ('update-smoke-' + [Guid]::NewGuid().ToString('N'))
$install = Join-Path $runDirectory 'install'
$job = Join-Path $runDirectory 'job'
$payload = Join-Path $job 'payload'
New-Item -ItemType Directory -Path $install, $payload | Out-Null
$result = [ordered]@{ success = $false; kind = 'same-version packaged replacement'; version = $manifest.version; runDirectory = $runDirectory; checks = @(); error = $null }
$started = [Collections.Generic.List[Diagnostics.Process]]::new()
$newProcess = $null
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class SaruEditorSmokeWindows {
    private delegate bool Callback(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Callback callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int maximum);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    public static KeyValuePair<IntPtr, string>[] ForProcess(int processId) {
        var found = new List<KeyValuePair<IntPtr, string>>();
        EnumWindows((window, parameter) => {
            uint owner; GetWindowThreadProcessId(window, out owner);
            if (owner == processId && IsWindowVisible(window)) {
                var text = new StringBuilder(2048);
                GetWindowText(window, text, text.Capacity);
                found.Add(new KeyValuePair<IntPtr, string>(window, text.ToString()));
            }
            return true;
        }, IntPtr.Zero);
        return found.ToArray();
    }
    public static bool Close(int processId, IntPtr window) {
        uint owner; GetWindowThreadProcessId(window, out owner);
        return owner == processId && PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
    }
}
'@

function Start-OwnedProcess([string]$Executable, [string[]]$Arguments) {
    $start = [Diagnostics.ProcessStartInfo]::new($Executable)
    $start.UseShellExecute = $false
    $start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    $start.WorkingDirectory = [IO.Path]::GetDirectoryName($Executable)
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::Start($start)
    $started.Add($process)
    return $process
}
function Wait-File([string]$Path, [Diagnostics.Process]$Process, [int]$Seconds) {
    $deadline = [DateTime]::UtcNow.AddSeconds($Seconds)
    while (-not (Test-Path -LiteralPath $Path)) {
        if ($Process.HasExited) { throw "Process $($Process.Id) exited before $Path (code $($Process.ExitCode))." }
        if ([DateTime]::UtcNow -gt $deadline) { throw "Timed out waiting for $Path." }
        Start-Sleep -Milliseconds 100
    }
}
function Wait-DocumentWindow([Diagnostics.Process]$Process, [string]$Name) {
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    do {
        $Process.Refresh()
        if ($Process.HasExited) { throw 'The test app exited before showing its document.' }
        $windows = @([SaruEditorSmokeWindows]::ForProcess($Process.Id))
        $matching = @($windows | Where-Object { $_.Value.Contains($Name) })
        if ($matching.Count -eq 1) { return $matching[0].Key }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Restored document window was not found: $Name. Observed titles: $($windows.Value -join ', ')"
}

try {
    $names = @('SaruEditor.exe', 'SaruEditor.Updater.exe', 'LICENSE', 'third-party-licenses.txt', 'update.json')
    foreach ($name in $names) {
        Copy-Item -LiteralPath (Join-Path $source $name) -Destination $install
        Copy-Item -LiteralPath (Join-Path $source $name) -Destination $payload
    }
    $sample = Join-Path $runDirectory 'sample.py'
    [IO.File]::WriteAllText($sample, "# Update smoke test`r`nprint('hello')`r`n", [Text.UTF8Encoding]::new($false))
    $sampleHash = (Get-FileHash -LiteralPath $sample -Algorithm SHA256).Hash
    $sessionPath = Join-Path $job 'session.json'
    $session = [ordered]@{
        Path = $sample; IsEditMode = $false; CaretOffset = 4; SelectionStart = 4; SelectionLength = 0
        VerticalOffset = 0; HorizontalOffset = 0; Zoom = 110; WordWrap = $false; LanguageId = 'auto'
        Left = 60; Top = 60; Width = 1000; Height = 700; IsMaximized = $false
    }
    [IO.File]::WriteAllText($sessionPath, (ConvertTo-Json -InputObject @($session) -Depth 4), [Text.UTF8Encoding]::new($false))
    $original = Start-OwnedProcess (Join-Path $install 'SaruEditor.exe') @($sample)
    $originalWindow = Wait-DocumentWindow $original 'sample.py'
    $result.checks += 'original packaged app opened sample.py'
    $helperPath = Join-Path $job 'SaruEditor.Updater.exe'
    Copy-Item -LiteralPath (Join-Path $install 'SaruEditor.Updater.exe') -Destination $helperPath
    $plan = [ordered]@{
        installDirectory = $install; payloadDirectory = $payload; version = $manifest.version
        sessionPath = $sessionPath; processId = $original.Id; processStartTicks = $original.StartTime.ToUniversalTime().Ticks
    }
    $planPath = Join-Path $job 'plan.json'
    [IO.File]::WriteAllText($planPath, ($plan | ConvertTo-Json), [Text.UTF8Encoding]::new($false))
    $helper = Start-OwnedProcess $helperPath @('--plan', $planPath)
    Wait-File (Join-Path $job 'accepted') $helper 20
    $result.checks += 'copied updater validated package and acknowledged startup'
    if (-not [SaruEditorSmokeWindows]::Close($original.Id, $originalWindow)) { throw 'Could not close the original test app gracefully.' }
    if (-not $original.WaitForExit(10000)) { throw 'Original test app did not exit.' }
    $result.checks += 'original app exited gracefully'
    if (-not $helper.WaitForExit(55000) -or $helper.ExitCode -ne 0) { throw 'Updater helper did not report successful verified startup.' }
    $isolatedExecutable = Join-Path $install 'SaruEditor.exe'
    $matches = @([Diagnostics.Process]::GetProcessesByName('SaruEditor') | Where-Object {
        try { $_.MainModule.FileName -eq $isolatedExecutable -and $_.Id -ne $original.Id } catch { $false }
    })
    if ($matches.Count -ne 1) { throw 'Expected exactly one restarted process from the isolated test installation.' }
    $newProcess = $matches[0]
    $started.Add($newProcess)
    $restoredWindow = Wait-DocumentWindow $newProcess 'sample.py'
    $result.checks += 'replacement app wrote readiness marker and restored sample.py window'
    foreach ($name in $names) {
        if ((Get-FileHash -LiteralPath (Join-Path $install $name) -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath (Join-Path $payload $name) -Algorithm SHA256).Hash) {
            # update.json is serialized again by the updater, so compare its semantic fields below.
            if ($name -ne 'update.json') { throw "Installed file differs from verified payload: $name" }
        }
    }
    $installedManifest = Get-Content -LiteralPath (Join-Path $install 'update.json') -Raw | ConvertFrom-Json
    if ($installedManifest.version -ne $manifest.version) { throw 'Installed manifest has the wrong version.' }
    $result.checks += 'installed executable, updater, notices, and manifest match package'
    if ((Get-FileHash -LiteralPath $sample -Algorithm SHA256).Hash -ne $sampleHash) { throw 'The sample document changed.' }
    $result.checks += 'document bytes remained unchanged'
    if (-not [SaruEditorSmokeWindows]::Close($newProcess.Id, $restoredWindow) -or -not $newProcess.WaitForExit(10000)) { throw 'Replacement app did not close gracefully.' }
    $result.checks += 'replacement app closed gracefully'
    if (-not $helper.WaitForExit(10000) -or $helper.ExitCode -ne 0) { throw 'Updater helper failed.' }
    $result.success = $true
} catch {
    $result.error = $_.Exception.Message
    throw
} finally {
    foreach ($process in $started) {
        try {
            if (-not $process.HasExited) {
                $null = $process.CloseMainWindow()
                if (-not $process.WaitForExit(5000)) { $process.Kill(); $null = $process.WaitForExit(5000) }
            }
        } catch { Write-Warning "Could not clean up owned test process $($process.Id): $($_.Exception.Message)" }
        $process.Dispose()
    }
    [IO.File]::WriteAllText((Join-Path $artifacts 'update-smoke-result.json'), ($result | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($false))
    Write-Output ($result | ConvertTo-Json -Depth 5)
}
