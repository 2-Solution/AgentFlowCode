namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Web.Services;
using Shouldly;
using Xunit;

/// <summary>
/// Unit tests for the shared canvas pointer state (issue #13): per-node drag
/// offsets, viewport pan on the background only, click suppression after a
/// drag, and wheel zoom driven by the scroll delta and anchored at a point.
/// </summary>
public sealed class CanvasPointerStateTests
{
    [Fact]
    public void NodeDrag_UpdatesOnlyThatNodesOffset()
    {
        var state = new CanvasPointerState();
        state.BeginNodeDrag("a", 100, 100);
        state.Move(140, 130, scale: 1);
        state.End();

        state.PositionOf("a", (20, 20)).ShouldBe((60d, 50d));
        state.PositionOf("b", (300, 20)).ShouldBe((300d, 20d));
        state.HasMovedNodes.ShouldBeTrue();
    }

    [Fact]
    public void NodeDrag_DividesTheScreenDeltaByTheCameraScale()
    {
        var state = new CanvasPointerState();
        state.BeginNodeDrag("a", 100, 100);
        state.Move(140, 130, scale: 2);
        state.End();

        // Screen delta (40, 30) at scale 2 → content delta (20, 15).
        state.PositionOf("a", (20, 20)).ShouldBe((40d, 35d));
    }

    [Fact]
    public void NodeDrag_StacksOntoThePreviousOffset()
    {
        var state = new CanvasPointerState();
        state.BeginNodeDrag("a", 100, 100);
        state.Move(140, 130, scale: 1);
        state.End();
        state.BeginNodeDrag("a", 200, 200);
        state.Move(210, 210, scale: 1);
        state.End();

        state.PositionOf("a", (20, 20)).ShouldBe((70d, 60d));
    }

    [Fact]
    public void BackgroundPan_MovesTheCameraNotTheNodes()
    {
        var state = new CanvasPointerState { Camera = new FlowCamera(1, 0, 0) };
        state.BeginPan(300, 200);
        state.Move(350, 240, scale: 1);
        state.End();

        state.Camera.X.ShouldBe(50);
        state.Camera.Y.ShouldBe(40);
        state.HasMovedNodes.ShouldBeFalse();
    }

    [Fact]
    public void NodePress_BlocksThePanEvenWhenTheMoveBubbles()
    {
        // A press on a node card must never pan, even when the background
        // also receives the move (DOM bubbling).
        var state = new CanvasPointerState { Camera = new FlowCamera(1, 0, 0) };
        state.BeginNodeDrag("a", 100, 100);
        state.BeginPan(100, 100); // bubbled surface press: ignored
        state.IsPanning.ShouldBeFalse();
        state.Move(140, 130, scale: 1);
        state.End();

        state.Camera.ShouldBe(new FlowCamera(1, 0, 0));
        state.PositionOf("a", (20, 20)).ShouldBe((60d, 50d));
    }

    [Fact]
    public void DragFartherThanTheThreshold_SuppressesTheNextClick()
    {
        var state = new CanvasPointerState();
        state.BeginNodeDrag("a", 100, 100);
        state.Move(102, 101, scale: 1); // below threshold
        state.Move(140, 130, scale: 1); // drag
        state.End();

        state.ConsumeClickSuppression().ShouldBeTrue();
        state.ConsumeClickSuppression().ShouldBeFalse();
    }

    [Fact]
    public void TapBelowTheThreshold_DoesNotSuppressTheClick()
    {
        var state = new CanvasPointerState();
        state.BeginNodeDrag("a", 100, 100);
        state.Move(101, 101, scale: 1);
        state.End();

        state.ConsumeClickSuppression().ShouldBeFalse();
    }

    [Fact]
    public void ResetLayout_ClearsEveryOffset()
    {
        var state = new CanvasPointerState();
        state.BeginNodeDrag("a", 100, 100);
        state.Move(140, 130, scale: 1);
        state.End();
        state.BeginNodeDrag("b", 300, 300);
        state.Move(320, 310, scale: 1);
        state.End();

        state.ResetLayout();

        state.HasMovedNodes.ShouldBeFalse();
        state.PositionOf("a", (20, 20)).ShouldBe((20d, 20d));
        state.PositionOf("b", (300, 20)).ShouldBe((300d, 20d));
    }

    [Fact]
    public void WheelZoom_ScrollDownZoomsOutOneNotchPerHundred()
    {
        var state = new CanvasPointerState { Camera = new FlowCamera(1, 0, 0) };

        var camera = state.ZoomAt(100, anchorX: 400, anchorY: 300);

        camera.Scale.ShouldBeLessThan(1);
        camera.Scale.ShouldBeGreaterThan(0.8);
        camera.Scale.ShouldBe(1 / CanvasPointerState.WheelStep, 0.0001);
    }

    [Fact]
    public void WheelZoom_ScrollUpZoomsIn()
    {
        var state = new CanvasPointerState { Camera = new FlowCamera(1, 0, 0) };

        var camera = state.ZoomAt(-100, anchorX: 400, anchorY: 300);

        camera.Scale.ShouldBeGreaterThan(1);
        camera.Scale.ShouldBe(CanvasPointerState.WheelStep, 0.0001);
    }

    [Fact]
    public void WheelZoom_BiggerDeltasZoomFarther()
    {
        var state = new CanvasPointerState { Camera = new FlowCamera(1, 0, 0) };

        var one = state.ZoomAt(100, 400, 300);
        var three = state.ZoomAt(200, 400, 300);

        three.Scale.ShouldBeLessThan(one.Scale);
    }

    [Fact]
    public void WheelZoom_KeepsTheAnchorPointFixed()
    {
        var start = new FlowCamera(1, -100, -50);
        var state = new CanvasPointerState { Camera = start };

        var camera = state.ZoomAt(100, anchorX: 400, anchorY: 200);

        var contentX = (400 - start.X) / start.Scale;
        var contentY = (200 - start.Y) / start.Scale;
        var mappedX = contentX * camera.Scale + camera.X;
        var mappedY = contentY * camera.Scale + camera.Y;
        mappedX.ShouldBe(400, 0.01);
        mappedY.ShouldBe(200, 0.01);
    }

    [Fact]
    public void WheelZoom_ClampsToTheScaleBounds()
    {
        var state = new CanvasPointerState { Camera = new FlowCamera(1, 0, 0) };

        for (var i = 0; i < 100; i++)
        {
            state.ZoomAt(100, 100, 100);
        }

        state.Camera.Scale.ShouldBe(FlowCamera.MinScale);
    }

    [Fact]
    public void WheelZoom_ZeroDeltaLeavesTheCameraAlone()
    {
        var state = new CanvasPointerState { Camera = new FlowCamera(1, 5, 6) };

        state.ZoomAt(0, 100, 100).ShouldBe(state.Camera);
    }
}