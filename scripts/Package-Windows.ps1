param(
    [Parameter(Mandatory)]
    [ValidatePattern('^v?\d+\.\d+\.\d+([.-][0-9A-Za-z.-]+)?$')]
    [string]$Version,
    [Parameter(Mandatory)]
    [string]$UnityEditor,
    [string]$BuildDirectory,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (!$BuildDirectory) { $BuildDirectory = Join-Path $root 'Build' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'Build/Releases' }
$BuildDirectory = (Resolve-Path -LiteralPath $BuildDirectory).Path

$projectVersion = (Select-String -LiteralPath (Join-Path $root 'ProjectSettings/ProjectVersion.txt') -Pattern '^m_EditorVersion: (\S+)$').Matches[0].Groups[1].Value
$player = Get-Item -LiteralPath (Join-Path $BuildDirectory 'UnityPlayer.dll')
$editor = Get-Item -LiteralPath $UnityEditor
foreach ($binary in @($player, $editor)) {
    if (($binary.VersionInfo.ProductVersion -split '[ _]')[0] -ne $projectVersion) {
        throw "$($binary.Name) has version $($binary.VersionInfo.ProductVersion). Expected Unity $projectVersion."
    }
}
if (!(Test-Path -LiteralPath (Join-Path $BuildDirectory 'MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll') -PathType Leaf)) {
    throw 'Build the Windows x64 Player with Mono before packaging.'
}

$noticeDirectory = Join-Path $root 'docs/third-party'
$lock = (Get-Content -Encoding UTF8 -Raw -LiteralPath (Join-Path $root 'Packages/packages-lock.json') | ConvertFrom-Json).dependencies
$vrmRevision = (Get-Content -Raw -LiteralPath (Join-Path $noticeDirectory 'UniVRM-revision.txt')).Trim()
if ($lock.'com.vrmc.vrm'.hash -ne $vrmRevision -or $lock.'com.vrmc.gltf'.hash -ne $vrmRevision) {
    throw 'Update the bundled UniVRM/MToon license and revision to match packages-lock.json.'
}

# Copy the Windows Player files explicitly. Build can contain old builds and Unity backup folders.
$files = [ordered]@{}
foreach ($name in @('VRMPosingStudio.exe', 'UnityPlayer.dll', 'UnityCrashHandler64.exe')) {
    $files[$name] = Join-Path $BuildDirectory $name
}
foreach ($name in @('dstorage.dll', 'dstoragecore.dll', 'WinPixEventRuntime.dll')) {
    $path = Join-Path $BuildDirectory $name
    if (Test-Path -LiteralPath $path -PathType Leaf) { $files[$name] = $path }
}
foreach ($name in @('VRMPosingStudio_Data', 'MonoBleedingEdge', 'D3D12')) {
    $path = Join-Path $BuildDirectory $name
    if ($name -eq 'D3D12' -and !(Test-Path -LiteralPath $path -PathType Container)) { continue }
    foreach ($file in Get-ChildItem -LiteralPath $path -File -Recurse) {
        $relativePath = $file.FullName.Substring($BuildDirectory.Length + 1).Replace('\', '/')
        $files[$relativePath] = $file.FullName
    }
}
foreach ($name in @('LICENSE', 'README.md', 'WINDOWS-TERMS.md', 'THIRD-PARTY-NOTICES.txt')) {
    $files[$name] = Join-Path $root $name
}
foreach ($name in @("Unity-Player-Windows-Mono-$projectVersion.pdf", 'Unity-Companion-License.txt', 'UniVRM-MToon-MIT.txt')) {
    $files["ThirdPartyNotices/$name"] = Join-Path $noticeDirectory $name
}

$packageCache = Join-Path $root 'Library/PackageCache'
$packageIds = @(
    'com.vrmc.gltf',
    'com.unity.collections',
    'com.unity.inputsystem',
    'com.unity.mathematics',
    'com.unity.profiling.core',
    'com.unity.render-pipelines.core',
    'com.unity.render-pipelines.universal',
    'com.unity.render-pipelines.universal-config',
    'com.unity.shadergraph',
    'com.unity.timeline',
    'com.unity.ugui'
)
foreach ($id in $packageIds) {
    $lockedVersion = $lock.PSObject.Properties[$id].Value.version
    $packages = @(Get-ChildItem -LiteralPath $packageCache -Filter "$id@*" -Directory | Where-Object {
        $package = Get-Content -Encoding UTF8 -Raw -LiteralPath (Join-Path $_.FullName 'package.json') | ConvertFrom-Json
        $package.name -eq $id -and (
            $package.version -eq $lockedVersion -or $lockedVersion.EndsWith("#v$($package.version)")
        )
    })
    if ($packages.Count -ne 1) {
        throw "Expected one resolved copy of $id ($lockedVersion). Open the Unity project and resolve packages first."
    }
    $notices = @(Get-ChildItem -LiteralPath $packages[0].FullName -File | Where-Object {
        $_.Name -match '^(licen[cs]e|(?:third[ _-]*party[ _-]*)?notices?)(\.(txt|md))?$'
    })
    if (!$notices) { throw "License or notice missing for $id." }
    foreach ($file in $notices) {
        $files["ThirdPartyNotices/$id/$($file.Name)"] = $file.FullName
    }
}

# Burst 2 ships its notices with the Editor, outside its UPM package.
foreach ($name in @('LICENSE.md', 'Third Party Notices.md')) {
    $files["ThirdPartyNotices/com.unity.burst/$name"] = Join-Path $editor.DirectoryName "Data/Tools/Burst/$name"
}
foreach ($file in $files.Values) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Required release file missing: $file" }
}
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$zipPath = Join-Path (Resolve-Path -LiteralPath $OutputDirectory).Path "VRMPosingStudio-$Version-win64.zip"
if (Test-Path -LiteralPath $zipPath) { throw "Release archive already exists: $zipPath" }

Add-Type -AssemblyName System.IO.Compression.FileSystem
$tempZip = "$zipPath.$([Guid]::NewGuid().ToString('N')).tmp"
try {
    $zip = [IO.Compression.ZipFile]::Open($tempZip, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entry in $files.GetEnumerator()) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $zip, $entry.Value, "VRMPosingStudio/$($entry.Key)", [IO.Compression.CompressionLevel]::Optimal
            ) | Out-Null
        }
    } finally {
        $zip.Dispose()
    }
    [IO.File]::Move($tempZip, $zipPath)
} finally {
    if (Test-Path -LiteralPath $tempZip) { Remove-Item -LiteralPath $tempZip }
}
Write-Output $zipPath
