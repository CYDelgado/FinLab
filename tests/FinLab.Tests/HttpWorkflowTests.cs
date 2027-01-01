using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FinLab.Api;
using FinLab.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace FinLab.Tests;

// Real Kestrel over an ephemeral loopback port, isolated databases, no live banking data.
public sealed class HttpWorkflowTests
{
    private sealed class Host : IAsyncDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "finlab-http-" + Guid.NewGuid().ToString("N"));
        private WebApplication? _app;
        public HttpClient Client { get; private set; } = null!;
        public async Task Start()
        {
            _app = FinLabHost.Build([], _directory, 0);
            await _app.StartAsync();
            var addresses = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
            Client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(Assert.Single(addresses.Addresses)), Timeout = TimeSpan.FromSeconds(30) };
        }
        public async ValueTask DisposeAsync()
        {
            Client?.Dispose();
            if (_app is not null) { await _app.StopAsync(); await _app.DisposeAsync(); }
            if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
        }
        public async Task<T> Read<T>(HttpResponseMessage response)
        {
            using (response) { response.EnsureSuccessStatusCode(); return (await response.Content.ReadFromJsonAsync<T>())!; }
        }
        public async Task<InspectionResponse> Inspect()
        {
            using var pdf = new ByteArrayContent(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "samples", "novo-banco-integrated-demo.pdf")));
            pdf.Headers.ContentType = new("application/pdf");
            return await Read<InspectionResponse>(await Client.PostAsync("/api/inspect?mode=native", pdf));
        }
        public async Task<NovoBancoDocumentPreview> Preview(string hash) =>
            await Read<NovoBancoDocumentPreview>(await Client.PostAsJsonAsync("/api/novo-banco-preview", new NovoBancoRequest([], SourceHash: hash)));
    }

    [Fact]
    public async Task HealthAndBrowserAccessPolicy()
    {
        await using var host = new Host(); await host.Start();
        using var health = await host.Client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.True(health.Headers.CacheControl!.NoStore);
        Assert.Equal("nosniff", Assert.Single(health.Headers.GetValues("X-Content-Type-Options")));
        using var payload = JsonDocument.Parse(await health.Content.ReadAsStringAsync());
        Assert.True(payload.RootElement.GetProperty("localOnly").GetBoolean());
        Assert.Equal(PdfInspector.Version, payload.RootElement.GetProperty("version").GetString());
        foreach (var header in new[] { ("Host", "untrusted.invalid"), ("Origin", "https://untrusted.invalid"), ("Sec-Fetch-Site", "cross-site"), ("Sec-Fetch-Site", "same-site") })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/health");
            request.Headers.Add(header.Item1, header.Item2);
            using var response = await host.Client.SendAsync(request);
            // Host filtering may refuse a forged Host before our own middleware.
            if (header.Item1 == "Host") Assert.Contains(response.StatusCode, new[] { HttpStatusCode.BadRequest, HttpStatusCode.Forbidden });
            else Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    [Fact]
    public async Task ReviewedImportIsIdempotentAndErrorsDoNotWrite()
    {
        await using var host = new Host(); await host.Start(); var client = host.Client;
        using var badPdf = await client.PostAsync("/api/inspect", new StringContent("not a PDF"));
        Assert.Equal(HttpStatusCode.BadRequest, badPdf.StatusCode);
        var inspection = await host.Inspect(); Assert.False(inspection.PreviouslyInspected);
        var review = await host.Preview(inspection.Report.Sha256); Assert.NotNull(review.ReviewToken);
        var request = new LedgerImportRequest(review.ReviewToken, review.Accounts[0].Index, "Fictional current", true);
        using var unconfirmed = await client.PostAsJsonAsync("/api/ledger/import", request with { Confirmed = false });
        Assert.Equal(HttpStatusCode.BadRequest, unconfirmed.StatusCode);
        Assert.Empty(await host.Read<LedgerAccountSummary[]>(await client.GetAsync("/api/ledger/accounts")));
        var receipt = await host.Read<LedgerImportReceipt>(await client.PostAsJsonAsync("/api/ledger/import", request));
        Assert.False(receipt.AlreadyImported); Assert.Equal(2, receipt.MovementCount);
        var repeat = await host.Read<LedgerImportReceipt>(await client.PostAsJsonAsync("/api/ledger/import", request));
        Assert.True(repeat.AlreadyImported); Assert.Equal(receipt.ImportId, repeat.ImportId);
        var account = await host.Read<LedgerAccountDetail>(await client.GetAsync("/api/ledger/accounts/" + receipt.AccountId));
        Assert.Equal(2, account.Movements.Count); Assert.Equal(30000L, Assert.Single(account.Statements).ClosingMinor);
        using var cleared = await client.DeleteAsync("/api/review"); Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        using var stale = await client.PostAsJsonAsync("/api/ledger/import", request); Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
        var month = account.Movements[0].BookingDate[..7];
        var finance = await host.Read<MonthlyFinance>(await client.GetAsync("/api/finance/month?month=" + month));
        Assert.Equal(2L, finance.MovementCount); Assert.Equal("1500", finance.OutflowMinor); Assert.Equal("7500", finance.InflowMinor);
        var debit = account.Movements.Single(x => x.AmountMinor < 0);
        var assignment = new CategorizeRequest(new(debit.ImportId, debit.Sequence), "groceries");
        using var assigned = await client.PostAsJsonAsync("/api/finance/category", assignment); Assert.Equal(HttpStatusCode.NoContent, assigned.StatusCode);
        var updated = await host.Read<MonthlyFinance>(await client.GetAsync("/api/finance/month?month=" + month));
        Assert.Contains(updated.Categories, x => x.Id == "groceries" && x.Minor == "1500");
        using var removed = await client.DeleteAsync("/api/ledger/imports/" + receipt.ImportId); Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        var after = await host.Read<LedgerAccountDetail>(await client.GetAsync("/api/ledger/accounts/" + receipt.AccountId)); Assert.Empty(after.Movements);
    }
}
