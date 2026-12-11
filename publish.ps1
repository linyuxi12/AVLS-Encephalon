#requires -Version 7.0
[CmdletBinding()]
param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist'), [string]$DotNet = 'dotnet')

$ErrorActionPreference = 'Stop'
if (-not (Get-Command $DotNet -ErrorAction SilentlyContinue)) {
    $localSdk = Join-Path $env:LOCALAPPDATA 'Temp/avls-encephalon-sdk9/dotnet.exe'
    if ($DotNet -ne 'dotnet' -or !(Test-Path -LiteralPath $localSdk)) { throw '.NET 9 SDK is required.' }
    $DotNet = $localSdk
}
$releaseProject = Join-Path $PSScriptRoot 'src/Avls.Encephalon/Avls.Encephalon.csproj'
$version = ([xml](Get-Content -Raw -LiteralPath $releaseProject)).Project.PropertyGroup.Version
$output = [IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($output) | Out-Null
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$stage = Join-Path $tempRoot ('avls-brain-publish-' + [guid]::NewGuid().ToString('N'))
$bundle = Join-Path $stage 'bundle'
[IO.Directory]::CreateDirectory($bundle) | Out-Null

function Run-DotNet([string[]]$Arguments) {
    & $DotNet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet failed with exit code $LASTEXITCODE." }
}
function Copy-Entry([string]$RelativePath) {
    $dest = Join-Path $bundle $RelativePath
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest)) | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $RelativePath) -Destination $dest
}

Push-Location -LiteralPath $PSScriptRoot
try {
    $runner = Join-Path $bundle 'tools/verify'
    Run-DotNet @('publish','test/Encephalon.Smoke','-c','Release','-o',$runner,'--no-self-contained',
        '--artifacts-path',(Join-Path $stage 'build'),'-p:DebugType=None','-p:DebugSymbols=false',
        '-p:UseAppHost=false','-p:UseSharedCompilation=false','-m:1','--nologo','-v:q')
    $testDll = Join-Path $runner 'Encephalon.Smoke.dll'
    Run-DotNet @($testDll)
    [IO.Directory]::CreateDirectory((Join-Path $bundle 'results')) | Out-Null
    Run-DotNet @($testDll, 'study', (Join-Path $bundle 'results/composition.json'))

    $plugin = Join-Path $bundle 'plugin'
    [IO.Directory]::CreateDirectory($plugin) | Out-Null
    foreach ($name in 'Avls.Encephalon.dll','Avls.Encephalon.xml') {
        Copy-Item -LiteralPath (Join-Path $runner $name) -Destination $plugin
    }
    foreach ($name in 'README.md','LICENSE','Directory.Build.props','global.json','run-tests.cmd','publish.ps1') {
        Copy-Entry $name
    }
    foreach ($name in 'docs','src','test','samples') {
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot $name) -Recurse -File) {
            $relative = [IO.Path]::GetRelativePath($PSScriptRoot, $file.FullName)
            if ($relative -match '(^|[\\/])(bin|obj)([\\/]|$)') { continue }
            if ($file.Extension -in '.cs','.csproj','.md') { Copy-Entry $relative }
        }
    }
    $checks = foreach ($file in Get-ChildItem -LiteralPath $bundle -Recurse -File | Sort-Object FullName) {
        $relative = [IO.Path]::GetRelativePath($bundle, $file.FullName).Replace('\','/')
        '{0}  {1}' -f (Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant(),$relative
    }
    $checks | Set-Content -LiteralPath (Join-Path $bundle 'SHA256SUMS') -Encoding utf8NoBOM
    $name = "AVLS-Encephalon-$version.zip"
    $archive = Join-Path $stage $name
    [IO.Compression.ZipFile]::CreateFromDirectory($bundle, $archive)
    $checksum = (Get-FileHash -LiteralPath $archive).Hash.ToLowerInvariant()
    Copy-Item -LiteralPath $archive -Destination (Join-Path $output $name) -Force
    "$checksum  $name" | Set-Content -LiteralPath (Join-Path $output "$name.sha256") -Encoding ascii
    Copy-Item -LiteralPath (Join-Path $bundle 'results/composition.json') -Destination (Join-Path $output "AVLS-Encephalon-$version.study.json") -Force
    Write-Output (Join-Path $output $name)
} finally {
    Pop-Location
    $resolved = [IO.Path]::GetFullPath($stage)
    if ([IO.Path]::GetDirectoryName($resolved).TrimEnd('\','/') -eq $tempRoot.TrimEnd('\','/') -and
        [IO.Path]::GetFileName($resolved) -match '^avls-brain-publish-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
