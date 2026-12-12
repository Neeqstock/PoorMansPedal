using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using PoorMansPedal.Host;

namespace PoorMansPedal.Daemon;

internal sealed class WebDashboard : IAsyncDisposable
{
    private readonly WebApplication _app;

    private WebDashboard(WebApplication app) => _app = app;

    public static async Task<WebDashboard> StartAsync(int port, SurfaceControls controls, string accessCode)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            Args = [],
            ApplicationName = typeof(WebDashboard).Assembly.FullName,
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 16 * 1024);
        WebApplication app = builder.Build();

        app.Use(async (context, next) =>
        {
            var host = context.Request.Host;
            if (host.Port != port || (host.Host != "127.0.0.1" && host.Host != "localhost"))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data:; frame-ancestors 'none'; base-uri 'none'";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers.CacheControl = "no-store";
            await next();
        });

        app.MapGet("/", () => Asset("index.html", "text/html; charset=utf-8"));
        app.MapGet("/app.js", () => Asset("app.js", "text/javascript; charset=utf-8"));
        app.MapGet("/style.css", () => Asset("style.css", "text/css; charset=utf-8"));
        app.MapGet("/pico.min.css", () => Asset("pico.min.css", "text/css; charset=utf-8"));
        app.MapGet("/pico-license", () => Asset("PICO-LICENSE.md", "text/plain; charset=utf-8"));
        app.MapGet("/caveat.ttf", () => Asset("caveat.ttf", "font/ttf"));
        app.MapGet("/caveat-license", () => Asset("CAVEAT-LICENSE.txt", "text/plain; charset=utf-8"));
        app.MapGet("/wood-light.svg", () => Asset("wood-light.svg", "image/svg+xml"));
        app.MapGet("/api/state", (HttpContext context) =>
        {
            string origin = context.Request.Headers.Origin.ToString();
            string fetchSite = context.Request.Headers["Sec-Fetch-Site"].ToString();
            if ((origin.Length > 0 && origin != $"http://{context.Request.Host}") ||
                (fetchSite.Length > 0 && fetchSite is not ("same-origin" or "none")))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            return Results.Json(controls.State(accessCode));
        });
        app.MapPost("/api/controls", async (HttpContext context) =>
        {
            string expectedOrigin = $"http://{context.Request.Host}";
            if (!string.Equals(context.Request.Headers.Origin.ToString(), expectedOrigin, StringComparison.Ordinal) ||
                !context.Request.HasJsonContentType())
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            ControlsUpdate? request;
            try
            {
                request = await context.Request.ReadFromJsonAsync<ControlsUpdate>();
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { error = "Invalid JSON." });
            }

            try
            {
                string? error = await controls.UpdateAsync(request);
                return error is null ? Results.Json(controls.State(accessCode)) : Results.BadRequest(new { error });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OverflowException)
            {
                return Results.Problem($"Could not save configuration: {ex.Message}");
            }
        });

        app.MapPost("/api/vibration", async (HttpContext context) =>
        {
            string expectedOrigin = $"http://{context.Request.Host}";
            if (!string.Equals(context.Request.Headers.Origin.ToString(), expectedOrigin, StringComparison.Ordinal) ||
                !context.Request.HasJsonContentType())
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            try
            {
                VibrationUpdate? update = await context.Request.ReadFromJsonAsync<VibrationUpdate>();
                if (update?.Enabled is not bool enabled)
                    return Results.BadRequest(new { error = "Invalid vibration setting." });
                await controls.SetVibrationAsync(enabled);
                return Results.Json(controls.State(accessCode));
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { error = "Invalid JSON." });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Results.Problem($"Could not save configuration: {ex.Message}");
            }
        });

        await app.StartAsync();
        return new WebDashboard(app);
    }

    internal sealed record VibrationUpdate(bool? Enabled);

    private static IResult Asset(string name, string contentType)
    {
        string resource = $"PoorMansPedal.Daemon.Web.{name}";
        Stream stream = typeof(WebDashboard).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Missing web resource: {resource}");
        return Results.Stream(stream, contentType);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
