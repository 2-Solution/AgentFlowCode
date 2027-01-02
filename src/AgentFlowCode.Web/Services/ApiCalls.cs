namespace AgentFlowCode.Web.Services;

using System.Net;
using Microsoft.AspNetCore.Components;

/// <summary>
/// The calls of an open page to the API. When the session ends meanwhile, the page is loaded
/// anew, which leads to the sign-in and back (issue #115); no page has to think of it.
/// </summary>
public sealed class ApiCalls(HttpMessageHandler inner, NavigationManager navigation) : DelegatingHandler(inner)
{
    private static readonly TimeSpan Usual = TimeSpan.FromSeconds(30);

    /// <summary>A trial of a step type runs while the person waits; the API ends it earlier.</summary>
    private static readonly TimeSpan Trial = TimeSpan.FromSeconds(100);

    private int isOver;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(request.RequestUri!.AbsolutePath.EndsWith("/step-types/try", StringComparison.Ordinal) ? Trial : Usual);
        var response = await base.SendAsync(request, limit.Token);

        // A page that is only rendered once was checked when it was asked for.
        if (response.StatusCode != HttpStatusCode.Unauthorized || navigation.GetType().Name == "HttpNavigationManager")
        {
            return response;
        }

        if (Interlocked.Exchange(ref this.isOver, 1) == 0)
        {
            navigation.NavigateTo(navigation.Uri, forceLoad: true);
        }

        // The browser leaves the page; until then it must not show an error.
        await Task.Delay(TimeSpan.FromSeconds(20), cancellationToken);
        return response;
    }
}
