$ErrorActionPreference='Stop'
if (!$env:ConnectionStrings__Default) { throw 'Supply ConnectionStrings__Default for a dedicated Rikorl PostgreSQL database.' }
if (!$env:Uploads__Dir) { throw 'Set Uploads__Dir to a persistent storage location outside the release.' }
$env:ASPNETCORE_ENVIRONMENT='Production'
$env:DOTNET_ENVIRONMENT='Production'
$env:Cookies__Secure='true'
$env:Games__PlayEnabled='false'
$env:Admin__AllowAnyHost=if ($env:AllowedHosts -eq 'rikorl.com;localhost;127.0.0.1') {'true'} else {'false'}
$env:Pages__Root=Join-Path $PSScriptRoot 'pages'
$env:Captures2026__Root=Join-Path $PSScriptRoot 'captures'
if (!$env:ASPNETCORE_URLS) { $env:ASPNETCORE_URLS='http://127.0.0.1:5288' }
if (!$env:Render__Url) { $env:Render__Url='http://127.0.0.1:5098' }
Set-Location "$PSScriptRoot/api"
& dotnet ./Rbx.Api.dll
exit $LASTEXITCODE
