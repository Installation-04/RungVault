using RungVault.Api;

var builder = WebApplication.CreateBuilder(args);
builder.AddRungVault();
var app = builder.Build();
app.UseRungVault();
app.Run();

public partial class Program;
