# Builds everything into dist\KHML Animation Viewer and zips it.
# Needs the Rust (MSVC) toolchain and the .NET 10 SDK.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

function Invoke-Checked { & $args[0] $args[1..($args.Length - 1)]; if ($LASTEXITCODE) { throw "$($args[0]) failed" } }

Invoke-Checked cargo test --release --quiet --manifest-path app\Cargo.toml
Invoke-Checked cargo build --release --quiet --manifest-path app\Cargo.toml
Invoke-Checked dotnet publish extractor -c Release -o extractor\bin\publish -v quiet -nologo

$version = (Select-String -Path app\Cargo.toml -Pattern '^version = "(.+)"').Matches[0].Groups[1].Value
$out = 'dist\KHML Animation Viewer'
if (Test-Path dist) { Remove-Item dist -Recurse -Force }
New-Item -ItemType Directory $out | Out-Null
Copy-Item app\target\release\khml_viewer.exe "$out\KHML Animation Viewer.exe"
Copy-Item extractor\bin\publish\khml-extract.exe, README.md, THIRD-PARTY.md $out
Compress-Archive $out "dist\KHML-Animation-Viewer-v$version-win64.zip"
Get-ChildItem dist -Recurse -File | Select-Object Length, FullName | Format-Table -AutoSize
