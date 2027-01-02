namespace AgentFlowCode.Application.Hints;

/// <summary>The rules everybody begins with. From then on they belong to the person (ADR 0069).</summary>
public static class HelpRules
{
    public const int Longest = 500;
    public const int Most = 30;

    public static readonly IReadOnlyList<(string Key, string Text)> First =
    [
        ("untested", "Warn me when something can reach the main branch or production without a test."),
        ("setup", "Tell me when something I set up cannot work yet, such as an agent that is not signed in or a backlog without a workflow."),
        ("away", "Tell me when something that answered on most days has been away for more than a day. A few hours are normal. When it is gone for weeks, suggest removing it."),
        ("learn", "Suggest to record a fact about me or a project when you will need it again and it is not recorded, or when what is recorded is wrong."),
        ("unhappy", "When I seem unhappy with something, suggest how to make it better."),
        ("few", "Better no hint than one that does not matter for this project."),
    ];
}
