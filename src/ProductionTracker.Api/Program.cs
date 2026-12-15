using Microsoft.EntityFrameworkCore;
using ProductionTracker.Infrastructure;
using ProductionTracker.Api;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("Bağlantı dizesi bulunamadı.");

builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connectionString));

var app = builder.Build();
await AdminSeeder.SeedAsync(app.Services, app.Configuration);

app.MapGet("/health", async (AppDbContext db) =>
    await db.Database.CanConnectAsync() ? Results.Ok("Healthy") : Results.StatusCode(503));

app.Run();