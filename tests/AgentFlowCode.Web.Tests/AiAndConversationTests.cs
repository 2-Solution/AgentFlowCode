namespace AgentFlowCode.Web.Tests;

using System.Net;
using System.Text;
using AgentFlowCode.Web.Components.Pages;
using AgentFlowCode.Web.Components.Shared;
using AgentFlowCode.Web.Services;
using Bunit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>The page AI and the conversation (ADR 0052).</summary>
public sealed class AiAndConversationTests : IDisposable
{
    private const string Suggestion = "00000000-0000-0000-0000-00000000000c";
    private readonly Backend backend = new();
    private readonly BunitContext context = new();

    public AiAndConversationTests()
    {
        this.context.JSInterop.Mode = JSRuntimeMode.Loose;
        this.context.JSInterop.Setup<string>("agentFlowTalk.page").SetResult("/workflows");
        this.context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        this.context.Services.AddSingleton(new ApiClient(new HttpClient(this.backend) { BaseAddress = new Uri("http://localhost/") }));
        this.backend.Answers["POST api/assistant/messages"] = "{}";
    }

    public void Dispose() => this.context.Dispose();

    [Fact]
    public void Ai_ShowsWhoDoesWhichWork_AndHidesWhatNobodySetUp()
    {
        this.backend.Answers["GET api/agents"] = """[{"harness":"codex","problem":null,"signedInBy":null},{"harness":"claude","problem":null,"signedInBy":"subscription"}]""";
        this.backend.Answers["GET api/inference-systems"] = """[{"id":"00000000-0000-0000-0000-000000000002","name":"house","type":"openai-compatible","baseUrl":"http://10.0.0.5/v1","defaultModel":"qwen","models":[],"isDefault":true}]""";
        this.backend.Answers["GET api/workflows"] = """[{"id":"00000000-0000-0000-0000-000000000001","name":"w","description":"","version":"1","title":"Delivery","createdAt":"2027-01-01T10:00:00Z","updatedAt":"2027-01-01T10:00:00Z"}]""";
        this.backend.Answers["GET api/workflows/00000000-0000-0000-0000-000000000001/spec"] = """{"id":"w","title":"Delivery","nodes":[{"id":"a","title":"Implementer","harness":"claude"},{"id":"b","title":"Architect","harness":"inference","inference":"house"}]}""";
        this.backend.Answers["GET api/access-keys"] = "[]";

        var cut = this.context.Render<Ai>();

        cut.FindAll(".flow-exec strong").Select(h => h.TextContent).ShouldBe(["house", "Claude Code"]);
        cut.FindAll(".flow-place strong").Select(h => h.TextContent).ShouldBe(["Your network", "api.anthropic.com"]);
        cut.FindAll(".side").ShouldBeEmpty();
        cut.FindAll(".flow-exec")[0].Click();
        cut.Find(".side-uses").TextContent.ShouldContain("Architect");

        cut.Find(".page-sub .btn-primary").Click();
        cut.FindAll(".side .pick strong").Select(h => h.TextContent).ShouldBe(["Codex", "Inference server"]);
    }

    [Fact]
    public void Agent_GetsAnEndpointInsteadOfAnAccount()
    {
        const string House = "00000000-0000-0000-0000-000000000002";
        this.backend.Answers["GET api/agents"] = """[{"harness":"claude","problem":null,"signedInBy":null},{"harness":"gemini","problem":null,"signedInBy":null}]""";
        this.backend.Answers["GET api/inference-systems"] = $$"""[{"id":"{{House}}","name":"house","type":"openai-compatible","baseUrl":"http://10.0.0.5/v1","defaultModel":"qwen","models":[],"isDefault":true}]""";
        this.backend.Answers[$"GET api/inference-systems/{House}/state"] = """{"isReachable":true,"milliseconds":3,"models":["qwen"],"problem":null,"interfaces":["chat","messages"]}""";
        this.backend.Answers["GET api/workflows"] = "[]";
        this.backend.Answers["PUT api/agents/claude/access"] = "{}";
        var cut = this.context.Render<Ai>();

        cut.Find(".page-sub .btn-primary").Click();
        cut.FindAll(".side .pick")[0].Click();
        cut.FindAll(".way input")[0].Change(true);
        cut.Markup.ShouldNotContain("does not offer");
        cut.Find(".side form").Submit();
        this.backend.Sent.ShouldContain(s => s.StartsWith("PUT api/agents/claude/access", StringComparison.Ordinal) && s.Contains(House, StringComparison.Ordinal));

        cut.Find(".side-close").Click();
        cut.Find(".page-sub .btn-primary").Click();
        cut.FindAll(".side .pick")[1].Click();
        cut.FindAll(".way input")[0].Change(true);
        cut.Find(".side form").TextContent.ShouldContain("does not offer");
    }

    [Fact]
    public void Account_ShowsNoFormUntilAskedFor()
    {
        const string Me = """{"id":"00000000-0000-0000-0000-000000000001","userName":"mia","displayName":"Mia","source":"local","isAdmin":true,"isDisabled":false,"isLocked":false}""";
        this.backend.Answers["GET api/auth/me"] = Me;
        this.backend.Answers["GET api/users"] = $"[{Me},{Me.Replace("0001", "0002", StringComparison.Ordinal).Replace("mia", "noa", StringComparison.Ordinal).Replace("Mia", "Noa", StringComparison.Ordinal)}]";
        var cut = this.context.Render<Account>();

        cut.FindAll(".side").ShouldBeEmpty();
        cut.FindAll(".users").ShouldBeEmpty(); // The users have a page of their own (issue #110).
        cut.Find("[aria-label=Password] .btn").Click();
        cut.FindAll("input[type=password]").Count.ShouldBe(2);

        var users = this.context.Render<Users>();
        users.FindAll(".users tbody tr").Count.ShouldBe(2);
        users.FindAll(".side").ShouldBeEmpty();
        users.Find("input[type=search]").Input("NO"); // A list that can be searched (issue #130).
        users.Find(".users tbody tr").TextContent.ShouldContain("Noa");
        users.FindAll(".users tbody tr").Count.ShouldBe(1);
        users.Find(".page-sub .btn").Click();
        users.FindAll("input[type=password]").Count.ShouldBe(1);
    }

    /// <summary>Issue #111: password, picture and number, then the codes that are seen once.</summary>
    [Fact]
    public void TwoFactor_IsTurnedOnStepByStep()
    {
        const string Me = """{"id":"00000000-0000-0000-0000-000000000001","userName":"mia","displayName":"Mia","source":"local","isAdmin":false,"isDisabled":false,"isLocked":false}""";
        this.backend.Answers["GET api/auth/me"] = Me;
        this.backend.Answers["GET api/access-keys"] = "[]";
        this.backend.Answers["POST api/auth/two-factor"] = """{"key":"GEZDGNBVGY3TQOJQ","address":"otpauth://totp/AgentFlowCode:mia?secret=GEZDGNBVGY3TQOJQ&issuer=AgentFlowCode"}""";
        this.backend.Answers["POST api/auth/two-factor/confirm"] = """{"codes":["AAAAA-BBBBB","CCCCC-DDDDD"]}""";
        var cut = this.context.Render<Account>();

        cut.Find("[aria-label='Two-factor sign-in'] .btn").Click();
        cut.FindAll(".own-code").ShouldBeEmpty();
        cut.Find("#own-password").Change("a long first password");
        cut.Find(".side form").Submit();
        cut.Find(".own-code svg").ShouldNotBeNull();
        cut.Find(".side pre").TextContent.ShouldBe("GEZDGNBVGY3TQOJQ");

        this.backend.Answers["GET api/auth/me"] = Me.Replace("\"isLocked\":false", "\"isLocked\":false,\"hasTwoFactor\":true");
        cut.Find("#own-number").Change("123456");
        cut.Find(".side form").Submit();
        cut.Find(".side pre").TextContent.ShouldBe("AAAAA-BBBBB\nCCCCC-DDDDD");
        cut.FindAll(".own-code").ShouldBeEmpty();
        cut.Find("[aria-label='Two-factor sign-in'] .btn").TextContent.ShouldBe("Turn off");

        cut.Find(".side .btn-primary").Click();
        cut.Markup.ShouldNotContain("AAAAA-BBBBB");
    }

    [Fact]
    public void Account_OfADirectory_IsManagedThere()
    {
        this.backend.Answers["GET api/access-keys"] = "[]";
        this.backend.Answers["GET api/auth/me"] = """{"id":"00000000-0000-0000-0000-000000000001","userName":"mia","displayName":"Mia","source":"ldap","isAdmin":false,"isDisabled":false,"isLocked":false}""";
        var cut = this.context.Render<Account>();

        cut.FindAll(".own-row button").ShouldBeEmpty();
        cut.Find("[aria-label=Password]").TextContent.ShouldContain("company directory");
    }

    [Theory]
    [InlineData("ai", ".flow-exec")]
    [InlineData("resources", ".net-node")]
    public void Talk_ShowsTheLivePicture(string kind, string part)
    {
        this.context.JSInterop.Setup<string>("agentFlowBrowser").SetResult("Mozilla/5.0 (X11; Linux) Firefox/140");
        this.backend.Answers["GET api/agents"] = "[]";
        this.backend.Answers["GET api/workflows"] = "[]";
        this.backend.Answers["GET api/projects"] = "[]";
        this.backend.Answers["GET api/connections"] = """{"connections":[],"isAdministrator":false}""";
        this.backend.Answers["GET api/responsibilities"] = """{"responsibilities":[],"people":[],"administrators":[],"mayChange":false}""";
        this.backend.Answers["GET api/inference-systems"] = """[{"id":"00000000-0000-0000-0000-000000000002","name":"house","type":"openai-compatible","baseUrl":"http://10.0.0.5/v1","defaultModel":"qwen","models":[],"isDefault":true}]""";
        this.Talk($$"""{"id":2,"fromPerson":false,"text":"Here.","at":"2027-01-01T10:00:00Z","shows":[{"kind":"{{kind}}","id":null}],"questions":[],"suggestions":[]}""");

        var cut = this.context.Render<Conversation>();

        cut.WaitForAssertion(() => cut.FindAll(part).ShouldNotBeEmpty());
        cut.FindAll(part).Last().Click();
        this.context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri.ShouldContain($"{kind}?show=model");
    }

    [Fact]
    public void AccessKey_IsShownOnce_WithTheCommandForClaudeCode()
    {
        this.backend.Answers["GET api/access-keys"] = "[]";
        this.backend.Answers["POST api/access-keys"] = """{"key":{"id":"00000000-0000-0000-0000-00000000000e","name":"Laptop","mayChange":false,"createdAt":"2027-01-01T10:00:00Z","expiresAt":"2027-04-01T10:00:00Z"},"token":"afc_123"}""";
        var cut = this.context.Render<AccessKeys>();

        cut.FindAll(".key-form").ShouldBeEmpty();
        cut.Find(".key-add").Click();
        cut.Find(".key-form input.af-input").Input("Laptop");
        cut.Find(".key-form").Submit();

        cut.FindAll(".key-new pre")[1].TextContent.ShouldBe("claude mcp add --transport http agentflowcode http://localhost:5100/mcp --header \"Authorization: Bearer afc_123\"");
        cut.Find(".key-new > .btn").Click();
        cut.Markup.ShouldNotContain("afc_123");
    }

    [Fact]
    public void Suggestion_SaysWhatItDoes_AndWaitsForTheYes()
    {
        this.Talk($$"""{"id":2,"fromPerson":false,"text":"Shall we?","at":"2027-01-01T10:00:00Z","shows":[],"questions":[],"suggestions":[{"id":"{{Suggestion}}","title":"Start work","effect":[{"name":"Project","value":"Shop"}],"state":"Open"}]}""");
        this.backend.Answers[$"POST api/assistant/suggestions/{Suggestion}/accept"] = "{}";
        var cut = this.context.Render<Conversation>();

        cut.Find(".chat-suggestion").TextContent.ShouldContain("Shop");
        this.backend.Sent.ShouldNotContain(s => s.StartsWith("POST", StringComparison.Ordinal));
        cut.Find(".chat-decide .btn-primary").Click();
        this.backend.Sent.ShouldContain(s => s.StartsWith($"POST api/assistant/suggestions/{Suggestion}/accept", StringComparison.Ordinal));
    }

    /// <summary>A credential goes with the yes, and never into the conversation (issue #103).</summary>
    [Fact]
    public void ASuggestionThatNeedsAToken_HasAFieldForIt()
    {
        this.Talk($$"""{"id":2,"fromPerson":false,"text":"Shall we?","at":"2027-01-01T10:00:00Z","shows":[],"questions":[],"suggestions":[{"id":"{{Suggestion}}","title":"Connect a system","effect":[{"name":"Name","value":"Code"},{"name":"Token","value":"You enter it here.","isSecret":true}],"state":"Open"}]}""");
        this.backend.Answers[$"POST api/assistant/suggestions/{Suggestion}/accept"] = "{}";
        var cut = this.context.Render<Conversation>();

        cut.Find(".chat-decide .btn-primary").HasAttribute("disabled").ShouldBeTrue();
        cut.Find(".chat-suggestion input[type=password]").Input("s3cret-token");
        cut.Find(".chat-decide .btn-primary").Click();

        this.backend.Sent.ShouldContain(s => s.StartsWith($"POST api/assistant/suggestions/{Suggestion}/accept", StringComparison.Ordinal) && s.Contains("s3cret-token", StringComparison.Ordinal));
        cut.Markup.ShouldNotContain("s3cret-token");
    }

    [Fact]
    public void AMessageWithACredential_IsNotSent_ButOffersTheField()
    {
        const string Hub = "00000000-0000-0000-0000-000000000021";
        this.Talk();
        this.backend.Answers["GET api/connections"] = $$"""{"isAdministrator":true,"connections":[{"id":"{{Hub}}","name":"Hub","kind":"GitHub","credential":"token","forAllProjects":true,"projects":[],"uses":[],"mayChangeAccess":true,"mayChangeUse":true}]}""";
        this.backend.Answers[$"PUT api/connections/{Hub}"] = $$"""{"id":"{{Hub}}","name":"Hub"}""";
        var cut = this.context.Render<Conversation>();

        cut.Find(".talk-compose textarea").Input("my token: abcdef123456");
        cut.Find(".talk-compose").Submit();
        this.backend.Sent.ShouldNotContain(s => s.StartsWith("POST", StringComparison.Ordinal));

        cut.Find("textarea").GetAttribute("value").ShouldBe("my ...");
        cut.Find(".chat-secret input[type=password]").Input("abcdef123456");
        cut.Find(".chat-secret form").Submit();
        this.backend.Sent.ShouldContain(s => s.StartsWith($"PUT api/connections/{Hub}", StringComparison.Ordinal) && s.Contains("abcdef123456", StringComparison.Ordinal));
        cut.Find(".chat-secret").TextContent.ShouldContain("Hub has its new token");
    }

    /// <summary>What the page beside it shows is only named in the chat (issue #101).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BesideAPage_ThePartIsOnlyNamed(bool beside)
    {
        this.backend.Answers["GET api/agents"] = "[]";
        this.backend.Answers["GET api/workflows"] = "[]";
        this.backend.Answers["GET api/inference-systems"] = "[]";
        this.Talk("""{"id":2,"fromPerson":false,"text":"Here.","at":"2027-01-01T10:00:00Z","shows":[{"kind":"ai","id":null}],"questions":[],"suggestions":[]}""");

        var cut = this.context.Render<Conversation>(p => p.Add(c => c.Beside, beside));

        cut.FindAll(".chat-part").Count.ShouldBe(beside ? 1 : 0);
        cut.FindAll(".part-live").Count.ShouldBe(beside ? 0 : 1);
    }

    [Fact]
    public void Questions_ComeOneAfterTheOther_AndGoOutTogether()
    {
        this.Talk("""{"id":2,"fromPerson":false,"text":"","at":"2027-01-01T10:00:00Z","shows":[],"suggestions":[],"questions":[{"question":"Colour?","choices":["Red","Blue"]},{"question":"For whom?","choices":[]}]}""");
        var cut = this.context.Render<Conversation>();

        cut.Find(".talk-steps").TextContent.ShouldContain("1 of 2");
        cut.FindAll(".talk-choice")[1].Click();
        cut.Find(".talk-question h2").TextContent.ShouldBe("For whom?");
        this.backend.Sent.ShouldNotContain(s => s.StartsWith("POST", StringComparison.Ordinal));
        cut.Find(".talk-own input").Input("Children");
        cut.Find(".talk-own").Submit();

        var sent = this.backend.Sent.Single(s => s.StartsWith("POST", StringComparison.Ordinal));
        sent.ShouldContain("Colour?\\nBlue\\n\\nFor whom?\\nChildren");
        sent.ShouldContain("\"/workflows\"");
    }

    [Fact]
    public void ARefusedMessage_KeepsTheText()
    {
        this.Talk();
        this.backend.Answers["POST api/assistant/messages"] = "400 {\"errors\":[\"Not now.\"]}";
        var cut = this.context.Render<Conversation>();

        cut.Find("textarea").Input("Add a test");
        cut.Find(".talk-compose").Submit();

        cut.Find(".validation-errors").TextContent.ShouldBe("Not now.");
        cut.Find("textarea").GetAttribute("value").ShouldBe("Add a test");
    }

    [Fact]
    public void ATabFromBeforeAnUpdate_KeepsWorking()
    {
        // Regression: its old script has no agentFlowTalk, and that ended the whole page.
        this.context.JSInterop.SetupVoid("agentFlowTalk.follow", _ => true).SetException(new Microsoft.JSInterop.JSException("undefined"));
        this.context.Services.AddScoped<Todos>();
        this.context.Render<AgentFlowCode.Web.Components.Layout.TalkDock>().Find(".af-dock").ShouldNotBeNull();
    }

    [Fact]
    public void NewChat_AsksFirst_AndCanBeKept()
    {
        this.Talk("""{"id":1,"fromPerson":true,"text":"Hello","at":"2027-01-01T10:00:00Z","shows":[],"questions":[],"suggestions":[]}""");
        this.backend.Answers["DELETE api/assistant"] = "{}";
        var cut = this.context.Render<Conversation>();

        cut.Find(".chat-head .chat-tool").Click();
        cut.FindAll(".chat-fresh button")[1].Click();
        cut.FindAll(".chat-fresh").ShouldBeEmpty();
        this.backend.Sent.ShouldNotContain(s => s.StartsWith("DELETE", StringComparison.Ordinal));

        cut.Find(".chat-head .chat-tool").Click();
        cut.Find(".chat-fresh .btn-primary").Click();
        this.backend.Sent.ShouldContain(s => s.StartsWith("DELETE api/assistant", StringComparison.Ordinal));
    }

    [Fact]
    public void StylesAndScripts_HaveAnAddressPerVersion()
    {
        // Regression: after an update browsers showed the new pages with the old styles they had kept.
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "AgentFlowCode.slnx")))
        {
            root = Path.GetDirectoryName(root.TrimEnd(Path.DirectorySeparatorChar))!;
        }

        var startup = File.ReadAllText(Path.Combine(root, "src", "AgentFlowCode.Web", "Startup.cs"));
        startup.ShouldContain(".MapStaticAssets()");
        startup.ShouldContain(".WithStaticAssets()");
        startup.ShouldNotContain("UseStaticFiles");
    }

    private void Talk(string message = "") =>
        this.backend.Answers["GET api/assistant"] = $$"""{"model":"house","isThinking":false,"problem":null,"messages":[{{message}}]}""";
}
