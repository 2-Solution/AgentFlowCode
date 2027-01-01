namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Web.Services;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for the shared canvas camera session (issue #16): the viewport
/// measurement (with the 960x540 fallback), the wheel zoom anchor, and the
/// guarantee that Fit/Follow always move the camera.
/// </summary>
public sealed class CanvasCameraControllerTests
{
    [Fact]
    public void WithoutMeasurement_TheFallbackViewportIsUsed()
    {
        var controller = new CanvasCameraController();

        controller.IsMeasured.ShouldBeFalse();
        controller.ViewportWidth.ShouldBe(CanvasCameraController.FallbackViewportWidth);
        controller.ViewportHeight.ShouldBe(CanvasCameraController.FallbackViewportHeight);
    }

    [Fact]
    public void Measurement_IsAcceptedOnce_ThenOnlyOnChange()
    {
        var controller = new CanvasCameraController();

        controller.UpdateViewport(1000, 500).ShouldBeTrue();
        controller.IsMeasured.ShouldBeTrue();
        controller.ViewportWidth.ShouldBe(1000);

        // Same size (sub-pixel jitter) and invalid sizes are ignored.
        controller.UpdateViewport(1000.2, 500).ShouldBeFalse();
        controller.UpdateViewport(0, 500).ShouldBeFalse();
        controller.UpdateViewport(-5, -5).ShouldBeFalse();
        controller.ViewportWidth.ShouldBe(1000);
    }

    [Fact]
    public void Fit_AlwaysFramesEvenWithoutMeasurement()
    {
        var controller = new CanvasCameraController();

        controller.FitTo(2000, 400).ShouldBeTrue();

        var camera = controller.Camera;
        camera.Scale.ShouldBeLessThan(1);
        // Centered in the fallback viewport (960x540).
        camera.X.ShouldBe((960 - 2000 * camera.Scale) / 2, 0.01);
        camera.Y.ShouldBe((540 - 400 * camera.Scale) / 2, 0.01);
    }

    [Fact]
    public void Fit_WithoutContent_DoesNothing()
    {
        var controller = new CanvasCameraController();
        controller.Camera.ShouldBe(FlowCamera.Identity);

        controller.FitTo(0, 0).ShouldBeFalse();
        controller.Camera.ShouldBe(FlowCamera.Identity);
    }

    [Fact]
    public void CenterOn_AlwaysMovesTheCamera_EvenWithoutMeasurement()
    {
        var controller = new CanvasCameraController();

        // Content point (490, 40) at scale 1 in the 960-wide fallback.
        controller.CenterOn(490, 40);

        var camera = controller.Camera;
        camera.Scale.ShouldBe(FlowCamera.FollowScale);
        camera.X.ShouldBe(960 / 2 - 490, 0.01);
        camera.Y.ShouldBe(540 / 2 - 40, 0.01);
    }

    [Fact]
    public void ZoomAt_AnchorsAtTheViewportPoint()
    {
        var controller = new CanvasCameraController();
        var before = controller.Camera;

        controller.ZoomAt(-100, 300, 200).ShouldBeTrue();

        var after = controller.Camera;
        after.Scale.ShouldBe(CanvasPointerState.WheelStep, 0.0001);
        var contentX = (300 - before.X) / before.Scale;
        var contentY = (200 - before.Y) / before.Scale;
        (contentX * after.Scale + after.X).ShouldBe(300, 0.01);
        (contentY * after.Scale + after.Y).ShouldBe(200, 0.01);
    }

    [Fact]
    public void ZoomAt_LineModeDelta_ZoomsLikeAPixelNotch()
    {
        var controller = new CanvasCameraController();

        // 100 lines × 3 px = 300 px = 3 notches (rounded to the 0.5 grid).
        controller.ZoomAt(100, 400, 300, deltaMode: 1).ShouldBeTrue();
        controller.Camera.Scale.ShouldBe(Math.Pow(1 / CanvasPointerState.WheelStep, 3), 0.0001);
    }

    [Fact]
    public void ZoomAt_TinyDelta_DoesNotMove()
    {
        var controller = new CanvasCameraController();

        controller.ZoomAt(5, 400, 300).ShouldBeFalse();
        controller.Camera.ShouldBe(FlowCamera.Identity);
    }

    [Fact]
    public void ZoomAt_ClampsAtTheScaleBounds()
    {
        var controller = new CanvasCameraController();

        for (var i = 0; i < 100; i++)
        {
            controller.ZoomAt(-100, 100, 100);
        }

        controller.Camera.Scale.ShouldBe(FlowCamera.MaxScale);
        controller.ZoomAt(-100, 100, 100).ShouldBeFalse();
    }

    [Fact]
    public void ZoomByButton_ZoomsAroundTheViewportCenter()
    {
        var controller = new CanvasCameraController();

        controller.ZoomByButton(zoomIn: true);
        controller.Camera.Scale.ShouldBe(CanvasPointerState.WheelStep, 0.0001);
        // Center stays fixed: (480, 270) in the fallback viewport.
        controller.Camera.X.ShouldBe(480 - 480 * CanvasPointerState.WheelStep, 0.01);

        controller.ZoomByButton(zoomIn: false);
        controller.Camera.Scale.ShouldBe(1, 0.0001);
        controller.Camera.X.ShouldBe(0, 0.01);
    }

    [Fact]
    public void PanBy_MovesTheCameraOnly()
    {
        var controller = new CanvasCameraController();

        controller.PanBy(10, -20);

        controller.Camera.ShouldBe(new FlowCamera(1, 10, -20));
    }

    [Fact]
    public void Pointer_IsTheSharedStateMachine()
    {
        var controller = new CanvasCameraController();

        controller.Pointer.ShouldNotBeNull();
        controller.Pointer.IsGesture.ShouldBeFalse();
    }
}