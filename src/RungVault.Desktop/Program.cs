using System.Windows.Forms;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Web.WebView2.WinForms;

namespace RungVault.Desktop;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Hôte local : écoute 127.0.0.1 seulement, port éphémère.
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        app.MapGet("/api/health", () => new { status = "ok" });
        app.Start();
        var url = app.Urls.First();

        ApplicationConfiguration.Initialize();
        var web = new WebView2 { Dock = DockStyle.Fill };
        var form = new Form { Text = "RungVault", Width = 1280, Height = 800 };
        form.Controls.Add(web);
        form.Load += async (_, _) =>
        {
            await web.EnsureCoreWebView2Async();
            web.Source = new Uri(url);
        };
        System.Windows.Forms.Application.Run(form);
        app.StopAsync().GetAwaiter().GetResult();
    }
}
