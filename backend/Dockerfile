# Backend .NET (XVI-E). Contexto: raíz del repositorio. Las migraciones viajan en la imagen y se aplican al arrancar.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY backend/Directory.Build.props backend/Directory.Packages.props backend/
COPY backend/src backend/src
RUN dotnet publish backend/src/HomeEnergy.Api/HomeEnergy.Api.csproj -c Release -o /app --no-self-contained

FROM mcr.microsoft.com/dotnet/aspnet:10.0
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
COPY database/migrations /app/database/migrations
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080 \
    Database__MigrationsPath=/app/database/migrations \
    Mail__MailboxPath=/var/lib/home-energy/mailbox
RUN mkdir -p /var/lib/home-energy/mailbox && chown -R app:app /var/lib/home-energy
USER app
EXPOSE 8080
HEALTHCHECK --interval=10s --timeout=5s --start-period=60s --retries=6 \
  CMD curl -fsS http://127.0.0.1:8080/api/v1/health || exit 1
ENTRYPOINT ["dotnet", "HomeEnergy.Api.dll"]
