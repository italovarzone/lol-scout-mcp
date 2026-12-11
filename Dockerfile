# Build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1
COPY ["src/LolScout.MCP/LolScout.MCP.csproj", "src/LolScout.MCP/"]
RUN dotnet restore "src/LolScout.MCP/LolScout.MCP.csproj"
COPY src/ src/
RUN dotnet publish "src/LolScout.MCP/LolScout.MCP.csproj" -c Release -o /app/publish /p:UseAppHost=false

# Runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /app/publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "LolScout.MCP.dll"]
