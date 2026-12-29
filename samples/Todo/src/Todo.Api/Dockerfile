FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS base
USER $APP_UID
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /repository/samples/Todo
COPY --from=repository BdeDevVersion.props /repository/
COPY --from=repository artifacts/*.nupkg artifacts/version.props /repository/artifacts/
COPY . .
RUN dotnet restore "src/Todo.Api/Todo.Api.csproj"
WORKDIR "/repository/samples/Todo/src/Todo.Api"

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./Todo.Api.csproj" -c $BUILD_CONFIGURATION -o /app/publish --no-restore /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Todo.Api.dll"]
