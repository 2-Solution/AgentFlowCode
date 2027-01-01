namespace AgentFlowCode.Web.Services;

/// <summary>
/// The pointer interaction of the flow canvases (issue #13): one state machine
/// shared by the run canvas and the editor canvas.
///
/// The regressions it fixes:
/// - dragging a node card panned the whole viewport instead (the viewport
///   handler started the pan no matter where the press landed);
/// - wheel zoom ignored the scroll delta and the wheel's real coordinates
///   (Blazor reports wheel offsetX/offsetY as −1, so the zoom always anchored
///   at the viewport center and felt jumpy);
/// - the active element showed no animation because the "is-active" marker was
///   tied to the run's current-node id instead of the node that is actually
///   running.
///
/// Pure state, fully unit-testable: the components feed it DOM-measured events
/// and read the resulting camera / node offsets.
/// </summary>
public sealed class CanvasPointerState
{
    /// <summary>
    /// Wheel step per standard notch (|deltaY| = 100): a clearly visible
    /// zoom per notch (issue #16 — 1.1 per notch felt static; 1.15 and 1.25
    /// are the agreed range, this sits in the middle).
    /// </summary>
    public const double WheelStep = 1.2;

    /// <summary>deltaMode "pixel" (DOM_DELTA_PIXEL, the normal case).</summary>
    public const int DeltaModePixels = 0;

    /// <summary>
    /// The deltaY of one standard notch for line (1) and page (2) mode —
    /// Chrome reports trackpad/pinch wheel events in lines, Firefox in pages;
    /// without normalization a line-mode notch (deltaY 3) would zoom almost
    /// nothing (issue #16: "wheel zoom feels static").
    /// </summary>
    public const double NotchDeltaYLine = 3;
    public const double NotchDeltaYPage = 100;

    /// <summary>
    /// Smallest |deltaY| still treated as a notch: trackpads emit fractional
    /// deltas; below this a notch rounds to nothing and the zoom would stall.
    /// </summary>
    public const double MinimumNotchDeltaY = 0.5;

    /// <summary>Clamp for a single event so a huge trackpad fling cannot jump the whole scale range.</summary>
    public const double MaxNotchesPerEvent = 6;

    /// <summary>
    /// A gesture moving farther than this (px) is a drag, not a click — the
    /// canvas suppresses the click then.
    /// </summary>
    public const double ClickSuppressThresholdPx = 4;

    private readonly Dictionary<string, (double Left, double Top)> _nodeOffsets = [];
    private readonly Dictionary<string, (double X, double Y)> _pressOrigins = [];
    private readonly Stack<string> _nodeDragStack = [];

    private FlowCamera _camera = FlowCamera.Identity;
    private string? _dragNodeId;
    private bool _panning;
    private double _pointerX;
    private double _pointerY;
    private double _pressScreenX;
    private double _pressScreenY;
    private bool _suppressNextClick;

    public FlowCamera Camera
    {
        get => _camera;
        set => _camera = value;
    }

    /// <summary>The node currently dragged, if any (blocks camera follow).</summary>
    public string? DraggingNodeId => _dragNodeId;

    /// <summary>
    /// True while any node card is pressed (a node drag is in progress, or a
    /// press whose click was suppressed). The viewport must not pan in that
    /// case even when the background also reports the move — Blazor bubbles
    /// mouse events up the DOM, and bUnit's synthetic events bubble too.
    /// </summary>
    public bool IsNodePressed => _dragNodeId is not null || _nodePressSuppressClick;

    private bool _nodePressSuppressClick;

    /// <summary>True while the viewport (background) is being panned.</summary>
    public bool IsPanning => _panning;

    /// <summary>True while any gesture (node drag or pan) is in progress.</summary>
    public bool IsGesture => _dragNodeId is not null || _panning;

    private bool _gestureWasDrag;

    /// <summary>
    /// True when the click right after a drag gesture should be suppressed
    /// (the pointer traveled far enough or held long enough to be a drag).
    /// Consumed by the caller when it handles the click.
    /// </summary>
    public bool ConsumeClickSuppression()
    {
        var suppress = _suppressNextClick;
        _suppressNextClick = false;
        _nodePressSuppressClick = false;
        return suppress;
    }

    /// <summary>Per-node layout offsets applied on top of the shared layout.</summary>
    public IReadOnlyDictionary<string, (double Left, double Top)> NodeOffsets => _nodeOffsets;

    /// <summary>
    /// The position of a node: the layout position plus the dragged offset
    /// (0 when the node was never moved).
    /// </summary>
    public (double Left, double Top) PositionOf(string nodeId, (int Left, int Top) layout)
    {
        var offset = _nodeOffsets.GetValueOrDefault(nodeId);
        return (layout.Left + offset.Left, layout.Top + offset.Top);
    }

    /// <summary>
    /// Starts a gesture on a node card: the press becomes a drag of THAT node.
    /// The viewport pan only starts on the background, never here.
    /// </summary>
    public void BeginNodeDrag(string nodeId, double screenX, double screenY)
    {
        if (!_nodeDragStack.Contains(nodeId))
        {
            _nodeDragStack.Push(nodeId);
        }

        _dragNodeId = nodeId;
        _panning = false;
        _gestureWasDrag = false;
        _pressScreenX = screenX;
        _pressScreenY = screenY;
        _pointerX = screenX;
        _pointerY = screenY;
        var offset = _nodeOffsets.GetValueOrDefault(nodeId);
        _pressOrigins[nodeId] = (offset.Left, offset.Top);
    }

    /// <summary>Starts a viewport pan (press landed on the background).</summary>
    public void BeginPan(double screenX, double screenY)
    {
        if (_nodeDragStack.Count > 0)
        {
            // A node card is pressed: the pan belongs to the node drag.
            return;
        }

        _dragNodeId = null;
        _panning = true;
        _gestureWasDrag = false;
        _pressScreenX = screenX;
        _pressScreenY = screenY;
        _pointerX = screenX;
        _pointerY = screenY;
    }

    /// <summary>
    /// Moves the active gesture: the dragged node's offset follows the cursor
    /// (screen delta divided by the camera scale — the content layer is scaled),
    /// a background press pans the camera.
    /// </summary>
    public void Move(double screenX, double screenY, double scale)
    {
        var dx = screenX - _pointerX;
        var dy = screenY - _pointerY;
        _pointerX = screenX;
        _pointerY = screenY;

        if (MovedFarEnough())
        {
            _gestureWasDrag = true;
        }

        if (_dragNodeId is { } nodeId)
        {
            var (originX, originY) = _pressOrigins[nodeId];
            var factor = scale > 0 ? scale : 1;
            _nodeOffsets[nodeId] = (originX + dx / factor, originY + dy / factor);
        }
        else if (_panning)
        {
            _camera = _camera.PanBy(dx, dy);
        }
    }

    /// <summary>Ends the gesture (pointer up/leave/cancel).</summary>
    public void End()
    {
        _suppressNextClick = _gestureWasDrag && MovedFarEnough();
        _nodePressSuppressClick = _suppressNextClick;
        while (_nodeDragStack.Count > 0 && _nodeDragStack.Peek() != _dragNodeId)
        {
            _nodeDragStack.Pop();
        }

        _dragNodeId = null;
        _panning = false;
    }

    /// <summary>
    /// Wheel zoom: the scroll delta drives the step (one standard notch →
    /// WheelStep; scrolling up (negative deltaY) zooms in; cursor point
    /// (viewport coordinates). The delta mode is normalized first
    /// (<see cref="NormalizeDeltaY"/>), so line- and page-mode wheels
    /// (trackpads in Chrome, trackpads in Firefox) zoom like pixel wheels.
    /// </summary>
    public FlowCamera ZoomAt(double deltaY, double anchorX, double anchorY, int deltaMode = DeltaModePixels)
    {
        var normalized = NormalizeDeltaY(deltaY, deltaMode);
        var notches = NotchesFromDelta(normalized);
        return ZoomByNotches(notches, anchorX, anchorY);
    }

    /// <summary>
    /// Converts a wheel delta to notches (|deltaY| = 100 → one notch),
    /// rounded to the nearest <see cref="MinimumNotchDeltaY"/> and clamped
    /// per event. Zero for deltas too small to be one.
    /// </summary>
    public static double NotchesFromDelta(double normalizedDeltaY)
    {
        var notches = normalizedDeltaY / 100.0;
        if (notches == 0)
        {
            return 0;
        }

        var rounded = Math.Round(notches / MinimumNotchDeltaY) * MinimumNotchDeltaY;
        return Math.Clamp(rounded, -MaxNotchesPerEvent, MaxNotchesPerEvent);
    }

    /// <summary>
    /// Normalizes a wheel delta to pixel mode: one line (deltaMode 1) is
    /// <see cref="NotchDeltaYLine"/> and one page (deltaMode 2) is
    /// <see cref="NotchDeltaYPage"/> pixel units. Page mode is deliberately
    /// modest: a trackpad page flick must not jump the camera by a whole
    /// notch scale.
    /// </summary>
    public static double NormalizeDeltaY(double deltaY, int deltaMode)
    {
        if (deltaMode == 1)
        {
            return deltaY * NotchDeltaYLine;
        }

        if (deltaMode == 2)
        {
            return deltaY * NotchDeltaYPage;
        }

        return deltaY;
    }

    /// <summary>Zoom by an explicit notch count (scroll down zooms out).</summary>
    public FlowCamera ZoomByNotches(double notches, double anchorX, double anchorY)
    {
        if (notches == 0)
        {
            return _camera;
        }

        // Scroll down (positive deltaY) zooms out: the step is inverted.
        var factor = Math.Pow(WheelStep, -notches);
        var next = Math.Clamp(_camera.Scale * factor, FlowCamera.MinScale, FlowCamera.MaxScale);
        if (Math.Abs(next - _camera.Scale) < double.Epsilon)
        {
            return _camera;
        }

        // Keep the content point under the anchor fixed while the scale changes.
        var contentX = (anchorX - _camera.X) / _camera.Scale;
        var contentY = (anchorY - _camera.Y) / _camera.Scale;
        _camera = new FlowCamera(next, anchorX - contentX * next, anchorY - contentY * next);
        return _camera;
    }

    /// <summary>
    /// Wheel/pinch zoom at a viewport point, computed from the CURRENT camera
    /// (<see cref="Camera"/>) instead of a camera the caller synced earlier
    /// (issue #16: a stale camera anchored the zoom on the wrong content
    /// point). Returns false when the camera did not move.
    /// </summary>
    public bool ZoomViewportAt(double notches, double anchorX, double anchorY)
    {
        if (notches == 0)
        {
            return false;
        }

        var before = _camera;
        // Content point under the anchor with the current camera; the new
        // camera keeps it under the anchor.
        var after = before.ZoomAbout(before, Math.Pow(WheelStep, -notches), (anchorX - before.X) / before.Scale, (anchorY - before.Y) / before.Scale, anchorX, anchorY);
        if (after == before)
        {
            return false;
        }

        _camera = after;
        return true;
    }

    /// <summary>Drops a node's offset (Reset layout).</summary>
    public void ResetNode(string nodeId) => _nodeOffsets.Remove(nodeId);

    /// <summary>Drops all node offsets (Reset layout).</summary>
    public void ResetLayout() => _nodeOffsets.Clear();

    public bool HasMovedNodes => _nodeOffsets.Count > 0;

    private bool MovedFarEnough() =>
        Math.Abs(_pointerX - _pressScreenX) > ClickSuppressThresholdPx
        || Math.Abs(_pointerY - _pressScreenY) > ClickSuppressThresholdPx;
}