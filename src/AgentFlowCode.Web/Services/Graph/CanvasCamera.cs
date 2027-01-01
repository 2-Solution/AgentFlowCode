using Blazor.Diagrams.Core.Geometry;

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
    /// <summary>Zoom limits of our canvases (the diagram options use the same).</summary>
    public const double MinScale = 0.1;

    public const double MaxScale = 2.5;

    /// <summary>Button/keyboard zoom step per press (issue #31; 1.2 in ADR 0028 was too little).</summary>
    public const double WheelStep = 1.4;

    /// <summary>
    /// Zoom every workflow opens with in the editor, whether or not all of it
    /// is visible (issue #31): the text is easy to read and several steps fit.
    /// </summary>
    public const double StandardScale = 0.9;

    /// <summary>Room before the first step, where its loop line runs.</summary>
    public const double StandardPadding = 48;

    /// <summary>A zoom to selected steps never magnifies further than this.</summary>
    public const double MaxSelectionScale = 1.6;

    /// <summary>
    /// Wheel zoom step per 100 px of normalized wheel delta (ADR 0028): one
    /// mouse-wheel notch (Chrome 100 px, Chrome trackpad line-mode 3 lines x
    /// 33 px, Firefox page-mode 1 page) is exactly one step.
    /// </summary>
    public const double WheelStepPer100Px = 1.1;

    /// <summary>One wheel event never applies more notches than this (fling clamp, ADR 0028).</summary>
    public const int MaxWheelNotchesPerEvent = 6;

    /// <summary>Doublings of the scale per px of a pinch (d3-zoom: 0.002 x 10).</summary>
    public const double PinchRate = 0.02;

    /// <summary>One event never zooms further than this; ctrl + mouse wheel sends 100 px at once.</summary>
    public const double MaxPinchDoublings = 0.5;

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

    /// <summary>Space kept between a framed card and the edge of the viewport.</summary>
    public const double SpotlightPadding = 24;

    /// <summary>A framed group never shrinks below this; it then shows from its top edge.</summary>
    public const double MinSpotlightScale = 0.75;

    /// <summary>
    /// The camera that shows the whole graph with a margin of 15 %, never
    /// magnified, clamped to the zoom limits.
    /// </summary>
    public static (double PanX, double PanY, double Zoom) FitAll(Rectangle all, double viewportWidth, double viewportHeight, double maxScale = FollowScale)
    {
        if (all.Width <= 0 || all.Height <= 0 || viewportWidth <= 0 || viewportHeight <= 0)
        {
            return (0, 0, 1);
        }

        var zoom = Math.Min(viewportWidth / (all.Width * 1.15), viewportHeight / (all.Height * 1.15));
        zoom = Math.Clamp(zoom, MinScale, maxScale);
        return CenterOn(all.Left + (all.Width / 2), all.Top + (all.Height / 2), viewportWidth, viewportHeight, zoom);
    }

    /// <summary>
    /// The camera at <see cref="StandardScale"/>: a graph that fits is
    /// centered, a larger one shows from its first step.
    /// </summary>
    public static (double PanX, double PanY, double Zoom) Standard(Rectangle all, double viewportWidth, double viewportHeight)
    {
        return (Axis(all.Left, all.Width, viewportWidth), Axis(all.Top, all.Height, viewportHeight), StandardScale);

        static double Axis(double start, double length, double viewport) =>
            Math.Max(StandardPadding, (viewport - (length * StandardScale)) / 2) - (start * StandardScale);
    }

    /// <summary>
    /// The camera that frames the cards needing attention at reading size:
    /// centered, but never panned past the ends of the graph, so the first
    /// and last steps sit against their edge.
    /// </summary>
    public static (double PanX, double PanY, double Zoom) Spotlight(
        Rectangle all, Rectangle group, double viewportWidth, double viewportHeight)
    {
        const double Pad = SpotlightPadding;
        var zoom = Math.Clamp(
            Math.Min(FollowScale, Math.Min((viewportWidth - (2 * Pad)) / group.Width, (viewportHeight - (2 * Pad)) / group.Height)),
            MinSpotlightScale,
            MaxScale);
        var fitsHeight = (group.Height * zoom) + (2 * Pad) <= viewportHeight;
        var panX = Axis(all.Left, all.Width, (viewportWidth / 2) - ((group.Left + (group.Width / 2)) * zoom), viewportWidth);
        var panY = Axis(all.Top, all.Height,
            fitsHeight ? (viewportHeight / 2) - ((group.Top + (group.Height / 2)) * zoom) : Pad - (group.Top * zoom), viewportHeight);
        return (panX, panY, zoom);

        double Axis(double start, double length, double wanted, double viewport) =>
            (length * zoom) + (2 * Pad) <= viewport
                ? ((viewport - (length * zoom)) / 2) - (start * zoom)
                : Math.Clamp(wanted, viewport - Pad - ((start + length) * zoom), Pad - (start * zoom));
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
    /// Maps a raw wheel delta to normalized pixel units (issue #16 / ADR
    /// 0028): Chrome trackpads report line mode (deltaMode 1, ~3 px per
    /// line) and Firefox page mode (deltaMode 2, ~100 px per page); without
    /// normalization both feel frozen.
    /// </summary>
    public static double NormalizeDeltaY(double deltaY, int deltaMode) => deltaMode switch
    {
        1 => deltaY * 33,
        2 => deltaY * 100,
        _ => deltaY,
    };

    /// <summary>
    /// The zoom factor for a normalized wheel delta: proportional, so the
    /// many small events of a touchpad add up to the same zoom as one big one
    /// (issue #19). Scroll down (positive delta) zooms out. A pinch arrives as
    /// a wheel event with the ctrl key and a few px per event; it zooms at the
    /// rate of d3-zoom, which AgentFlow's canvas uses.
    /// </summary>
    public static double WheelZoomFactor(double deltaY, bool pinch = false) => pinch
        ? Math.Pow(2, Math.Clamp(-deltaY * PinchRate, -MaxPinchDoublings, MaxPinchDoublings))
        : Math.Pow(WheelStepPer100Px, Math.Clamp(-deltaY / 100, -MaxWheelNotchesPerEvent, MaxWheelNotchesPerEvent));

    /// <summary>
    /// The camera after a wheel scroll of normalized <paramref name="deltaY"/>
    /// around (<paramref name="anchorX"/>, <paramref name="anchorY"/>): the
    /// anchor stays under the cursor, the step follows the delta (ADR 0028).
    /// </summary>
    public static (double PanX, double PanY, double Zoom) WheelZoom(
        double panX,
        double panY,
        double zoom,
        double deltaY,
        double anchorX,
        double anchorY) =>
        ZoomAt(panX, panY, zoom, WheelZoomFactor(deltaY), anchorX, anchorY);
}