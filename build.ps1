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
function Invoke-OfflineCheck([string[]] $Arguments) {
    $child = Start-Process -FilePath $exe -WorkingDirectory $PSScriptRoot -WindowStyle Hidden -ArgumentList $Arguments -PassThru -Wait -RedirectStandardError (Join-Path $out.FullName 'errors.txt')
    if ($child.ExitCode) {
        Get-Content (Join-Path $out.FullName 'errors.txt')
        throw "Offline check failed with exit code $($child.ExitCode)"
    }
}
Invoke-OfflineCheck @('--self-test')
if ($Preview) { Invoke-OfflineCheck @('--preview','docs') }
Write-Output "Offline checks passed. $exe"
Get-FileHash $exe -Algorithm SHA256 | Format-List Hash
