namespace AgentFlowCode.Web.Services.Graph;

/// <summary>
/// The camera math every canvas applies (ADR 0027): fit-to-graph, follow a
/// node, center-anchored zoom — all against a measured viewport (the
/// diagram's container rectangle, page coordinates). Pure statics over the
/// Z.Blazor.Diagrams camera (<c>Pan</c>/<c>Zoom</c> applied as
/// <c>translate(Pan) scale(Zoom)</c> on the canvas layers), so they are
/// unit-testable without Blazor or a browser. The pan/zoom itself is set
/// through the library's <c>Diagram.SetPan/SetZoom</c>; no transform is
/// ever written by hand.
/// </summary>
public static class CanvasCamera
{
    /// <summary>Fit margin around the graph (the library's default, ADR 0025 used 20).</summary>
    public const double FitMargin = 20;

    /// <summary>Zoom limits of our canvases (the diagram options use the same).</summary>
    public const double MinScale = 0.3;

    public const double MaxScale = 2.5;

    /// <summary>Wheel/button zoom step per notch (issue #13: delta-driven).</summary>
    public const double WheelStep = 1.15;

    /// <summary>Scale the follow camera centers the active node at (ADR 0025).</summary>
    public const double FollowScale = 1.0;

    /// <summary>Fallback viewport when no measurement exists (issue #13).</summary>
    public const double FallbackWidth = 960;

    public const double FallbackHeight = 540;

    /// <summary>
    /// The viewport to frame against: the measured size when there is one,
    /// otherwise the fallback (Fit/Follow then still work — issue #13).
    /// </summary>
    public static (double Width, double Height) Viewport(double measuredWidth, double measuredHeight) =>
        measuredWidth > 0 && measuredHeight > 0
            ? (measuredWidth, measuredHeight)
            : (FallbackWidth, FallbackHeight);

    /// <summary>
    /// The camera that fits a graph of <paramref name="graphWidth"/> ×
    /// <paramref name="graphHeight"/> into the viewport: smallest scale that
    /// shows everything, clamped to the zoom limits, never magnifying a
    /// small graph (ADR 0025).
    /// </summary>
    public static (double PanX, double PanY, double Zoom) Fit(
        double graphWidth,
        double graphHeight,
        double viewportWidth,
        double viewportHeight)
    {
        if (graphWidth <= 0 || graphHeight <= 0 || viewportWidth <= 0 || viewportHeight <= 0)
        {
            return (0, 0, 1);
        }

        var zoom = Math.Min(
            viewportWidth / (graphWidth + 2 * FitMargin),
            viewportHeight / (graphHeight + 2 * FitMargin));
        zoom = Math.Clamp(zoom, MinScale, MaxScale);
        zoom = Math.Min(zoom, 1.0);

        var panX = viewportWidth / 2 - graphWidth / 2 * zoom;
        var panY = viewportHeight / 2 - graphHeight / 2 * zoom;
        return (panX, panY, zoom);
    }

    /// <summary>
    /// The camera that centers the graph box
    /// (<paramref name="centerX"/>, <paramref name="centerY"/>) in the
    /// viewport at <paramref name="zoom"/> — the follow camera.
    /// </summary>
    public static (double PanX, double PanY, double Zoom) CenterOn(
        double centerX,
        double centerY,
        double viewportWidth,
        double viewportHeight,
        double zoom)
    {
        zoom = Math.Clamp(zoom, MinScale, MaxScale);
        return (
            viewportWidth / 2 - centerX * zoom,
            viewportHeight / 2 - centerY * zoom,
            zoom);
    }

    /// <summary>
    /// The camera after zooming by <paramref name="factor"/> around the
    /// viewport point (<paramref name="anchorX"/>, <paramref name="anchorY"/>):
    /// the content under the anchor stays under it. The clamp to the zoom
    /// limits is the library's (SetZoom).
    /// </summary>
    public static (double PanX, double PanY, double Zoom) ZoomAt(
        double panX,
        double panY,
        double zoom,
        double factor,
        double anchorX,
        double anchorY)
    {
        var next = Math.Clamp(zoom * factor, MinScale, MaxScale);
        if (Math.Abs(next - zoom) < 1e-9)
        {
            return (panX, panY, zoom);
        }

        var contentX = (anchorX - panX) / zoom;
        var contentY = (anchorY - panY) / zoom;
        return (anchorX - contentX * next, anchorY - contentY * next, next);
    }

    /// <summary>
    /// The camera after a wheel scroll of <paramref name="deltaY"/>: scroll
    /// down zooms out, the step compounds with the delta in notches
    /// (issue #13).
    /// </summary>
    public static (double PanX, double PanY, double Zoom) WheelZoom(
        double panX,
        double panY,
        double zoom,
        double deltaY,
        double anchorX,
        double anchorY)
    {
        var notches = deltaY / 100.0;
        if (notches == 0)
        {
            return (panX, panY, zoom);
        }

        return ZoomAt(panX, panY, zoom, Math.Pow(WheelStep, -notches), anchorX, anchorY);
    }
}