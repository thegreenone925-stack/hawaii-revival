Rikorl.com website snapshot
28 December 2026

website/build-server-src/Rbx.Api contains the active .NET 8 source. The other trees in website include older source, frontend files and tests.
release/api contains the deployed assembly and Site assets. Use release/pages and release/captures with that build. The pages/cache directory contains frontend resources.
render/node is the active Node renderer. Run npm install there to restore its dependencies. See package.json and server.mjs for runtime settings.
schema.sql contains PostgreSQL schema only. Use a new staging database for testing. Supply your own ConnectionStrings__Default, Uploads__Dir and Render__Url before using release/Start-Release.ps1 with an HTTPS proxy. The original release README predates production.
This is a private source and deployment archive. Keep it private. It excludes live database rows, uploads, connector credentials, protected secrets, logs, generated renderer caches and dependency folders. It is not a live data backup.
