using System.Globalization;

namespace AgentFlowCode.Web.Services;

/// <summary>
/// The canvas camera (ADR 0025): a pure value describing the CSS transform
/// applied to the graph content inside a viewport — translate then scale,
/// exactly the <c>transform</c> string the canvas element carries.
///
/// All geometry is unitless canvas pixels; the caller supplies the viewport
/// size (measured once in the browser and kept in state). Keeping the math
/// here makes fit/follow/zoom unit-testable without a browser.
/// </summary>
/// <param name="Scale">Uniform zoom factor applied to the content.</param>
/// <param name="X">Horizontal translation of the content origin, viewport pixels.</param>
/// <param name="Y">Vertical translation of the content origin, viewport pixels.</param>
public sealed record FlowCamera(double Scale, double X, double Y)
{
    public const double MinScale = 0.3;
    public const double MaxScale = 2.5;

    /// <summary>Scale used when the camera follows the active node.</summary>
    public const double FollowScale = 1.0;

    public static FlowCamera Identity { get; } = new(1, 0, 0);

    /// <summary>
    /// Margin (viewport pixels) kept around the content when fitting, so the
    /// framed graph never touches the viewport edge or the view controls.
    /// </summary>
    public const int FitPaddingPx = 24;

    /// <summary>
    /// Frames the whole content in the viewport: largest scale that fits
    /// (inside <see cref="FitPaddingPx"/> of every edge), capped at 1 (never
    /// magnifies a small graph), centered in both axes. Non-positive
    /// dimensions fall back to the identity transform.
    /// </summary>
    public static FlowCamera Fit(double viewportWidth, double viewportHeight, double contentWidth, double contentHeight)
    {
        if (viewportWidth <= 0 || viewportHeight <= 0 || contentWidth <= 0 || contentHeight <= 0)
        {
            return Identity;
        }

        var usableWidth = Math.Max(viewportWidth - 2 * FitPaddingPx, 1);
        var usableHeight = Math.Max(viewportHeight - 2 * FitPaddingPx, 1);
        var scale = Math.Min(Math.Min(usableWidth / contentWidth, usableHeight / contentHeight), 1.0);
        scale = Math.Clamp(scale, MinScale, MaxScale);
        var x = (viewportWidth - contentWidth * scale) / 2;
        var y = (viewportHeight - contentHeight * scale) / 2;
        return new FlowCamera(scale, x, y);
    }

    /// <summary>
    /// Scales around a viewport point (the cursor, or the viewport center):
    /// the content point under <c>(vpX, vpY)</c> stays put while the scale
    /// changes by <c>factor</c>.
    /// </summary>
    public FlowCamera ZoomBy(double factor, double vpX, double vpY)
        => ZoomAbout(this, factor, (vpX - X) / Scale, (vpY - Y) / Scale, vpX, vpY);

    /// <summary>
    /// Scales around a content point (issue #16): the content point under
    /// <c>(contentX, contentY)</c> stays under <c>(vpX, vpY)</c> while the
    /// scale changes by <c>factor</c>. Used for the wheel/pinch zoom, where
    /// the anchor is measured from the CURRENT camera (client coordinates),
    /// not from the camera that produced the rendered frame — zooming twice
    /// before a render still anchors exactly on the cursor.
    /// </summary>
    public FlowCamera ZoomAbout(FlowCamera current, double factor, double contentX, double contentY, double vpX, double vpY)
    {
        var next = Math.Clamp(current.Scale * factor, MinScale, MaxScale);
        if (Math.Abs(next - current.Scale) < double.Epsilon)
        {
            return current;
        }

        return new FlowCamera(next, vpX - contentX * next, vpY - contentY * next);
    }

    /// <summary>Translates the content by a viewport-pixel delta (drag to pan).</summary>
    public FlowCamera PanBy(double dx, double dy) => new(Scale, X + dx, Y + dy);

    /// <summary>
    /// Centers the content point <c>(contentX, contentY)</c> — e.g. the
    /// active node's middle — in the viewport at the given scale.
    /// </summary>
    public static FlowCamera CenterOn(double contentX, double contentY, double viewportWidth, double viewportHeight, double scale)
    {
        scale = Math.Clamp(scale, MinScale, MaxScale);
        if (viewportWidth <= 0 || viewportHeight <= 0)
        {
            return Identity;
        }

        return new FlowCamera(
            scale,
            viewportWidth / 2 - contentX * scale,
            viewportHeight / 2 - contentY * scale);
    }

    /// <summary>
    /// The CSS <c>transform</c> value for the content element. Invariant
    /// culture and rounded to whole thousandths so the string is stable and
    /// culture-proof (the value ends up in an inline style attribute).
    /// </summary>
    public string TransformStyle
    {
        get
        {
            var x = Math.Round(X, 3).ToString(CultureInfo.InvariantCulture);
            var y = Math.Round(Y, 3).ToString(CultureInfo.InvariantCulture);
            var scale = Math.Round(Scale, 3).ToString(CultureInfo.InvariantCulture);
            return $"transform: translate({x}px, {y}px) scale({scale});";
        }
    }
}