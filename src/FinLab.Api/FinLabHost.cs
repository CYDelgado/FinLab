using System.Net;
using FinLab.Core;

namespace FinLab.Api;

public static class FinLabHost
{
    // Port zero is used by in-process integration tests; production stays on localhost:5074.
    public static WebApplication Build(string[] args, string? dataDirectory = null, int port = 5074)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ApplicationName = typeof(FinLabHost).Assembly.FullName });
        builder.WebHost.ConfigureKestrel(options =>
        {
            // Ignore configured remote endpoints; the only supported transport is loopback.
            options.Configure(new ConfigurationBuilder().Build(), reloadOnChange: false);
            if (port == 0) options.Listen(IPAddress.Loopback, 0);
            else options.ListenLocalhost(port);
            options.Limits.MaxRequestBodySize = PdfInspector.MaxBytes;
            options.AddServerHeader = false;
        });
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        dataDirectory ??= Environment.GetEnvironmentVariable("FINLAB_DATA_DIRECTORY")
            ?? Path.Combine(builder.Environment.ContentRootPath, "..", "..", "Data");
        var lease = DataDirectoryLease.Acquire(dataDirectory);
        try
        {
            builder.Services.AddSingleton(new InspectionStore(Path.Combine(dataDirectory, "finlab.db")));
            builder.Services.AddSingleton<PdfInspector>();
            builder.Services.AddSingleton(new LedgerStore(Path.Combine(dataDirectory, "ledger.db")));
            builder.Services.AddSingleton<ReviewSession>();
            builder.Services.AddSingleton<TransferStore>();
            builder.Services.AddSingleton<FinanceStore>();
            builder.Services.AddSingleton<PlanningStore>();
            builder.Services.AddSingleton<InvoiceStore>();
            builder.Services.AddSingleton<LocalOllama>();
            builder.Services.AddSingleton<ConfigurableStatementParser>();
            builder.Services.AddSingleton<NovoBancoStatementParser>();
            builder.Services.AddSingleton<ActivoBankStatementParser>();
            var app = builder.Build();

            // No remote binding, CORS or public API. Reject arbitrary Host headers (DNS rebinding)
            // and cross-origin browser requests. Other local processes are not isolated.
            app.Use(async (context, next) =>
            {
                var req = context.Request;
                if (context.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote))
                { context.Response.StatusCode=403; return; }
                var host = req.Host.Host;
                if (host is not ("localhost" or "127.0.0.1" or "[::1]" or "::1"))
                {
                    context.Response.StatusCode = 403;
                    return;
                }
                if (req.Headers.TryGetValue("Origin", out var origin) &&
                    !string.Equals(origin.ToString(), $"http://{req.Host}", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.StatusCode = 403;
                    return;
                }
                if (req.Headers.TryGetValue("Sec-Fetch-Site", out var site) && (site.ToString() is "cross-site" or "same-site"))
                {
                    context.Response.StatusCode = 403;
                    return;
                }
                context.Response.Headers["Cache-Control"] = "no-store";
                context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                context.Response.Headers["X-Frame-Options"] = "DENY";
                context.Response.Headers["Referrer-Policy"] = "no-referrer";
                context.Response.Headers["Content-Security-Policy"] =
                    "default-src 'self'; connect-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";
                try { await next(); }
                catch (BadHttpRequestException ex) when (!context.Response.HasStarted)
                { context.Response.StatusCode=ex.StatusCode; await context.Response.WriteAsJsonAsync(new{error="Invalid local request."}); }
                catch (Exception) when (!context.Response.HasStarted && !context.RequestAborted.IsCancellationRequested)
                { context.Response.StatusCode=500; await context.Response.WriteAsJsonAsync(new{error="The local operation could not be completed. Check your data directory and retry."}); }
            });

            app.UseDefaultFiles();
            app.UseStaticFiles();

            var gate = new SemaphoreSlim(1, 1);
            InspectionEndpoints.Map(app, gate);
            LedgerEndpoints.Map(app, gate);
            TransferEndpoints.Map(app, gate);
            FinanceEndpoints.Map(app, gate);
            PlanningEndpoints.Map(app, gate);
            InvoiceEndpoints.Map(app, gate);
            app.Lifetime.ApplicationStopped.Register(lease.Dispose);
            return app;
        }
        catch { lease.Dispose(); throw; }
    }
}
