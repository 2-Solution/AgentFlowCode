namespace AgentFlowCode.Web.Services;

/// <summary>How long ago something was, in a few words.</summary>
public static class When
{
    public static string Ago(DateTimeOffset at, DateTimeOffset? now = null) => ((now ?? DateTimeOffset.UtcNow) - at) switch
    {
        { TotalMinutes: < 1 } => L.T("just now"),
        { TotalHours: < 1 } time => L.T("{0} min ago", (int)time.TotalMinutes),
        { TotalDays: < 1 } time => L.T("{0} h ago", (int)time.TotalHours),
        { TotalDays: < 60 } time => L.T("{0} d ago", (int)time.TotalDays),
        { TotalDays: < 730 } time => L.T("{0} months ago", (int)(time.TotalDays / 30)),
        var time => L.T("{0} years ago", (int)(time.TotalDays / 365)),
    };
}
