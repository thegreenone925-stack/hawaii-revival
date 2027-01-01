$ErrorActionPreference='Stop'
$env:ASPNETCORE_ENVIRONMENT='Production'
$env:DOTNET_ENVIRONMENT='Production'
$env:Cookies__Secure='false'
$env:Games__PlayEnabled='true'
$env:Database__MigrateOnStartup='false'
$env:ASPNETCORE_URLS='http://127.0.0.1:5288'
$env:Render__Url='http://127.0.0.1:5098'
$env:Render__LocalFallback='false'
$env:Pages__Root="$PSScriptRoot\pages"
$env:Captures2026__Root="$PSScriptRoot\captures"
$env:Uploads__Dir='C:\uploads'
$env:ConnectionStrings__Default='Host=127.0.0.1;Port=5432;Database=hawaii;Username=postgres;Password=postgres'
# Discord: replace these placeholders with your Discord application credentials.
$env:Discord__BotApiSecret='an6OSobZJQx6PiFLUNA3MqTO5VBkL_KzkQff44wjT4o'
$env:Discord__ClientId='1588328279927034008'
$env:Discord__ClientSecret='comC_B7hvYTqKyRMPqFITw5Kf0C5NTK8'
$env:Discord__InviteUrl='https://discord.gg/YFBkMDbUMq'
$env:Discord__RequireGuild='false'
$env:Drops__BotSecret='dropbot_secret_change_me_2026'
# $env:Discord__BotToken='YOUR_BOT_TOKEN (optional, enables auto-join)'
# $env:Discord__GuildId='1363553262682378422'
# $env:Discord__TesterRoleId='YOUR_TESTER_ROLE_ID'
# Start the avatar renderer on port 5098 when it is not running.
$renderUrl='http://127.0.0.1:5098'
$rendererReady=$false
try {
  $resp=Invoke-WebRequest -Uri "$renderUrl/health" -UseBasicParsing -TimeoutSec 3 -ErrorAction Stop
  if ($resp.StatusCode -eq 200) { $rendererReady=$true }
} catch { $rendererReady=$false }
if (-not $rendererReady) {
  $listening=$false
  try {
    $client=New-Object System.Net.Sockets.TcpClient
    $task=$client.ConnectAsync('127.0.0.1',5098)
    if ($task.Wait(500) -and $client.Connected) { $listening=$true }
    $client.Close()
  } catch {}
  if ($listening) {
    Write-Host 'Avatar renderer port 5098 is busy but /health does not answer. Restart the renderer if avatars fail.'
  } else {
    $node=$null
    $cmd=Get-Command node.exe -ErrorAction SilentlyContinue
    if ($cmd) { $node=$cmd.Source }
    if (-not $node) {
      foreach ($candidate in @(
        $env:NODE_EXE,
        (Join-Path $PSScriptRoot '..\.dev-runtime\node\node.exe'),
        (Join-Path $PSScriptRoot '..\..\.dev-runtime\node\node.exe'),
        (Join-Path $PSScriptRoot '..\..\..\Rikorl-Website-20261228\.dev-runtime\node\node.exe'),
        (Join-Path $env:LOCALAPPDATA 'Programs\nodejs\node.exe'),
        'C:\Program Files\nodejs\node.exe',
        'C:\Program Files (x86)\nodejs\node.exe'
      )) {
        if ($candidate -and (Test-Path $candidate)) { $node=(Resolve-Path $candidate).Path; break }
      }
    }
    $renderDir=Join-Path $PSScriptRoot '..\render\node'
    if (-not (Test-Path (Join-Path $renderDir 'server.mjs'))) { $renderDir=Join-Path $PSScriptRoot 'renderer' }
    if (-not $node) {
      Write-Host 'Avatar renderer not started: Node.js was not found. Set NODE_EXE to node.exe.'
    } elseif (-not (Test-Path (Join-Path $renderDir 'server.mjs'))) {
      Write-Host "Avatar renderer not started: server.mjs not found in $renderDir"
    } else {
      $renderDir=(Resolve-Path $renderDir).Path
      $renderLog=Join-Path $env:TEMP 'revival-renderer.log'
      $renderErr=Join-Path $env:TEMP 'revival-renderer.err.log'
      $oldPort=$env:PORT
      $env:PORT='5098'
      Start-Process -FilePath $node -ArgumentList 'server.mjs' -WorkingDirectory $renderDir -WindowStyle Hidden -RedirectStandardOutput $renderLog -RedirectStandardError $renderErr | Out-Null
      if ($null -eq $oldPort) { Remove-Item Env:PORT -ErrorAction SilentlyContinue } else { $env:PORT=$oldPort }
      for ($i=0; $i -lt 30; $i++) {
        Start-Sleep -Milliseconds 500
        try {
          $resp=Invoke-WebRequest -Uri "$renderUrl/health" -UseBasicParsing -TimeoutSec 2 -ErrorAction Stop
          if ($resp.StatusCode -eq 200) { $rendererReady=$true; break }
        } catch {}
      }
      if ($rendererReady) { Write-Host 'Avatar renderer started on port 5098.' }
      else { Write-Host "Avatar renderer did not answer on port 5098. See $renderErr" }
    }
  }
}

Set-Location "$PSScriptRoot\api"
$dotnet='C:\Users\Soares Campanha\AppData\Local\Temp\opencode\dotnet8\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet='dotnet' }
& $dotnet ./Rbx.Api.dll