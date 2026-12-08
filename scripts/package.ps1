param([string]$Version = '')
$ErrorActionPreference = 'Stop'
$env:PYTHONUTF8 = '1'
$env:PYTHONIOENCODING = 'utf-8'
$env:CI = 'true'
$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $Version) {
    [xml]$buildProperties = Get-Content -LiteralPath (Join-Path $repoRoot 'Directory.Build.props') -Raw
    $Version = [string]$buildProperties.Project.PropertyGroup.Version
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw 'Version must be major.minor.patch.' }
$artifacts = Join-Path $repoRoot 'artifacts'
$publish = Join-Path $artifacts ('SaruEditor_' + $Version + '_win-x64')
$appBuild = Join-Path $artifacts ('publish-app-' + $Version)
$helperBuild = Join-Path $artifacts ('publish-updater-' + $Version)
if (Test-Path -LiteralPath $publish) { throw "Output already exists: $publish. Choose a new version or remove this build output after inspection." }
Push-Location $repoRoot
try {
    & dotnet publish 'src/SaruEditor/SaruEditor.csproj' -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false "-p:Version=$Version" -o $appBuild
    if ($LASTEXITCODE -ne 0) { throw 'Application publish failed.' }
    & dotnet publish 'src/SaruEditor.Updater/SaruEditor.Updater.csproj' -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false "-p:Version=$Version" -o $helperBuild
    if ($LASTEXITCODE -ne 0) { throw 'Updater publish failed.' }
    New-Item -ItemType Directory -Path $publish | Out-Null
    Copy-Item -LiteralPath (Join-Path $appBuild 'SaruEditor.exe') -Destination $publish
    Copy-Item -LiteralPath (Join-Path $helperBuild 'SaruEditor.Updater.exe') -Destination $publish
    Copy-Item -LiteralPath (Join-Path $repoRoot 'LICENSE') -Destination $publish
    Copy-Item -LiteralPath (Join-Path $repoRoot 'docs/third-party-licenses.txt') -Destination $publish
    $names = @('SaruEditor.exe', 'SaruEditor.Updater.exe', 'LICENSE', 'third-party-licenses.txt')
    $files = @($names | ForEach-Object {
        $path = Join-Path $publish $_
        [ordered]@{ name = $_; length = (Get-Item -LiteralPath $path).Length; sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
    })
    $manifest = [ordered]@{ schema = 1; version = $Version; files = $files }
    [IO.File]::WriteAllText((Join-Path $publish 'update.json'), ($manifest | ConvertTo-Json -Depth 4), [Text.UTF8Encoding]::new($false))
    $zip = Join-Path $artifacts ('SaruEditor_' + $Version + '_win-x64.zip')
    if (Test-Path -LiteralPath $zip) { throw "Archive already exists: $zip" }
    Compress-Archive -LiteralPath @($names + @('update.json') | ForEach-Object { Join-Path $publish $_ }) -DestinationPath $zip -CompressionLevel Optimal
    $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText((Join-Path $artifacts 'SHA256SUMS.txt'), ($hash + '  ' + [IO.Path]::GetFileName($zip) + "`n"), [Text.UTF8Encoding]::new($false))
    Write-Output "Packaged: $zip"
    Write-Output "Run: $(Join-Path $publish 'SaruEditor.exe')"
} finally { Pop-Location }
