param([string]$Binary = 'build\HG2283-Toolkit.exe')
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path $PSScriptRoot)
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
& "$fx\csc.exe" /nologo /platform:x64 /optimize+ /out:build\LayoutBench.exe "/reference:$fx\WPF\WindowsBase.dll" "/reference:$fx\WPF\PresentationFramework.dll" "/reference:$fx\WPF\PresentationCore.dll" /reference:System.Xaml.dll tests\LayoutBench.cs
if ($LASTEXITCODE) { throw 'Benchmark build failed' }
foreach ($pass in 1..3) {
    & .\build\LayoutBench.exe $Binary
    if ($LASTEXITCODE) { throw 'Benchmark failed' }
}
