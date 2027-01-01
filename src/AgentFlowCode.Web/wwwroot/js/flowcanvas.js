// Canvas viewport handling for the flow canvases (ADR 0025, ADR 0028).
// The camera math lives in C# (FlowCamera / CanvasPointerState); the browser
// does two jobs the .NET event pipeline cannot:
//  1. report the viewport size (ResizeObserver + rAF) so fit/follow can
//     frame the graph;
//  2. claim every wheel that lands on the canvas with a non-passive listener
//     that preventDefaults — without it a two-finger trackpad pinch or
//     ctrl+wheel zooms the whole PAGE (Blazor's @onwheel cannot preventDefault,
//     and Chrome fires touch-action gestures as wheel events that CSS alone
//     does not stop when the gesture is dispatched from the compositor).
// Every entry point resolves quietly when anything goes wrong: without
// JavaScript the canvases keep their identity transform and stay usable.
//
// initFlowCanvas(element, dotNetHelper) -> handle with dispose(); re-init on
// the same element is safe (a previous registration is torn down first).

const REGISTRATIONS = new WeakMap();

export function initFlowCanvas(element, dotNetHelper) {
    if (!element) {
        return { dispose: () => { } };
    }

    // Re-init on the same element (component re-render, second canvas in a
    // dialog): drop the previous registration instead of stacking listeners.
    const previous = REGISTRATIONS.get(element);
    if (previous) {
        previous.dispose();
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

    // Non-passive: the only way to preventDefault a wheel from a listener.
    // ctrlKey is reported to .NET as well (ctrl+wheel = canvas zoom, not
    // browser zoom); plain wheel keeps flowing through Blazor's @onwheel.
    function onWheel(event) {
        if (event.cancelable) {
            event.preventDefault();
            event.stopPropagation();
        }

        try {
            const rect = element.getBoundingClientRect();
            dotNetHelper?.invokeMethod(
                "OnCanvasWheel",
                event.deltaX, event.deltaY, event.deltaMode,
                event.clientX - rect.left, event.clientY - rect.top,
                !!event.ctrlKey);
        } catch {
            // The circuit may already be gone; the canvas stays put.
        }
    }

    element.addEventListener("wheel", onWheel, { passive: false, capture: true });

    // First report once the element has layout (rAF fires after the first paint).
    if (typeof requestAnimationFrame !== "undefined") {
        requestAnimationFrame(report);
    } else {
        report();
    }

    const handle = {
        dispose: () => {
            resizeObserver?.disconnect();
            element.removeEventListener("wheel", onWheel, { capture: true });
            if (REGISTRATIONS.get(element) === handle) {
                REGISTRATIONS.delete(element);
            }
        },
    };
    REGISTRATIONS.set(element, handle);
    return handle;
}
