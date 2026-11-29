using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using VibeShelf.Api;
using VibeShelf.Core;
using VibeShelf.Core.Data;

var builder = WebApplication.CreateBuilder(args);

// A relative DataDirectory (App_Data in production) is relative to the app, not the IIS worker's cwd.
var configuredData = builder.Configuration["DataDirectory"];
var paths = DataPaths.Resolve(string.IsNullOrWhiteSpace(configuredData)
    ? null
    : Path.Combine(builder.Environment.ContentRootPath, configuredData));
builder.Services.AddSingleton(paths);
builder.Services.AddDbContext<VibeShelfDb>(o => o
    .UseSqlite($"Data Source={paths.Database}")
    .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);
builder.Services.AddProblemDetails();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<Thumbnails>();
builder.Services.AddHostedService<ThumbnailWarmer>();

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    // Creates the database on first start and applies new migrations after a deploy.
    await scope.ServiceProvider.GetRequiredService<VibeShelfDb>().Database.MigrateAsync();
}

app.UseExceptionHandler();

Directory.CreateDirectory(paths.Images);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(paths.Images),
    RequestPath = "/images",
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "public, max-age=604800, immutable",
});

Directory.CreateDirectory(paths.Covers);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(paths.Covers),
    RequestPath = "/covers",
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "public, max-age=2592000, immutable",
});

app.MapVibeShelfApi(paths);

// In production the SvelteKit build (adapter-static) is copied to wwwroot and served from here.
if (Directory.Exists(Path.Combine(app.Environment.ContentRootPath, "wwwroot")))
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
    app.MapFallback("/api/{**rest}", () => Results.NotFound());
    app.MapFallbackToFile("index.html");
}

app.Run();
