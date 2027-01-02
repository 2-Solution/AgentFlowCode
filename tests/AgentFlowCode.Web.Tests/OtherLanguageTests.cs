namespace AgentFlowCode.Web.Tests;

using System.Globalization;
using AgentFlowCode.Web.Components.Shared;
using AgentFlowCode.Web.Services.RunView;
using Bunit;
using Shouldly;
using Xunit;

/// <summary>What the pages keep when they speak another language (issue #84).</summary>
public sealed class OtherLanguageTests : IDisposable
{
    private readonly BunitContext context = new();
    private readonly CultureInfo before = CultureInfo.CurrentUICulture;

    public void Dispose()
    {
        CultureInfo.CurrentUICulture = this.before;
        this.context.Dispose();
    }

    [Theory]
    [InlineData("es")]
    [InlineData("ko")]
    public void Wordmark_IsAName_AndStaysAsItIs(string language)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);

        this.context.Render<Brand>().Find(".af-wordmark").TextContent.ShouldBe("AgentFlow Code");
    }

    [Fact]
    public void ActivityMap_MakesALongWordSmaller_SoThatItStaysInItsPlace()
    {
        double Size(string language)
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            var card = new RunCard("ok", "Approval", "", default, RunCardState.Running, "", "", 1, null, null, null, null, []);
            var map = this.context.Render<RunActivityMap>(p => p.Add(m => m.Card, card)
                .Add(m => m.Entries, [new ActivityEntry(RunActivity.You, "?", DateTimeOffset.UtcNow, null)]));
            return double.Parse(map.Find(".am-dock.active .am-second").GetAttribute("font-size")!, CultureInfo.InvariantCulture);
        }

        Size("en").ShouldBe(9.5);
        Size("fr").ShouldBeLessThan(9.5); // "maintenant" ran out of its dock.
    }
}
