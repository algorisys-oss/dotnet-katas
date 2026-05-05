using Solution;

var builder = WebApplication.CreateBuilder(args);
AppConfig.Configure(builder.Services);

var app = builder.Build();
AppConfig.MapEndpoints(app);

app.Run();

// Make Program public so tests can reference it as the WebApplicationFactory's entry point.
public partial class Program;
