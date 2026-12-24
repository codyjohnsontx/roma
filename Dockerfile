# The sync server. Build it from the repository root: docker build -t roma-server .
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /source
COPY . .
RUN dotnet publish src/Roma.Server/Roma.Server.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .
# The base image's user without root rights. The app files belong to root, so the server cannot change them.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Roma.Server.dll"]
