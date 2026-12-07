# Build stage
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY ["ErpIntegrationBridge.Web/ErpIntegrationBridge.Web.vbproj", "ErpIntegrationBridge.Web/"]
RUN dotnet restore "ErpIntegrationBridge.Web/ErpIntegrationBridge.Web.vbproj"

COPY ["ErpIntegrationBridge.Web/", "ErpIntegrationBridge.Web/"]
RUN dotnet publish "ErpIntegrationBridge.Web/ErpIntegrationBridge.Web.vbproj" -c Release -o /app/publish /p:UseAppHost=false

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080

ENTRYPOINT ["dotnet", "ErpIntegrationBridge.Web.dll"]
