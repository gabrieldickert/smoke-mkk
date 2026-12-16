FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY SmokeMkk.Cms.csproj .
RUN dotnet restore
COPY . .
# uSync/ is published by uSync's build targets (CopyToPublishDirectory=Always), so the doc types travel in the image.
RUN dotnet publish -c Release -o /out --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out .
# Umbraco writes logs, temp files, caches and media at runtime and creates Views/Partials, wwwroot/css and wwwroot/scripts
# at boot (crash loop if it may not); only these folders belong to the non-root user
# (compose mounts volumes on umbraco/Data and wwwroot/media, which inherit this ownership on first use).
RUN mkdir -p umbraco/Data umbraco/Logs wwwroot/media wwwroot/css wwwroot/scripts Views/Partials && chown -R $APP_UID umbraco wwwroot/media wwwroot/css wwwroot/scripts Views
# The image's built-in non-root user; the image listens on 8080 (ASPNETCORE_HTTP_PORTS), so no ASPNETCORE_URLS.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "SmokeMkk.Cms.dll"]
