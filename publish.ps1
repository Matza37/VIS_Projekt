$ErrorActionPreference = "Stop"
$out = Join-Path $PSScriptRoot "publish"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
dotnet publish src/Drevovyroba.Web -c Release -r win-x64 --self-contained true -o "$out/web"
dotnet publish src/Drevovyroba.Console -c Release -r win-x64 --self-contained true -o "$out/console"
Copy-Item appsettings.json $out
New-Item -ItemType File -Path "$out/drevovyroba.root" | Out-Null
New-Item -ItemType Directory -Path "$out/data/json" | Out-Null
Set-Content "$out/start-web.cmd" "@echo off`r`ncd /d %~dp0web`r`nDrevovyroba.Web.exe --urls http://localhost:5080 %*" -Encoding ascii
Set-Content "$out/start-konzole.cmd" "@echo off`r`nchcp 65001 >nul`r`ncd /d %~dp0`r`nconsole\Drevovyroba.Console.exe %*" -Encoding ascii
Write-Host "Hotovo: $out  (JSON režim: start-web.cmd --storage json, start-konzole.cmd --storage json)"
