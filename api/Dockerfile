FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props Platform.sln ./
COPY src/ src/
COPY tests/ tests/
RUN dotnet restore src/Platform.Api/Platform.Api.csproj
RUN dotnet publish src/Platform.Api/Platform.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
# curl for the container health check (GET /health/ready).
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
RUN mkdir -p /data/files && chown app /data/files
USER app
HEALTHCHECK --interval=30s --timeout=15s --start-period=300s --retries=3 CMD curl -fsS http://localhost:8080/health/ready > /dev/null || exit 1
ENTRYPOINT ["dotnet", "Platform.Api.dll"]
