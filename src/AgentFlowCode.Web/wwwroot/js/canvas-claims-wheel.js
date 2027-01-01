// Canvas wheel claim (ADR 0028, issue #16): the browser treats `wheel` as
// passive at the document level, so a Blazor `@onwheel` handler can never
// call preventDefault — a two-finger trackpad pinch or ctrl+wheel zooms the
// PAGE on top of the canvas. This module registers ONE capture-phase,
// non-passive wheel listener on the document, claims the event (so the
// page never zooms) and reports it to .NET.
//
// Why the document instead of the canvas element: Z.Blazor.Diagrams' own
// Blazor handler (`@onwheel` on .diagram-canvas) is passive and never
// claims the event, and at the capture phase the document always runs
// before it (the DOM event path starts at the root), so the library's
// cursor-anchored zoom still runs on every unclaimed event.
//
// An event is claimed only when its cursor is over one of our canvases
// (.af-canvas-host); the rest of the page keeps its default behavior.
// A claimed event is reported once per wheel gesture — a trackpad fling
// fires many events, the library already zooms per event, and one Blazor
// round trip per gesture is enough to apply the extra delta steps.
const CLAIM_SELECTOR = '.af-canvas-host';
const reportedPerGesture = new WeakSet();

function onWheel(event) {
    const host = event.composedPath
        ? event.composedPath().find(el => el instanceof Element && el.matches(CLAIM_SELECTOR))
        : event.target.closest(CLAIM_SELECTOR);
    if (!host) {
        return;
    }

    // The canvas owns the gesture: never zoom the page.
    event.preventDefault();

    if (reportedPerGesture.has(event)) {
        return;
    }

    reportedPerGesture.add(event);
    if (event.deltaY === 0 && event.deltaX === 0) {
        return;
    }

    const detail = {
        clientX: event.clientX,
        clientY: event.clientY,
        deltaX: event.deltaX,
        deltaY: event.deltaY,
        deltaMode: event.deltaMode,
        ctrlKey: event.ctrlKey
    };
    void window.dotNetHelper.invokeMethodAsync('OnCanvasWheel', detail);
}

window.initCanvasWheelClaim = {
    // The Blazor DotNet helper of the canvas host; set on first attach.
    dotNetHelper: null,
    attach(dotNetHelper) {
        this.dotNetHelper = dotNetHelper;
        document.addEventListener('wheel', onWheel, { capture: true, passive: false });
    },
    detach() {
        document.removeEventListener('wheel', onWheel, { capture: true });
        this.dotNetHelper = null;
    }
};