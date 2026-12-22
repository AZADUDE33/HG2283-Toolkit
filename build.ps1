param([switch]$Preview)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fx 'csc.exe'
if (!(Test-Path -LiteralPath $csc)) { throw 'Requires Windows x64 and .NET Framework 4.8' }
$out = New-Item -ItemType Directory -Path 'build' -Force
$exe = Join-Path $out.FullName 'HG2283-Toolkit.exe'
$refs = @('WindowsBase','PresentationCore','PresentationFramework') | ForEach-Object {
    "/reference:$fx\WPF\$_.dll"
}
$sources = Get-ChildItem -Path 'src\*.cs' -File | Sort-Object Name | ForEach-Object FullName
& $csc /nologo /target:winexe /platform:x64 /langversion:5 /optimize+ /debug- /warnaserror+ /codepage:65001 /win32icon:docs\app.ico /reference:System.Xaml.dll /reference:System.Security.dll /reference:System.Numerics.dll $refs "/out:$exe" $sources
if ($LASTEXITCODE) { throw 'Build failed' }
$cli = Join-Path $out.FullName 'HGScan.exe'
& $csc /nologo /target:exe /platform:x64 /langversion:5 /optimize+ /debug- /warnaserror+ /codepage:65001 /win32icon:docs\app.ico /reference:System.Numerics.dll "/out:$cli" src\DiskInventory.cs src\DiskReader.cs src\Health.cs cli\HGScan.cs
if ($LASTEXITCODE) { throw 'Console build failed' }
& $cli --self-test
if ($LASTEXITCODE) { throw 'Console self-test failed' }
function Invoke-OfflineCheck([string[]] $Arguments) {
    $child = Start-Process -FilePath $exe -WorkingDirectory $PSScriptRoot -WindowStyle Hidden -ArgumentList $Arguments -PassThru -Wait -RedirectStandardError (Join-Path $out.FullName 'errors.txt')
    if ($child.ExitCode) {
        Get-Content (Join-Path $out.FullName 'errors.txt')
        throw "Offline check failed with exit code $($child.ExitCode)"
    }
}
Invoke-OfflineCheck @('--self-test')
& $csc /nologo /target:exe /main:UiSmoke /platform:x64 /langversion:5 /optimize+ /debug- /warnaserror+ /codepage:65001 /reference:System.Xaml.dll /reference:System.Security.dll /reference:System.Numerics.dll $refs /out:build\UiSmoke.exe $sources tests\UiSmoke.cs
if ($LASTEXITCODE) { throw 'UI test build failed' }
& .\build\UiSmoke.exe
if ($LASTEXITCODE) { throw 'UI test failed' }
if ($Preview) { Invoke-OfflineCheck @('--preview','docs') }
Write-Output "Offline checks passed. $exe"
Get-FileHash -Path $exe,$cli -Algorithm SHA256 | Format-List Hash
