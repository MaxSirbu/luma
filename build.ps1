# Builds the portable release into dist/
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$version=([xml](Get-Content src/Luma.csproj)).Project.PropertyGroup.Version | Where-Object {$_} | Select-Object -First 1
$out="dist/$version/Luma"; $zip="dist/Luma-$version-win-x64.zip"
if(Test-Path $zip){throw "$zip already exists. Move it away or raise the version first."}
dotnet publish src/Luma.csproj -c Release --self-contained true -r win-x64 -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o $out
if($LASTEXITCODE -ne 0){throw 'Build failed'}
Copy-Item docs/Ghid.md,docs/NOTICE.txt,docs/Demo.cmd,docs/licenses/* $out
Copy-Item LICENSE "$out/LICENSE.txt"
Copy-Item src/Drive/README.md "$out/OneDrive.md"
Compress-Archive $out $zip
Get-FileHash "$out/Luma.exe",$zip | Format-List Path,Hash
