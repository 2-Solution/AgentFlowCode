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
    /// <summary>Wheel step per standard notch: gentler than the old 1.15.</summary>
    public const double WheelStep = 1.1;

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
    /// Wheel zoom: the scroll delta drives the step (one standard notch ≈
    /// 100 deltaY → WheelStep; scrolling up (negative deltaY) zooms in;
    /// cursor point (viewport coordinates).
    /// </summary>
    public FlowCamera ZoomAt(double deltaY, double anchorX, double anchorY)
    {
        var notches = deltaY / 100.0;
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

    /// <summary>Drops a node's offset (Reset layout).</summary>
    public void ResetNode(string nodeId) => _nodeOffsets.Remove(nodeId);

    /// <summary>Drops all node offsets (Reset layout).</summary>
    public void ResetLayout() => _nodeOffsets.Clear();

    public bool HasMovedNodes => _nodeOffsets.Count > 0;

    private bool MovedFarEnough() =>
        Math.Abs(_pointerX - _pressScreenX) > ClickSuppressThresholdPx
        || Math.Abs(_pointerY - _pressScreenY) > ClickSuppressThresholdPx;
}