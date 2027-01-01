FROM mcr.microsoft.com/dotnet/aspnet:8.0

RUN apt-get update \
 && apt-get install -y --no-install-recommends nodejs npm chromium ca-certificates \
 && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY Hawaii-Website/release /app
COPY Hawaii-Website/start.sh /app/start.sh
COPY Hawaii-Bot /app/bot

ENV ASPNETCORE_ENVIRONMENT=Production
ENV DOTNET_ENVIRONMENT=Production
ENV Cookies__Secure=true
ENV Games__PlayEnabled=true
ENV Database__MigrateOnStartup=true
ENV Pages__Root=/app/pages
ENV Captures2026__Root=/app/captures
ENV Uploads__Dir=/app/uploads
ENV Render__Url=http://127.0.0.1:5098
ENV RENDER_BROWSER=/usr/bin/chromium
ENV LIBGL_ALWAYS_SOFTWARE=1
ENV PORT=10000

RUN mkdir -p /app/uploads \
 && cd /app/renderer && npm install --omit=dev --legacy-peer-deps \
 && cd /app/bot && npm install --omit=dev --legacy-peer-deps

COPY Hawaii-Website/start.sh /app/start.sh
RUN chmod +x /app/start.sh

EXPOSE 10000
CMD ["/app/start.sh"]
