FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS base
USER $APP_UID
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY . .
# BdeDev.* restore from the GitHub Packages feed, which asks every caller for a token: it rides a BuildKit secret, never a layer.
#   docker build --secret id=github_token,env=GITHUB_TOKEN -f src/WebApiTemplate.Api/Dockerfile .
RUN --mount=type=secret,id=github_token \
    GITHUB_TOKEN="$(cat /run/secrets/github_token)" \
    dotnet restore "src/WebApiTemplate.Api/WebApiTemplate.Api.csproj"
WORKDIR "/src/src/WebApiTemplate.Api"

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./WebApiTemplate.Api.csproj" -c $BUILD_CONFIGURATION -o /app/publish --no-restore /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "WebApiTemplate.Api.dll"]
