FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props Platform.sln ./
COPY src/ src/
COPY tests/ tests/
RUN dotnet restore src/Platform.Api/Platform.Api.csproj
RUN dotnet publish src/Platform.Api/Platform.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
RUN mkdir -p /data/files && chown app /data/files
USER app
ENTRYPOINT ["dotnet", "Platform.Api.dll"]
