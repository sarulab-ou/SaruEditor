param(
    [string]$PackageDirectory,
    [string]$OutputDirectory,
    [string]$Makensis,
    [string]$WslNsisRoot,
    [ValidatePattern('^SaruEditor(?:Smoke-[0-9a-f]+)?$')][string]$ProductName = 'SaruEditor'
)

$ErrorActionPreference = 'Stop'
$env:PYTHONUTF8 = '1'
$env:PYTHONIOENCODING = 'utf-8'
$env:CI = 'true'
$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $PackageDirectory) {
    [xml]$buildProperties = Get-Content -LiteralPath (Join-Path $repoRoot 'Directory.Build.props') -Raw
    $version = [string]$buildProperties.Project.PropertyGroup.Version
    $PackageDirectory = Join-Path $repoRoot "artifacts/SaruEditor_${version}_win-x64"
}
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $repoRoot 'artifacts' }
$payload = (Resolve-Path -LiteralPath $PackageDirectory).ProviderPath
$manifest = Get-Content -LiteralPath (Join-Path $payload 'update.json') -Raw | ConvertFrom-Json
if ($manifest.schema -ne 1 -or $manifest.version -cnotmatch '^[0-9]+\.[0-9]+\.[0-9]+$') {
    throw 'Invalid update.json schema or version.'
}
$names = @('SaruEditor.exe', 'SaruEditor.Updater.exe', 'LICENSE', 'third-party-licenses.txt')
if (@($manifest.files).Count -ne $names.Count) { throw 'Invalid number of payload files in update.json.' }
foreach ($name in $names) {
    $entry = @($manifest.files | Where-Object { $_.name -ceq $name })
    $file = Get-Item -LiteralPath (Join-Path $payload $name)
    if ($entry.Count -ne 1 -or $file.PSIsContainer -or $file.Length -ne $entry[0].length -or
        (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne $entry[0].sha256) {
        throw "Payload file differs from update.json: $name"
    }
}

function ConvertTo-WslPath([string]$Path) {
    $absolute = [IO.Path]::GetFullPath($Path)
    if ($absolute -notmatch '^([A-Za-z]):\\(.*)$') { throw "Expected a Windows drive path: $Path" }
    return '/mnt/' + $Matches[1].ToLowerInvariant() + '/' + $Matches[2].Replace('\', '/')
}

if ($Makensis -and $WslNsisRoot) { throw 'Choose either -Makensis or -WslNsisRoot.' }
if (-not $WslNsisRoot -and -not $Makensis) {
    $compiler = Get-Command 'makensis.exe' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($compiler) { $Makensis = $compiler.Source }
    if (-not $Makensis) {
        foreach ($root in @(${env:ProgramFiles(x86)}, $env:ProgramFiles)) {
            if (-not $root) { continue }
            $candidate = Join-Path $root 'NSIS/makensis.exe'
            if (Test-Path -LiteralPath $candidate -PathType Leaf) { $Makensis = $candidate; break }
        }
    }
    if (-not $Makensis) { throw 'NSIS is required. Install NSIS or provide -Makensis or -WslNsisRoot.' }
}

$output = (New-Item -ItemType Directory -Force -Path $OutputDirectory).FullName
$setupName = "${ProductName}_$($manifest.version)_x64-setup.exe"
$setup = Join-Path $output $setupName
$temporary = Join-Path $output ('.setup-' + [Guid]::NewGuid().ToString('N') + '.exe')
$checksum = "$setup.sha256"
if ((Test-Path -LiteralPath $setup) -or (Test-Path -LiteralPath $checksum)) { throw "Output already exists: $setup" }
$source = Join-Path $repoRoot 'installer/SaruEditor.nsi'
try {
    if ($WslNsisRoot) {
        $nsis = ConvertTo-WslPath $WslNsisRoot
        $wslPayload = ConvertTo-WslPath $payload
        $wslOutput = ConvertTo-WslPath $temporary
        & wsl.exe --cd (ConvertTo-WslPath $repoRoot) --exec env "NSISDIR=$nsis/usr/share/nsis" "$nsis/usr/bin/makensis" `
            -WX -V2 "-DAPP_VERSION=$($manifest.version)" "-DPAYLOAD_DIR=$wslPayload" `
            "-DSETUP_EXE=$wslOutput" "-DPRODUCT_NAME=$ProductName" (ConvertTo-WslPath $source)
    } else {
        & $Makensis /WX /V2 "/DAPP_VERSION=$($manifest.version)" "/DPAYLOAD_DIR=$payload" `
            "/DSETUP_EXE=$temporary" "/DPRODUCT_NAME=$ProductName" $source
    }
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $temporary -PathType Leaf)) {
        throw "Installer compilation failed (exit code $LASTEXITCODE)."
    }
    [IO.File]::Move($temporary, $setup)
    $hash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText($checksum, "$hash  $setupName`n", [Text.UTF8Encoding]::new($false))
    Write-Output "Installer: $setup"
    Write-Output "SHA-256: $checksum"
} finally {
    if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary }
}
