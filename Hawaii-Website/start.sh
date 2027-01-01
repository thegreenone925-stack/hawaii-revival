#!/bin/bash
set -e
export ASPNETCORE_URLS="http://0.0.0.0:${PORT:-10000}"
mkdir -p /app/uploads
cd /app/renderer
PORT=5098 node server.mjs > /tmp/renderer.log 2>&1 &
cd /app/bot
node index.js > /tmp/bot.log 2>&1 &
cd /app/api
exec dotnet Rbx.Api.dll
