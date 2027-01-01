namespace AgentFlowCode.UnitTests.Backlogs;

using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Domain;
using Shouldly;
using Xunit;

/// <summary>How items belong together (issue #74, ADR 0061).</summary>
public sealed class BacklogLinksTests
{
    private static BacklogItem Item(string key, string? description = null, BacklogItem? parent = null, params string[] links) =>
        new() { Id = Guid.NewGuid(), ExternalId = key, Title = key, Description = description, ParentId = parent?.Id, LinkKeys = [.. links] };

    [Fact]
    public void Links_AreSeenFromBothSides_AlsoThoseOnlyNamedInAText()
    {
        var whole = Item("#1", "Parts: #2");
        var part = Item("#2", "See https://x/o/r#3, word#3 and #3.", whole);
        var (named, linked, alone) = (Item("#3"), Item("#4", null, null, "#3", "#99", "#4"), Item("#5", "https://x/o/r#1"));

        var links = BacklogLinks.Of([whole, part, named, linked, alone]);

        links[named.Id].ShouldBe([part.Id, linked.Id], ignoreOrder: true);
        links[part.Id].ShouldBe([named.Id]); // Not the whole: that is shown as its parent.
        links[whole.Id].ShouldBeEmpty();
        links[alone.Id].ShouldBeEmpty(); // An address is no ticket of this backlog.
    }

    [Fact]
    public void AnItem_IsNeverAPartOfItself()
    {
        var top = Item("#1");
        var middle = Item("#2", null, top);
        var low = Item("#3", null, middle);
        BacklogItem[] all = [top, middle, low];

        BacklogLinks.MayBePartOf(low.Id, top.Id, all).ShouldBeTrue();
        BacklogLinks.MayBePartOf(top.Id, low.Id, all).ShouldBeFalse();
        BacklogLinks.MayBePartOf(top.Id, top.Id, all).ShouldBeFalse();
        BacklogLinks.MayBePartOf(top.Id, Guid.NewGuid(), all).ShouldBeFalse();
    }

    [Theory]
    [InlineData(BacklogSourceType.GitHub, null, "o/r", "#12", "https://github.com/o/r/issues/12")]
    [InlineData(BacklogSourceType.GitLab, "https://git.example/", "g/r", "#12", "https://git.example/g/r/-/issues/12")]
    [InlineData(BacklogSourceType.Jira, "https://acme.atlassian.net", "SHOP", "SHOP-12", "https://acme.atlassian.net/browse/SHOP-12")]
    [InlineData(BacklogSourceType.Redmine, "https://red.example", "shop", "#12", "https://red.example/issues/12")]
    [InlineData(BacklogSourceType.Linear, null, "ENG", "ENG-1", null)]
    [InlineData(BacklogSourceType.Local, null, null, null, null)]
    public void ATicket_IsFoundAtItsTracker(BacklogSourceType type, string? server, string? key, string? id, string? address) =>
        BacklogLinks.AddressOf(new ProjectBacklog { SourceType = type, BaseUrl = server, ProjectKey = key }, new BacklogItem { ExternalId = id, Title = "t" }).ShouldBe(address);
}
