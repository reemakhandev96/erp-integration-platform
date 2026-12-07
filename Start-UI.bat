@echo off
title ERP Integration Bridge - Web UI
cd /d "%~dp0"
echo Starting ERP Integration Bridge Web UI at http://localhost:5055 ...
start "" http://localhost:5055
dotnet run --project ErpIntegrationBridge.Web\ErpIntegrationBridge.Web.vbproj --urls http://localhost:5055
pause
