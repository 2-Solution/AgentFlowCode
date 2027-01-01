namespace AgentFlowCode.Web.Services.Graph;

using System.Globalization;
using SvgPathProperties;

/// <summary>
/// Geometry string helpers and the routed-path result of
/// <see cref="WorkflowPathGenerator.Geometry"/> (ADR 0027).
/// </summary>
public static class CanvasGeometry
{
    /// <summary>Formatted double (invariant) for geometry strings.</summary>
    public static string Format(double value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>The routed path plus the arrow marker rotation.</summary>
    /// <param name="Path">The SVG path.</param>
    /// <param name="TargetMarkerAngle">Rotation of the target arrow, or null without marker.</param>
    public readonly record struct PathGeometry(SvgPath Path, double? TargetMarkerAngle);
}
