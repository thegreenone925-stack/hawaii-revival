Rikorl local release candidate
==============================

Tested on Windows with .NET 8 ASP.NET Core Runtime and a fresh PostgreSQL database.
The release includes the API, page resources and optional local Node renderer.
It does not contain the local database, login credentials, uploaded items, or the game engine.
Play stays disabled.

Run Start-Release.ps1 in PowerShell 7 with these environment variables set
- ConnectionStrings__Default for a dedicated PostgreSQL database
- Uploads__Dir for persistent storage outside this package
- Database__MigrateOnStartup=true for first startup on that empty database
- ASPNETCORE_URLS defaults to http://127.0.0.1:5288 behind an HTTPS reverse proxy
- Render__Url defaults to http://127.0.0.1:5098

Use an HTTPS proxy for browser sign-in. Secure cookies are enabled.
The renderer needs Node, playwright-core from package.json and a Chromium browser.
From renderer install the dependency and run node server.mjs, with RENDER_BROWSER set to the browser executable.
Keep its port private. The bundled public/app.js already includes the avatar fixes.

No changes have been made to Render, GitHub or DNS. The existing Play-Rikorl services use a different application and database schema. Do not point the release at the live database. Test a separate staging service first. A Linux host needs a compatible Linux SkiaSharp native library and Chromium environment. User migration and public cutover are separate work.
