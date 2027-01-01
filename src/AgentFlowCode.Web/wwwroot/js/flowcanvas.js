// Canvas viewport measurement for the flow canvases (ADR 0025).
// The camera math lives in C# (FlowCamera); the browser's only job is to
// report the viewport size so fit/follow can frame the graph. Every entry
// point resolves quietly when anything goes wrong: without JavaScript the
// canvases keep their identity transform and stay usable.
export function initFlowCanvas(element, dotNetHelper) {
    if (!element) {
        return { dispose: () => {} };
    }

    const resizeObserver = typeof ResizeObserver !== "undefined" ? new ResizeObserver(() => report()) : null;
    if (resizeObserver) {
        resizeObserver.observe(element);
    }

    function report() {
        try {
            const rect = element.getBoundingClientRect();
            dotNetHelper?.invokeMethod("OnViewport", rect.width, rect.height);
        } catch {
            // The circuit may already be gone; the canvas stays put.
        }
    }

    // First report once the element has layout (rAF fires after the first paint).
    if (typeof requestAnimationFrame !== "undefined") {
        requestAnimationFrame(report);
    } else {
        report();
    }

    return {
        dispose: () => resizeObserver?.disconnect(),
    };
}