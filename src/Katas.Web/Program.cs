using Katas.Core.Abstractions;
using Katas.Core.Services;
using Katas.Runner;
using Katas.Web.Components;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var repoRoot = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", ".."));

var katasRoot = builder.Configuration["Katas:Root"];
if (string.IsNullOrWhiteSpace(katasRoot))
    katasRoot = Path.Combine(repoRoot, "katas");

var learnRoot = builder.Configuration["Katas:LearnRoot"];
if (string.IsNullOrWhiteSpace(learnRoot))
    learnRoot = Path.Combine(repoRoot, "learn");

builder.Services.AddSingleton<FrontmatterParser>();
builder.Services.AddSingleton<MarkdownRenderer>();
builder.Services.AddSingleton<IKataCatalog>(sp =>
    new KataCatalog(katasRoot, sp.GetRequiredService<FrontmatterParser>()));
builder.Services.AddSingleton<ILearnCatalog>(sp =>
    new LearnCatalog(learnRoot, sp.GetRequiredService<FrontmatterParser>()));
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
