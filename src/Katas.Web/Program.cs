using System.Net;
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

// --- snippet execution ------------------------------------------------------
// The learn/ katas run arbitrary C# in a child process. That is fine on a
// developer's own machine and is remote code execution anywhere else, so it is
// off unless BOTH conditions hold: the environment is Development, and every
// configured URL is loopback. Setting Katas:AllowExecution=true overrides the
// loopback check (never set it on a shared host).
var executionOptions = new SnippetRunnerOptions();
var explicitlyAllowed = builder.Configuration.GetValue<bool?>("Katas:AllowExecution");

if (explicitlyAllowed == false)
{
    executionOptions.DisabledReason = "Execution is disabled by Katas:AllowExecution.";
}
else if (!builder.Environment.IsDevelopment() && explicitlyAllowed != true)
{
    executionOptions.DisabledReason =
        "Execution is only enabled in the Development environment.";
}
else if (!LoopbackOnly(builder.WebHost, builder.Configuration) && explicitlyAllowed != true)
{
    executionOptions.DisabledReason =
        "Execution is disabled because the server is not bound to loopback only.";
}
else
{
    executionOptions.Enabled = true;
}

builder.Services.AddSingleton<ISnippetRunner>(_ => new SnippetRunner(executionOptions));

var app = builder.Build();

if (executionOptions.Enabled)
{
    app.Logger.LogWarning(
        "Snippet execution is ENABLED. This compiles and runs arbitrary C# from the browser " +
        "in a child process. Only do this on a machine you control.");
}
else
{
    app.Logger.LogInformation("Snippet execution is disabled: {Reason}", executionOptions.DisabledReason);
}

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

static bool LoopbackOnly(IWebHostBuilder _, IConfiguration configuration)
{
    var urls = configuration["urls"] ?? configuration["ASPNETCORE_URLS"];
    if (string.IsNullOrWhiteSpace(urls)) return true;   // Kestrel's default is localhost

    foreach (var raw in urls.Split(';', StringSplitOptions.RemoveEmptyEntries))
    {
        if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri)) return false;
        var host = uri.Host;
        if (host is "localhost" or "127.0.0.1" or "[::1]" or "::1") continue;
        if (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip)) continue;
        return false;
    }
    return true;
}
