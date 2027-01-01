namespace AgentFlowCode.Web.Services.Graph;

/// <summary>
/// One claimed wheel event as reported by the JS module
/// (<c>js/canvas-claims-wheel.js</c>, ADR 0028): page coordinates, the raw
/// wheel delta and its mode (Blazor's DeltaMode: 0 pixels, 1 lines, 2 pages).
/// </summary>
public sealed record WheelClaim(
    double ClientX,
    double ClientY,
    double DeltaX,
    double DeltaY,
    int DeltaMode,
    bool CtrlKey);
