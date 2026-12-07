using System.Windows.Forms;
using Microsoft.AspNetCore.Builder;
using RungVault.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Web.WebView2.WinForms;

namespace RungVault.Desktop;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Local host: listens on 127.0.0.1 only, ephemeral port.
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RungVault");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory, WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot") });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddRungVault(data, RungVault.Domain.Licensing.Editions.Local);
        var app = builder.Build();
        app.UseRungVault();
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
