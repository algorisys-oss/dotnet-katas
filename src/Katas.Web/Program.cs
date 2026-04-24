using Katas.Core.Abstractions;
using Katas.Core.Services;
using Katas.Runner;
using Katas.Web.Components;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var katasRoot = builder.Configuration["Katas:Root"];
if (string.IsNullOrWhiteSpace(katasRoot))
    katasRoot = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "..", "katas"));

builder.Services.AddSingleton<FrontmatterParser>();
builder.Services.AddSingleton<MarkdownRenderer>();
builder.Services.AddSingleton<IKataCatalog>(sp =>
    new KataCatalog(katasRoot, sp.GetRequiredService<FrontmatterParser>()));
builder.Services.AddSingleton<IKataRunner>(_ =>
    new DotnetTestRunner());

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error");
    app.UseHsts();
}

app.UseStaticFiles();
app.UseAntiforgery();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
