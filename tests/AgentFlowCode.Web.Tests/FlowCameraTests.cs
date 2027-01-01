namespace AgentFlowCode.Web.Tests;

using AgentFlowCode.Web.Services;
using Shouldly;
using Xunit;

/// <summary>
/// Tests for the flow-camera math (ADR 0025): fit, follow, zoom anchored at
/// a viewport point, pan, and the CSS transform string.
/// </summary>
public sealed class FlowCameraTests
{
    [Fact]
    public void Fit_ScalesDownToContainTheCanvasAndCentersIt()
    {
        // Content 1600x800: the height axis is the tight one.
        var camera = FlowCamera.Fit(800, 400, 1600, 800);

        // Issue #16: the fit keeps FitPaddingPx around the content, so the
        // scale is (viewport - 2*padding) / content, not viewport / content.
        var expected = (400d - 2 * FlowCamera.FitPaddingPx) / 800d;
        camera.Scale.ShouldBe(expected, 0.0001);
        // Centered: the content center lands on the viewport center.
        // (X keeps the FitPadding symmetric: (800 - 1600*scale) / 2.)
        camera.X.ShouldBe((800d - 1600d * expected) / 2, 0.0001);
        camera.Y.ShouldBe((400d - 800d * expected) / 2, 0.0001);
    }

    [Fact]
    public void Fit_NeverUpscalesBeyondOne()
    {
        var camera = FlowCamera.Fit(2000, 2000, 100, 100);
        camera.Scale.ShouldBe(1.0);
    }

    [Fact]
    public void Fit_ClampsToTheMinimumScale()
    {
        var camera = FlowCamera.Fit(100, 100, 10000, 10000);
        camera.Scale.ShouldBe(FlowCamera.MinScale);
    }

    [Fact]
    public void Fit_WithDegenerateDimensions_KeepsIdentity()
    {
        FlowCamera.Fit(0, 0, 100, 100).ShouldBe(FlowCamera.Identity);
        FlowCamera.Fit(800, 600, 0, 0).ShouldBe(FlowCamera.Identity);
    }

    [Fact]
    public void CenterOn_PlacesTheContentPointAtTheViewportCenter()
    {
        var camera = FlowCamera.CenterOn(500, 300, 800, 400, 1.0);

        camera.X.ShouldBe(-100); // 800/2 - 500
        camera.Y.ShouldBe(-100); // 400/2 - 300
        camera.Scale.ShouldBe(1.0);
    }

    // ------------------------------------------------------------ issue #16

    [Fact]
    public void Fit_KeepsAPaddingAroundTheContent()
    {
        // Issue #16: the framed graph must not touch the viewport edge —
        // the fit shrinks content that is wider or taller than the usable
        // viewport (viewport - 2*FitPadding).
        var camera = FlowCamera.Fit(1000, 500, 1200, 800);
        camera.Scale.ShouldBeLessThan(1);
        // Content 1200x800 at the fit scale leaves 2*FitPadding on the tight axis.
        var tight = Math.Min(1000d - 2 * FlowCamera.FitPaddingPx, 500d - 2 * FlowCamera.FitPaddingPx);
        (tight / 800d).ShouldBeLessThanOrEqualTo(camera.Scale + 0.0001);
    }

    [Fact]
    public void ZoomAbout_KeepsTheContentPointUnderTheViewportPoint()
    {
        // The camera argument is the CURRENT camera; the content coordinates
        // are where the anchor points into it.
        var current = new FlowCamera(0.8, -120, -40);
        var contentX = (300 - current.X) / current.Scale;
        var contentY = (220 - current.Y) / current.Scale;

        var zoomed = current.ZoomAbout(current, 1.25, contentX, contentY, 300, 220);

        zoomed.Scale.ShouldBe(1, 0.0001);
        (contentX * zoomed.Scale + zoomed.X).ShouldBe(300, 0.01);
        (contentY * zoomed.Scale + zoomed.Y).ShouldBe(220, 0.01);
    }

    [Fact]
    public void ZoomBy_KeepsTheContentPointUnderTheViewportPoint()
    {
        var start = new FlowCamera(1, -100, -50);
        var zoomed = start.ZoomBy(2, 400, 200);

        // Content point under (400, 200) before the zoom.
        var contentX = (400 - start.X) / start.Scale;
        var contentY = (200 - start.Y) / start.Scale;
        // ... and after: it must map back onto the same viewport point.
        var mappedX = contentX * zoomed.Scale + zoomed.X;
        var mappedY = contentY * zoomed.Scale + zoomed.Y;
        mappedX.ShouldBe(400, 0.01);
        mappedY.ShouldBe(200, 0.01);
    }

    [Fact]
    public void ZoomBy_ClampsToTheScaleBounds()
    {
        var camera = FlowCamera.Identity;
        for (var i = 0; i < 50; i++)
        {
            camera = camera.ZoomBy(1.5, 100, 100);
        }

        camera.Scale.ShouldBe(FlowCamera.MaxScale);
        for (var i = 0; i < 100; i++)
        {
            camera = camera.ZoomBy(1 / 1.5, 100, 100);
        }

        camera.Scale.ShouldBe(FlowCamera.MinScale);
    }

    [Fact]
    public void PanBy_TranslatesTheCamera()
    {
        var camera = new FlowCamera(1, 10, 20).PanBy(-30, 40);
        camera.X.ShouldBe(-20);
        camera.Y.ShouldBe(60);
    }

    [Fact]
    public void TransformStyle_EmitsAnInvariantCssTransform()
    {
        var style = new FlowCamera(0.85, 12.5, -3.25).TransformStyle;
        // Invariant culture: dots as decimal separators, never commas.
        style.ShouldBe("transform: translate(12.5px, -3.25px) scale(0.85);");
    }
}
