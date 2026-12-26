param([string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$project = $PSScriptRoot
$output = if ($OutputDirectory) { $OutputDirectory } else { Join-Path $project 'bin' }
New-Item -ItemType Directory -Path $output -Force | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources = @(Get-ChildItem -LiteralPath (Join-Path $project 'src') -Filter '*.cs' | ForEach-Object FullName)
& $compiler /nologo /target:winexe /platform:x64 /optimize+ "/out:$output\QuotaPulse.exe" /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll /reference:Accessibility.dll $sources
if ($LASTEXITCODE -ne 0) { throw 'QuotaPulse build failed.' }
Write-Output (Join-Path $output 'QuotaPulse.exe')
