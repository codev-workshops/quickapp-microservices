using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Order.API;
using Order.Infrastructure.Data;
using Shared.Contracts.DTOs;
using Shared.Infrastructure.Middleware;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers()
    .AddJsonOptions(options => OrderServiceJsonOptions.Configure(options.JsonSerializerOptions))
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var errors = context.ModelState
                .Where(kvp => kvp.Value?.Errors.Count > 0)
                .ToDictionary(
                    kvp => kvp.Key,
                    kvp => kvp.Value!.Errors
                        .Select(e => string.IsNullOrWhiteSpace(e.ErrorMessage) ? "Invalid value." : e.ErrorMessage)
                        .ToArray());

            var payload = new ApiErrorResponse(
                Code: "VALIDATION_ERROR",
                Message: "One or more validation errors occurred.",
                StatusCode: StatusCodes.Status400BadRequest,
                Errors: errors,
                TraceId: context.HttpContext.TraceIdentifier);

            return new BadRequestObjectResult(payload);
        };
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHealthChecks();

builder.Services.AddDbContext<OrderDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();

app.Use(async (context, next) =>
{
    await next();
    var correlationId = context.Request.Headers["X-Correlation-ID"].ToString();
    var logger = context.RequestServices.GetRequiredService<ILogger<Program>>();
    logger.LogInformation(
        "[OrderServiceAccess] {Method} {Path} -> {StatusCode} CorrelationId={CorrelationId}",
        context.Request.Method,
        context.Request.Path,
        context.Response.StatusCode,
        correlationId);
});

if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Test"))
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapControllers();
app.MapHealthChecks("/healthz");

// Ensure schema is created on startup (with retry for container startup ordering)
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<OrderDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

    for (var attempt = 1; attempt <= 10; attempt++)
    {
        try
        {
            await db.Database.EnsureCreatedAsync();
            break;
        }
        catch (Exception ex) when (attempt < 10)
        {
            logger.LogWarning(ex, "OrderDbContext EnsureCreated attempt {Attempt} failed; retrying...", attempt);
            await Task.Delay(TimeSpan.FromSeconds(1));
        }
    }
}

app.Run();

public partial class Program { }
