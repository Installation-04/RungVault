using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace RungVault.Tests;

public sealed class ApiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rv-api-" + Guid.NewGuid().ToString("N"));
    private readonly WebApplicationFactory<Program> _f;

    public ApiTests()
    {
        Directory.CreateDirectory(_dir);
        _f = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) =>
            c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RungVault:ConnectionString"] = $"Data Source={Path.Combine(_dir, "t.db")}",
                ["RungVault:BlobRoot"] = Path.Combine(_dir, "blobs"),
            })));
    }

    public void Dispose()
    {
        _f.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private record Created(Guid Id);

    [Fact]
    public async Task Upload_then_download_restores_original_name_and_bytes()
    {
        var http = _f.CreateClient();
        var client = await (await http.PostAsJsonAsync("/api/clients", new { name = "Customer A" })).Content.ReadFromJsonAsync<Created>();
        var site = await (await http.PostAsJsonAsync($"/api/clients/{client!.Id}/sites", new { name = "Plant 1" })).Content.ReadFromJsonAsync<Created>();
        var panel = await (await http.PostAsJsonAsync($"/api/sites/{site!.Id}/panels", new { name = "P1" })).Content.ReadFromJsonAsync<Created>();
        var eq = await (await http.PostAsJsonAsync($"/api/panels/{panel!.Id}/equipment", new { name = "PLC-01", type = "plc" })).Content.ReadFromJsonAsync<Created>();
        var item = await (await http.PostAsJsonAsync($"/api/equipment/{eq!.Id}/items", new { name = "Line1.ACD" })).Content.ReadFromJsonAsync<Created>();

        var noComment = new HttpRequestMessage(HttpMethod.Post, $"/api/items/{item!.Id}/versions") { Content = new StringContent("data") };
        noComment.Headers.Add("X-File-Name", "Line1.ACD");
        Assert.Equal(HttpStatusCode.BadRequest, (await http.SendAsync(noComment)).StatusCode);

        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/items/{item.Id}/versions") { Content = new ByteArrayContent(Encoding.UTF8.GetBytes("binary-ish")) };
        req.Headers.Add("X-File-Name", "Line1.ACD");
        req.Headers.Add("X-Comment", "Initial%20backup");
        var res = await http.SendAsync(req);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var v = await res.Content.ReadFromJsonAsync<Created>();

        var dl = await http.GetAsync($"/api/versions/{v!.Id}/download");
        Assert.Equal("Line1.ACD", dl.Content.Headers.ContentDisposition!.FileNameStar ?? dl.Content.Headers.ContentDisposition.FileName);
        Assert.Equal("binary-ish", await dl.Content.ReadAsStringAsync());
    }
}
