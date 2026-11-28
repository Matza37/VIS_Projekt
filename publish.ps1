# Sestaví samostatnou (self-contained) verzi pro Windows – na cílovém PC nemusí být .NET.
# Použití (PowerShell v kořeni repozitáře):  .\publish.ps1
# Výsledek: složka publish\ (spuštění: publish\start-web.cmd a publish\start-konzole.cmd)
$ErrorActionPreference = "Stop"
$out = Join-Path $PSScriptRoot "publish"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
dotnet publish src/Drevovyroba.Web -c Release -r win-x64 --self-contained true -o "$out/web"
dotnet publish src/Drevovyroba.Console -c Release -r win-x64 --self-contained true -o "$out/console"
Copy-Item appsettings.json $out
New-Item -ItemType File -Path "$out/drevovyroba.root" | Out-Null      # značka kořene: web i konzole sdílí data\json a logs
New-Item -ItemType Directory -Path "$out/data/json" | Out-Null
Set-Content "$out/start-web.cmd" "@echo off`r`ncd /d %~dp0web`r`nDrevovyroba.Web.exe --urls http://localhost:5080 %*" -Encoding ascii
Set-Content "$out/start-konzole.cmd" "@echo off`r`nchcp 65001 >nul`r`ncd /d %~dp0`r`nconsole\Drevovyroba.Console.exe %*" -Encoding ascii
Write-Host "Hotovo: $out  (JSON režim: start-web.cmd --storage json, start-konzole.cmd --storage json)"
