namespace AgentFlowCode.Web.Services;

/// <summary>
/// The canvas camera session (issue #16): the camera state plus the
/// measurement/zoom/fit/follow operations shared by the run canvas
/// (<c>RunGraph</c>) and the editor canvas (<c>WorkflowCanvas</c>).
///
/// Why this exists: the two canvases each carried their own copy of the
/// camera logic, and the copies drifted (the wheel anchor read a stale
/// camera, Fit waited for a measurement that never came, Follow silently
/// did nothing without one). One controller keeps both canvases identical
/// and makes the interaction unit-testable without a browser.
///
/// The controller never knows the content size; <see cref="FitTo"/> and
/// <see cref="CenterOn"/> take it from the caller. Pure state — the
/// components translate DOM/JS events into its calls and render
/// <see cref="Camera"/>.
/// </summary>
public sealed class CanvasCameraController
{
    /// <summary>
    /// Viewport size assumed when the browser measurement never arrives
    /// (no JavaScript, or the module has not reported yet): Fit/Follow and
    /// the wheel anchor still have a viewport to work with instead of doing
    /// nothing (issue #13 fallback, issue #16: Follow now always frames).
    /// </summary>
    public const double FallbackViewportWidth = 960;
    public const double FallbackViewportHeight = 540;

    private readonly CanvasPointerState _pointer = new();

    private FlowCamera _camera = FlowCamera.Identity;
    private double _viewportWidth;
    private double _viewportHeight;
    private bool _measured;

    /// <summary>The camera rendered on the content element.</summary>
    public FlowCamera Camera
    {
        get => _camera;
        set => _camera = value;
    }

    /// <summary>The pointer state machine (node drags, pan, click suppression).</summary>
    public CanvasPointerState Pointer => _pointer;

    /// <summary>True once the browser reported a real viewport size.</summary>
    public bool IsMeasured => _measured;

    /// <summary>The effective viewport width (measured, else the fallback).</summary>
    public double ViewportWidth => _viewportWidth > 0 ? _viewportWidth : FallbackViewportWidth;

    /// <summary>The effective viewport height (measured, else the fallback).</summary>
    public double ViewportHeight => _viewportHeight > 0 ? _viewportHeight : FallbackViewportHeight;

    /// <summary>
    /// Records a viewport measurement from the browser. Returns false when
    /// the size is invalid or effectively unchanged (no re-render needed).
    /// </summary>
    public bool UpdateViewport(double width, double height)
    {
        if (width <= 0 || height <= 0
            || (_measured && Math.Abs(width - _viewportWidth) < 0.5 && Math.Abs(height - _viewportHeight) < 0.5))
        {
            return false;
        }

        _viewportWidth = width;
        _viewportHeight = height;
        _measured = true;
        return true;
    }

    /// <summary>
    /// Wheel/pinch zoom at a viewport point (client coordinates, measured
    /// against the CURRENT camera so consecutive events anchor correctly
    /// even before a render). Returns false when the camera did not move
    /// (degenerate delta or the scale bounds).
    /// </summary>
    public bool ZoomAt(double deltaOrNotchesY, double viewportX, double viewportY, int deltaMode = CanvasPointerState.DeltaModePixels, bool isNotches = false)
    {
        var notches = isNotches
            ? deltaOrNotchesY
            : CanvasPointerState.NotchesFromDelta(CanvasPointerState.NormalizeDeltaY(deltaOrNotchesY, deltaMode));
        if (notches == 0)
        {
            return false;
        }

        var moved = _pointer.ZoomViewportAt(notches, viewportX, viewportY);
        if (moved)
        {
            _camera = _pointer.Camera;
        }

        return moved;
    }

    /// <summary>Zoom by the buttons/keys: one wheel step around the viewport center.</summary>
    public void ZoomByButton(bool zoomIn)
    {
        var before = _camera;
        var factor = Math.Pow(CanvasPointerState.WheelStep, zoomIn ? 1 : -1);
        var contentX = (ViewportWidth / 2 - before.X) / before.Scale;
        var contentY = (ViewportHeight / 2 - before.Y) / before.Scale;
        var zoomed = before.ZoomAbout(before, factor, contentX, contentY, ViewportWidth / 2, ViewportHeight / 2);
        if (zoomed != before)
        {
            _camera = zoomed;
        }
    }

    /// <summary>
    /// Fits the whole content into the viewport (fallback size when nothing
    /// was measured). Returns false when there is no content.
    /// </summary>
    public bool FitTo(double contentWidth, double contentHeight)
    {
        if (contentWidth <= 0 || contentHeight <= 0)
        {
            return false;
        }

        _camera = FlowCamera.Fit(ViewportWidth, ViewportHeight, contentWidth, contentHeight);
        return true;
    }

    /// <summary>
    /// Centers the content point (content coordinates, e.g. the active
    /// node's middle) in the viewport (fallback size when nothing was
    /// measured). Always moves the camera — pressing Follow is never a
    /// no-op.
    /// </summary>
    public void CenterOn(double contentX, double contentY, double scale = FlowCamera.FollowScale)
        => _camera = FlowCamera.CenterOn(contentX, contentY, ViewportWidth, ViewportHeight, scale);

    /// <summary>Pans by a viewport-pixel delta (drag the background).</summary>
    public void PanBy(double dx, double dy) => _camera = _camera.PanBy(dx, dy);
}