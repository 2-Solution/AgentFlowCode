namespace AgentFlowCode.Web.Services;

using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using AgentFlowCode.Web.Components.Shared;
using Microsoft.AspNetCore.DataProtection;

/// <summary>
/// Shows the files of a run (ADR 0044). An agent or a test wrote them, so the
/// page is locked in: it has no origin, thus no cookie and no way to act as the
/// person who opens it, and it loads nothing from elsewhere. For its own
/// pictures the address holds a ticket for this one run, valid for an hour.
/// </summary>
public static class ResultPages
{
    private const string Policy =
        "sandbox allow-scripts; default-src 'none'; img-src 'self' data: blob:; media-src 'self' data: blob:; font-src data:; "
        + "style-src 'unsafe-inline'; script-src 'unsafe-inline' 'unsafe-eval' blob:; connect-src data: blob:";

    /// <summary>A page without an origin has no storage; reports fail without one.</summary>
    private const string Storage = """
        <!doctype html><script>for (const name of ['localStorage', 'sessionStorage']) { const all = new Map(); Object.defineProperty(window, name, { value: {
        getItem: k => all.get(String(k)) ?? null, setItem: (k, v) => void all.set(String(k), String(v)), removeItem: k => void all.delete(String(k)), clear: () => all.clear(),
        key: i => [...all.keys()][i] ?? null, get length() { return all.size; } } }); }</script>

        """;

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/results/{taskId:guid}/{runId:guid}/{**path}", (HttpContext context, IDataProtectionProvider protection, Guid taskId, Guid runId, string path) =>
        {
            var ticket = Protector(protection).Protect($"{taskId}/{runId}/{context.User.FindFirst(SessionToken.Claim)?.Value}", TimeSpan.FromHours(1));
            context.Response.Headers.CacheControl = "no-store";
            return Results.LocalRedirect($"/results/open/{ticket}/{Escape(path)}");
        }).RequireAuthorization();

        endpoints.MapGet("/results/open/{ticket}/{**path}", async (
            HttpContext context, IDataProtectionProvider protection, IHttpClientFactory clients, string ticket, string path) =>
        {
            string[] parts;
            try
            {
                parts = Protector(protection).Unprotect(ticket).Split('/', 3);
            }
            catch (CryptographicException)
            {
                return Results.NotFound();
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, $"api/tasks/{parts[0]}/runs/{parts[1]}/results/{Escape(path)}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", parts[2]);
            var response = await clients.CreateClient(WebSignIn.ApiClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, context.RequestAborted);
            context.Response.RegisterForDispose(response);
            if (!response.IsSuccessStatusCode)
            {
                return Results.NotFound();
            }

            context.Response.Headers.ContentSecurityPolicy = Policy;
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            var type = RunResultsView.TypeOf(path);
            if (!type.StartsWith("text/html", StringComparison.Ordinal))
            {
                return Results.Stream(await response.Content.ReadAsStreamAsync(context.RequestAborted), type);
            }

            return Results.Bytes([.. Encoding.UTF8.GetBytes(Storage), .. await response.Content.ReadAsByteArrayAsync(context.RequestAborted)], type);
        }).AllowAnonymous();
    }

    private static ITimeLimitedDataProtector Protector(IDataProtectionProvider protection) =>
        protection.CreateProtector("results").ToTimeLimitedDataProtector();

    private static string Escape(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
}
