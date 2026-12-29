using FluentValidation;
using AcmeHR.Api.Common;
using AcmeHR.Api.HealthChecks;
using AcmeHR.Api.Hubs;
using AcmeHR.Application.Auth;
using AcmeHR.Application.Workflows;
using AcmeHR.Infrastructure;
using AcmeHR.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Serilog;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Single-stage Serilog configuration (no pre-Build bootstrap logger): a bootstrap
// ReloadableLogger conflicts with WebApplicationFactory, which invokes this entry point
// twice (once to discover the host, once for real) — the second call fails with
// "The logger is already frozen." against a bootstrap logger.
builder.Host.UseSerilog((context, services, configuration) => configuration
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
    .MinimumLevel.Override("Microsoft.EntityFrameworkCore", Serilog.Events.LogEventLevel.Warning)
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext());

// Add services to the container.
builder.Services.AddControllers(options => options.Filters.Add<ValidationFilter>())
    .ConfigureApiBehaviorOptions(options => options.InvalidModelStateResponseFactory = UnreadableRequest.ToResponse)
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new UtcDateTimeConverter()));
builder.Services.AddValidatorsFromAssemblyContaining<RegisterRequest>();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddSignalR();

// Registered here rather than in AddInfrastructure() because it depends on WorkflowHub, which
// lives in this project - Infrastructure can't reference it without an inverted dependency.
builder.Services.AddScoped<IWorkflowRunNotifier, WorkflowRunNotifier>();

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy => policy
        .WithOrigins(allowedOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials());
});

// Behind nginx or the load balancer of a hosting company, every request seems to come from there. They pass on who
// it's really from, and whether that was over HTTPS. This is only believed if it comes from inside a private
// network, because anyone else could claim whatever they like.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = null; // There can be more than one of them in a row.
    foreach (var privateNetwork in new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "fc00::/7" })
    {
        options.KnownNetworks.Add(Microsoft.AspNetCore.HttpOverrides.IPNetwork.Parse(privateNetwork));
    }
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // A whole site often shares one address, and signs in at the start of a shift, so this can't be very low.
    // Guessing the password of one account is stopped sooner than this, by its lockout.
    options.AddPolicy("auth", httpContext => LimitPerMinute(httpContext, 60));
    // This one sends emails.
    options.AddPolicy("forgot-password", httpContext => LimitPerMinute(httpContext, 10));

    // Per address, so that one caller who reaches the limit doesn't lock everyone else out.
    static RateLimitPartition<string> LimitPerMinute(HttpContext httpContext, int requests) =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions { PermitLimit = requests, Window = TimeSpan.FromMinutes(1) });
});

builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database");

// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// Configure the HTTP request pipeline.
app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseSerilogRequestLogging();

app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    context.Response.Headers["Permissions-Policy"] = "geolocation=(), microphone=(), camera=()";
    await next();
});

// Skipped only for the "Testing" environment (WebApplicationFactory integration tests), which
// swaps in an EF InMemory provider that doesn't support relational migrations. Runs in both
// Development and Production so a deployed instance gets its schema and bootstrap HR/Executive
// accounts without a separate manual migration step.
if (!app.Environment.IsEnvironment("Testing"))
{
    using var scope = app.Services.CreateScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    await dbContext.Database.MigrateAsync();
    await DatabaseSeeder.SeedAsync(scope.ServiceProvider);
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseCors("Frontend");

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.MapHub<BoardHub>("/hubs/board").RequireCors("Frontend");
app.MapHub<WorkflowHub>("/hubs/workflow").RequireCors("Frontend");

app.MapHealthChecks("/healthz", new HealthCheckOptions
{
    ResponseWriter = async (context, report) =>
    {
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new
        {
            status = report.Status.ToString(),
            checks = report.Entries.Select(entry => new { name = entry.Key, status = entry.Value.Status.ToString() }),
        });
    },
});

if (app.Environment.IsEnvironment("Testing"))
{
    // Lets integration tests prove the global exception handler suppresses stack traces;
    // unreachable outside the "Testing" environment used by AcmeHR.Api.Tests.
    app.MapGet("/__test/throw", () =>
    {
        throw new InvalidOperationException("Deliberate test exception.");
#pragma warning disable CS0162 // Unreachable code — needed so the lambda has an inferable Ok() return type.
        return Results.Ok();
#pragma warning restore CS0162
    });
}

app.Run();

// Exposes the top-level-statements entry point so WebApplicationFactory<Program> can host it in tests.
public partial class Program;
