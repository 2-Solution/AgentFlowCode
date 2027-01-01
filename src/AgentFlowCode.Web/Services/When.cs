namespace AgentFlowCode.Web.Services;

/// <summary>How long ago something was, in a few words.</summary>
public static class When
{
    public static string Ago(DateTimeOffset at, DateTimeOffset? now = null) => ((now ?? DateTimeOffset.UtcNow) - at) switch
    {
        { TotalMinutes: < 1 } => "just now",
        { TotalHours: < 1 } time => $"{(int)time.TotalMinutes} min ago",
        { TotalDays: < 1 } time => $"{(int)time.TotalHours} h ago",
        { TotalDays: < 60 } time => $"{(int)time.TotalDays} d ago",
        { TotalDays: < 730 } time => $"{(int)(time.TotalDays / 30)} months ago",
        var time => $"{(int)(time.TotalDays / 365)} years ago",
    };
}
