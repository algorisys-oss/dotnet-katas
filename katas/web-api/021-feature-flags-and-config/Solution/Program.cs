using Microsoft.FeatureManagement;
using Solution;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddFeatureManagement();
builder.Services.AddSingleton<IPaymentMode, RealPaymentMode>();

var app = builder.Build();

// Endpoint that branches on a feature flag.
app.MapGet("/checkout/{amount:decimal}", async (decimal amount, IFeatureManager features, IPaymentMode mode) =>
{
    if (await features.IsEnabledAsync(FeatureFlags.NewCheckout))
        return Results.Ok(new { flow = "new", message = mode.Charge(amount) });

    return Results.Ok(new { flow = "old", message = mode.Charge(amount) });
});

// Read structured config — typed via IOptions<T>.
app.MapGet("/config", (IConfiguration config) =>
{
    var section = config.GetSection("Pricing");
    return Results.Ok(new
    {
        currency = section["Currency"] ?? "INR",
        minOrder = section.GetValue<decimal>("MinOrder", 100m)
    });
});

app.Run();

public partial class Program;
