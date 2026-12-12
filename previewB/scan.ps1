$ErrorActionPreference='Stop'
$src=Join-Path $PSScriptRoot 'bin/Release/net8.0-windows'
$dest=Join-Path $PSScriptRoot 'bin/layout/1350_FisherB/plugin'
New-Item -ItemType Directory -Force $dest | Out-Null
foreach($file in 'VPet.Plugin.Fisher.dll','Microsoft.Web.WebView2.Wpf.dll','Microsoft.Web.WebView2.Core.dll','runtimes/win-x64/native/WebView2Loader.dll'){
 $target=Join-Path $dest $file
 New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
 Copy-Item -LiteralPath (Join-Path $src $file) -Destination $target -Force
}
Copy-Item -LiteralPath (Join-Path $src 'Web') -Destination $dest -Recurse -Force
dotnet run --project "$PSScriptRoot/../verification/Scan.csproj" --no-restore -- (Split-Path $dest)
exit $LASTEXITCODE

