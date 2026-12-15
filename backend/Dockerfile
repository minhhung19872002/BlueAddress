# BlueAddress API (.NET 10). Build context: backend/
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
WORKDIR /src
COPY src/BlueAddress.Domain/BlueAddress.Domain.csproj src/BlueAddress.Domain/
COPY src/BlueAddress.Application/BlueAddress.Application.csproj src/BlueAddress.Application/
COPY src/BlueAddress.Infrastructure/BlueAddress.Infrastructure.csproj src/BlueAddress.Infrastructure/
COPY src/BlueAddress.Api/BlueAddress.Api.csproj src/BlueAddress.Api/
RUN dotnet restore src/BlueAddress.Api/BlueAddress.Api.csproj
COPY src/ src/
ARG VERSION=1.0.0
RUN dotnet publish src/BlueAddress.Api/BlueAddress.Api.csproj -c Release -o /app --no-restore /p:Version=${VERSION} /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble
# postgresql-client-16: pg_dump / pg_restore for §17.5 backups (must match the PostGIS 16 server); curl: healthcheck.
RUN apt-get update \
 && apt-get install -y --no-install-recommends postgresql-client-16 curl ca-certificates tzdata \
 && rm -rf /var/lib/apt/lists/* \
 && mkdir -p /backups && chown $APP_UID /backups
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=0 \
    TZ=Asia/Ho_Chi_Minh \
    Backup__Dir=/backups
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=60s --retries=3 CMD curl -fsS http://localhost:8080/health || exit 1
ENTRYPOINT ["dotnet", "BlueAddress.Api.dll"]
