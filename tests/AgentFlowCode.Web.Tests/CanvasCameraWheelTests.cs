namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Web.Services.Graph;
using Shouldly;
using Xunit;

/// <summary>
/// Wheel-delta normalization and step (issue #16, ADR 0028): trackpad
/// line-mode and page-mode deltas become pixel units, one step per 100 px
/// on a 0.5-step grid with the fling clamp, and the zoom stays anchored at
/// the cursor.
/// </summary>
public sealed class CanvasCameraWheelTests
{
    [Fact]
    public void NormalizeDeltaY_MapsLineAndPageModesToPixels()
    {
        CanvasCamera.NormalizeDeltaY(100, 0).ShouldBe(100); // pixel mode
        CanvasCamera.NormalizeDeltaY(3, 1).ShouldBe(99, 0.001); // Chrome trackpad line mode
        CanvasCamera.NormalizeDeltaY(-2, 1).ShouldBe(-66, 0.001);
        CanvasCamera.NormalizeDeltaY(1, 2).ShouldBe(100); // Firefox page mode
    }

    [Fact]
    public void WheelZoomFactor_OneStepPerHundredPixels_OnAHalfStepGrid()
    {
        CanvasCamera.WheelZoomFactor(0).ShouldBe(1);
        CanvasCamera.WheelZoomFactor(20).ShouldBe(1); // below half a step: ignored
        CanvasCamera.WheelZoomFactor(50).ShouldBe(1 / Math.Sqrt(CanvasCamera.WheelStepPer100Px), 0.0001);
        CanvasCamera.WheelZoomFactor(100).ShouldBe(1 / CanvasCamera.WheelStepPer100Px, 0.0001); // one notch out
        CanvasCamera.WheelZoomFactor(-100).ShouldBe(CanvasCamera.WheelStepPer100Px, 0.0001); // one notch in
        CanvasCamera.WheelZoomFactor(230).ShouldBe(1 / Math.Pow(CanvasCamera.WheelStepPer100Px, 2.5), 0.0001); // rounds to 2.5 notches
    }

    [Fact]
    public void WheelZoomFactor_FlingIsClampedToThePerEventMaximum()
    {
        var fling = CanvasCamera.WheelZoomFactor(10_000);
        fling.ShouldBe(Math.Pow(CanvasCamera.WheelStepPer100Px, -CanvasCamera.MaxWheelNotchesPerEvent), 0.0001); // 6 notches out
    }

    [Fact]
    public void WheelZoom_KeepsTheAnchorUnderTheCursor()
    {
        var (panX, panY, zoom) = CanvasCamera.WheelZoom(10, -20, 1.0, 100, 300, 200);

        zoom.ShouldBeLessThan(1.0);
        // The content point under the anchor before and after is the same.
        var beforeX = (300 - 10) / 1.0;
        var beforeY = (200 - (-20)) / 1.0;
        (panX + beforeX * zoom).ShouldBe(300, 0.01);
        (panY + beforeY * zoom).ShouldBe(200, 0.01);
    }

    [Fact]
    public void WheelZoom_StaysWithinTheZoomLimits()
    {
        var (_, _, zoom) = CanvasCamera.WheelZoom(0, 0, CanvasCamera.MinScale, 10_000, 100, 100);
        zoom.ShouldBe(CanvasCamera.MinScale);

        (_, _, zoom) = CanvasCamera.WheelZoom(0, 0, CanvasCamera.MaxScale, -10_000, 100, 100);
        zoom.ShouldBe(CanvasCamera.MaxScale);
    }
}