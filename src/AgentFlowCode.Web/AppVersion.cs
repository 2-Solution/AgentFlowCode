namespace AgentFlowCode.Web;

using System.Reflection;

/// <summary>
/// Single source of the application version: the InformationalVersion of the
/// Web assembly, set by the Version property in AgentFlowCode.Web.csproj and
/// shown in the sidebar footer. Build metadata (a trailing "+sha") is not
/// displayed.
/// </summary>
public static class AppVersion
{
    public static string Value { get; } = ReadVersion();

    private static string ReadVersion()
    {
        var informational = typeof(AppVersion).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        if (string.IsNullOrEmpty(informational))
        {
            return "unknown";
        }

        var metadataStart = informational.IndexOf('+');
        return metadataStart >= 0 ? informational[..metadataStart] : informational;
    }
}
