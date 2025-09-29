using ExileplanetBlazor.Components;
using Markdig;
using Ganss.Xss;
using MudBlazor.Services;
using ExileplanetBlazor;
using GraphQL.Client.Http;
using GraphQL.Client.Serializer.Newtonsoft;
using System.Text.Json;
using GraphQL;
using GraphQL.Client.Abstractions;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddMudServices();

builder.Services.Configure<DirectusOptions>(builder.Configuration.GetSection("Directus"));
builder.Services.AddMemoryCache();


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

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();


app.UseAntiforgery();

// app.MapGet("/sitemap.xml", async context =>
// {
//     var file = Path.Combine(app.Environment.WebRootPath, "sitemap.xml");
//     await context.Response.SendFileAsync(file);
// });

app.MapStaticAssets();

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();
