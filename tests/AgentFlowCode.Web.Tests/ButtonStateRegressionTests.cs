namespace AgentFlowCode.Web.Tests;

using System.Net;
using System.Text;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Web.Components.Pages;
using AgentFlowCode.Web.Services;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>
/// Regression tests for the issue-8 report "buttons do nothing although they
/// are not disabled": page buttons were rendered with literal
/// <c>disabled="_field"</c> attributes (permanent, invisible in the source)
/// while the broken app.css dropped the <c>.btn:disabled</c> styling, so the
/// dead buttons looked clickable. These tests pin the component-level part;
/// the CSS part is pinned by <see cref="AppCss"/>.
/// </summary>
public sealed class ButtonStateRegressionTests
{
    [Fact]
    public void Projects_CreateButton_IsEnabledWhileIdle()
    {
        using var context = new BunitContext();
        context.Services.AddSingleton(new ApiClient(Client()));
        var cut = context.Render<Projects>();

        // The form opens at the side (issue 7):
        // reveal it first, then assert the button is enabled while idle.
        cut.Find(".page-sub .btn-primary").Click();
        cut.WaitForAssertion(() =>
            cut.Find(".side button.btn-primary").GetAttribute("disabled").ShouldBeNull());
    }

    [Fact]
    public void Ai_EditButton_ClickReactsAndOpensTheEditForm()
    {
        using var context = new BunitContext();
        var handler = new FakeHttp();
        handler.Responses["api/inference-systems"] =
            """
            [
                {"id": "00000000-0000-0000-0000-000000000002", "name": "local-aipc", "type": "openai-compatible", "baseUrl": "http://localhost/v1", "defaultModel": "qwen3", "models": ["qwen3"], "apiKeyEnvVar": "LOCALAI_API_KEY", "notes": null, "isDefault": true}
            ]
            """;
        context.Services.AddSingleton(new ApiClient(Client(handler)));
        context.Services.AddSingleton<Microsoft.Extensions.Configuration.IConfiguration>(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        var cut = context.Render<Ai>();

        cut.Find(".flow-exec").Click();
        var edit = cut.FindAll("button.btn-small").First(b => b.TextContent.Trim() == "Edit");
        edit.Click();

        cut.Markup.ShouldContain("Edit local-aipc");
    }

    [Fact]
    public void Tasks_CreateButton_IsEnabledWhileIdle()
    {
        using var context = new BunitContext();
        context.Services.AddSingleton(new ApiClient(Client()));
        var cut = context.Render<Tasks>();

        // The form opens at the side, only when asked for.
        cut.FindAll("#task-title").ShouldBeEmpty();
        cut.Find(".page-sub .btn-primary").Click();
        cut.Find(".side #task-title");

        cut.Find(".side button.btn-primary").GetAttribute("disabled").ShouldBeNull();
        cut.Find(".side-close").Click();
        cut.FindAll(".side").ShouldBeEmpty();
    }

    /// <summary>
    /// app.css must not contain an unclosed rule: one unclosed <c>{</c> made
    /// the browser drop every following rule, including the whole canvas
    /// section and <c>.btn:disabled</c> — the visual half of the issue-8
    /// report. (Red before the fix: the file ended with the
    /// <c>.node-cards</c> rule left open.)
    /// </summary>
    [Fact]
    public void AppCss_EveryRuleIsClosedAndDisabledStylingSurvives()
    {
        var css = File.ReadAllText(FindWebFile("wwwroot/app.css"));

        var depth = 0;
        for (var i = 0; i < css.Length; i++)
        {
            if (css[i] == '{')
            {
                depth++;
            }
            else if (css[i] == '}')
            {
                depth--;
                depth.ShouldBeGreaterThanOrEqualTo(0, $"unbalanced '}}' at index {i}");
            }
        }

        depth.ShouldBe(0, "an unclosed '{' drops every rule after it");
        css.ShouldContain(".btn:disabled");
        css.ShouldContain(".graph-edge");
    }

    private static HttpClient Client(FakeHttp? handler = null)
    {
        var fake = handler ?? new FakeHttp();
        // The catalog pages load their lists on init: empty lists keep the
        // components idle so the create buttons render enabled.
        fake.Responses["api/projects"] = "[]";
        fake.Responses["api/tasks"] = "[]";
        fake.Responses["api/runs"] = """{"runs":[],"found":0,"all":0,"states":{},"projects":[],"workflows":[]}""";
        return new HttpClient(fake) { BaseAddress = new Uri("http://localhost/") };
    }

    private static string FindWebFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "AgentFlowCode.Web", relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException($"src/AgentFlowCode.Web/{relative} not found above {AppContext.BaseDirectory}");
    }

    private sealed class FakeHttp : HttpMessageHandler
    {
        public Dictionary<string, string> Responses { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath.TrimStart('/');
            if (this.Responses.TryGetValue(path, out var body))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
