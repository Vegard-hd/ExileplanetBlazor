using ExileplanetBlazor.Components;
using Markdig;
using Ganss.Xss;
using MudBlazor.Services;
using ExileplanetBlazor;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.ResponseCompression;
using System.Security.Cryptography;

var builder = WebApplication.CreateBuilder(args);

// Configure Kestrel to listen on all interfaces
builder.WebHost.ConfigureKestrel(serverOptions =>
{
    serverOptions.ListenAnyIP(8080);
});

//Brotli compressions setup
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
});

builder.Services.Configure<BrotliCompressionProviderOptions>(options =>
{
    options.Level = System.IO.Compression.CompressionLevel.SmallestSize;
});


// Configure Sentry
builder.WebHost.UseSentry(options =>
{
    options.Dsn = builder.Configuration["Sentry:Dsn"];
    options.Environment = builder.Environment.EnvironmentName;
    options.TracesSampleRate = builder.Environment.IsProduction() ? 0.2 : 1.0;
    options.Debug = builder.Environment.IsDevelopment();
    options.SendDefaultPii = false; // Don't send personally identifiable information
    options.AttachStacktrace = true;
    options.MinimumBreadcrumbLevel = LogLevel.Information;
    options.MinimumEventLevel = LogLevel.Warning;
});





// Configure Data Protection for containerized environments
if (builder.Environment.IsProduction())
{
    var keysPath = "/app/keys";

    try
    {
        Directory.CreateDirectory(keysPath);

        // Test write permissions
        var testFile = Path.Combine(keysPath, ".test");
        File.WriteAllText(testFile, "test");
        File.Delete(testFile);

        builder.Services.AddDataProtection()
            .PersistKeysToFileSystem(new DirectoryInfo(keysPath))
            .SetApplicationName("ExilePlanet")
            .SetDefaultKeyLifetime(TimeSpan.FromDays(90));
    }
    catch (Exception ex)
    {
        Console.WriteLine($"WARNING: Could not configure Data Protection keys at {keysPath}: {ex.Message}");
        builder.Services.AddDataProtection()
            .SetApplicationName("ExilePlanet");
    }

    // Add security headers
    builder.Services.AddHsts(options =>
    {
        options.Preload = true;
        options.IncludeSubDomains = true;
        options.MaxAge = TimeSpan.FromDays(365);
    });

    // Configure forwarded headers for reverse proxy
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.KnownNetworks.Clear();
        options.KnownProxies.Clear();
    });

    // Disable HTTPS redirect - your reverse proxy handles it
    builder.Services.AddHttpsRedirection(options =>
    {
        options.HttpsPort = null; // Disable automatic HTTPS redirect
    });
}

builder.Services.AddMudServices();

builder.Services.Configure<DirectusOptions>(builder.Configuration.GetSection("Directus"));
builder.Services.AddMemoryCache();
builder.Services.AddHttpContextAccessor();


// Register the REST DirectusClient (uncommented)
builder.Services.AddHttpClient<IDirectusClient, DirectusClient>();



builder.Services.AddSingleton(sp =>
{
    var pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .Build();
    return pipeline;
});
builder.Services.AddSingleton<HtmlSanitizer>();  // for optional sanitization
builder.Services.AddSingleton<MarkdownService>();



// Add services to the container.
builder.Services.AddRazorComponents().AddInteractiveServerComponents();


var app = builder.Build();

// Configure forwarded headers FIRST (before other middleware)
app.UseForwardedHeaders();

// Normalize URL paths to lowercase to avoid duplicate URLs like /Articles vs /articles
// This issues a 301 redirect to the lowercase path, preserving the query string
// EXCLUDES static assets (_content, _framework, wwwroot files, etc.)
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value;

    // Skip redirect for static assets and Blazor framework files
    bool isStaticAsset = !string.IsNullOrEmpty(path) && (
        path.StartsWith("/_content/", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("/_framework/", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("/_blazor", StringComparison.OrdinalIgnoreCase) ||
        path.Contains('.') // Files with extensions (css, js, images, etc.)
    );

    if (!isStaticAsset && !string.IsNullOrEmpty(path) && path.Any(char.IsUpper))
    {
        var lowerPath = path.ToLowerInvariant();
        var qs = context.Request.QueryString.HasValue ? context.Request.QueryString.Value : string.Empty;

        // Use a relative redirect to avoid interfering with reverse proxy HTTPS handling
        context.Response.Redirect(lowerPath + qs, permanent: true);
        return;
    }

    await next();
});



// Configure the HTTP request pipeline.
if (app.Environment.IsProduction())
{
    // Add security headers middleware
    app.Use(async (context, next) =>
    {
        var cspNonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        context.Items["CspNonce"] = cspNonce;

        // Security headers
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
        context.Response.Headers["X-XSS-Protection"] = "1; mode=block";
        context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        context.Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";

        // Content Security Policy (adjust as needed for your external resources)
        context.Response.Headers["Content-Security-Policy"] = string.Join(" ",
           "default-src 'self';",
            "base-uri 'self';",
            "script-src 'nonce-" + cspNonce + "' 'strict-dynamic' https:;",  // Remove https://app.rybbit.io; 'strict-dynamic' allows nonce-based scripts
            "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com;",
            "img-src 'self' data: https://cms.exileplanet.com;",
            "font-src 'self' data: https://fonts.gstatic.com;",
            "connect-src 'self' https://cms.exileplanet.com https://app.rybbit.io wss: ws:;",
            "frame-ancestors 'self';",
            "object-src 'none';",
            "form-action 'self';",
            "upgrade-insecure-requests;");

        await next();
    });
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
    // Remove app.UseHttpsRedirection() - let reverse proxy handle it
    app.UseResponseCompression();
}
else
{
    app.UseDeveloperExceptionPage();
    app.UseHttpsRedirection();
}


app.UseAntiforgery();

app.MapGet("/sitemap.xml", async context =>
{
    var file = Path.Combine(app.Environment.WebRootPath, "sitemap.xml");
    if (!File.Exists(file))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
    context.Response.Headers.Expires = "0";
    context.Response.Headers["Last-Modified"] = File.GetLastWriteTimeUtc(file).ToString("R");

    await context.Response.SendFileAsync(file);
});

app.MapGet("/sitemap.xml.gz", async context =>
{
    var file = Path.Combine(app.Environment.WebRootPath, "sitemap.xml.gz");
    if (!File.Exists(file))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
    context.Response.Headers.Expires = "0";
    context.Response.Headers["Last-Modified"] = File.GetLastWriteTimeUtc(file).ToString("R");
    context.Response.Headers.ContentEncoding = "gzip";
    context.Response.ContentType = "application/xml";

    await context.Response.SendFileAsync(file);
});

// TEST ENDPOINT - Remove after verifying Sentry works
app.MapGet("/sentry-test", () =>
{
    throw new Exception("This is a test error for Sentry!");
});

app.MapGet("/health", () => "ok");


app.MapStaticAssets();

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();
