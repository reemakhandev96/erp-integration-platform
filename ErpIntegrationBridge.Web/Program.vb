Imports System
Imports System.Text.Json
Imports ErpIntegrationBridge.Web.Data
Imports ErpIntegrationBridge.Web.Services
Imports Microsoft.AspNetCore.Builder
Imports Microsoft.Extensions.DependencyInjection
Imports Microsoft.Extensions.Hosting

Module Program
    Sub Main(args As String())
        Dim builder = WebApplication.CreateBuilder(args)

        builder.Services.AddControllers().AddJsonOptions(Sub(opts)
                                                             opts.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase
                                                         End Sub)
        builder.Services.AddHttpClient()
        builder.Services.AddSingleton(Of BridgeSettingsService)()
        builder.Services.AddSingleton(Of BridgeRepository)()

        Dim app = builder.Build()

        app.UseDefaultFiles()
        app.UseStaticFiles()
        app.MapControllers()

        If Not app.Urls.IsReadOnly AndAlso app.Urls.Count = 0 AndAlso String.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")) Then
            Dim portEnv = Environment.GetEnvironmentVariable("PORT")
            If Not String.IsNullOrWhiteSpace(portEnv) Then
                app.Urls.Add($"http://0.0.0.0:{portEnv.Trim()}")
            Else
                app.Urls.Add("http://localhost:5055")
            End If
        End If

        app.Run()
    End Sub
End Module