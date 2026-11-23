# Builds HOI4_IC_Tracker.exe (needs the .NET 10 SDK) and puts it in the repo root.
#   pwsh tools\build_tracker.ps1
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$proj = Join-Path $root "collector\HOI4Tracker.csproj"
$out = Join-Path $root "collector\publish"
dotnet publish $proj -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:DebugType=none -o $out
if ($LASTEXITCODE -ne 0) { throw "build failed" }
Copy-Item (Join-Path $out "HOI4_IC_Tracker.exe") (Join-Path $root "HOI4_IC_Tracker.exe") -Force
$f = Get-Item (Join-Path $root "HOI4_IC_Tracker.exe")
"{0}  {1:N0} bytes  SHA256 {2}" -f $f.FullName, $f.Length, (Get-FileHash $f -Algorithm SHA256).Hash
