param([string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = if ($OutputDirectory) { $OutputDirectory } else { Join-Path $root 'candidate' }
& (Join-Path $root 'build.ps1') -OutputDirectory $out
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources = @(Get-ChildItem -LiteralPath (Join-Path $root 'src'),$PSScriptRoot -Filter '*.cs' | ForEach-Object FullName)
foreach ($test in 'QuotaTests','AuditTests') {
    & $compiler /nologo /target:exe /platform:x64 "/main:QuotaPulse.$test" "/out:$out\$test.exe" /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /reference:System.Windows.Forms.dll /reference:Accessibility.dll $sources
    if ($LASTEXITCODE) { throw "Compile failed: $test" }
    & "$out\$test.exe"
    if ($LASTEXITCODE) { throw "Checks failed: $test" }
}
