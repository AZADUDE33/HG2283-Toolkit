# Package an explicit allowlist. Never collect a directory of device files.
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
& "$PSScriptRoot\build.ps1" -Preview
Add-Type -AssemblyName System.IO.Compression.FileSystem
$folder = New-Item -ItemType Directory -Path portable -Force
$name = 'HG2283-Toolkit-1.0.0-win-x64.zip'
$file = Join-Path $folder.FullName $name
$staging = Join-Path $PSScriptRoot ("build\" + [guid]::NewGuid().ToString('N') + '.zip')
$zip = [IO.Compression.ZipFile]::Open($staging, 'Create')
try {
    $allow = @('build/HG2283-Toolkit.exe', 'README.md', 'docs/RECOVERY.md',
               'docs/app.ico', 'docs/preview.png', 'docs/flash-id.png', 'docs/firmware.png')
    foreach ($source in $allow) {
        $entry = $source.Replace('build/', '')
        $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $PSScriptRoot $source), $entry)
    }
} finally {
    $zip.Dispose()
}
Move-Item -LiteralPath $staging -Destination $file -Force
$hashes = foreach ($path in @($file, 'build/HG2283-Toolkit.exe')) {
    (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + (Split-Path $path -Leaf)
}
$hashes | Set-Content -LiteralPath (Join-Path $folder.FullName 'SHA256SUMS.txt') -Encoding ascii
$hashes
