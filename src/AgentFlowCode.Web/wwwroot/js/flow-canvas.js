// Browser side of the canvases (ADR 0028, ADR 0030). Blazor listens for
// `wheel` passively, so only a listener of our own can keep the page from
// zooming along; it runs before the library's. It sits on the parent of the
// canvas, so a pinch also works while a question lies over it (issue #19);
// only plain scrolling inside the question stays with the question.
// Sizes are layout pixels (offsetHeight), which the camera zoom never changes.
const isEditable = el => el instanceof HTMLElement
    && (el.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(el.tagName));

export function attach(viewport, host) {
    const call = (name, ...args) => host.invokeMethodAsync(name, ...args).catch(() => { });

    // One call per frame at most; the deltas in between add up.
    let wheel = null;
    const surface = viewport.parentElement;
    const onWheel = event => {
        if (!event.ctrlKey && event.target.closest('.question-dialog')) {
            return;
        }

        event.preventDefault();
        event.stopPropagation();
        const box = viewport.getBoundingClientRect();
        const at = { clientX: event.clientX - box.left, clientY: event.clientY - box.top, deltaMode: event.deltaMode, ctrlKey: event.ctrlKey };
        if (wheel) {
            Object.assign(wheel, at, { deltaX: wheel.deltaX + event.deltaX, deltaY: wheel.deltaY + event.deltaY });
            return;
        }

        wheel = { ...at, deltaX: event.deltaX, deltaY: event.deltaY };
        requestAnimationFrame(() => {
            call('OnCanvasWheel', wheel);
            wheel = null;
        });
    };
    surface.addEventListener('wheel', onWheel, { capture: true, passive: false });

    const sizes = new ResizeObserver(entries => {
        const heights = {};
        for (const { target } of entries) {
            if (target === viewport) {
                call('OnViewportSize', viewport.offsetWidth, viewport.offsetHeight);
            } else if (target.isConnected) {
                heights[target.dataset.node] = target.offsetHeight;
            }
        }
        if (Object.keys(heights).length) {
            call('OnNodeHeights', heights);
        }
    });
    sizes.observe(viewport);

    const seen = new WeakSet();
    const watchCards = () => viewport.querySelectorAll('[data-node]').forEach(card => {
        if (!seen.has(card)) {
            seen.add(card);
            sizes.observe(card);
        }
    });
    const cards = new MutationObserver(watchCards);
    cards.observe(viewport, { childList: true, subtree: true });
    watchCards();

    const onKey = event => {
        if (event.key.toLowerCase() === 'f' && !event.repeat && !event.ctrlKey && !event.metaKey && !event.altKey
            && !event.defaultPrevented && !isEditable(event.target)) {
            call('OnFocusKey');
        }
    };
    window.addEventListener('keydown', onKey);

    // Firefox starts a drag only when it carries data.
    const onDrag = event => {
        if (event.target.closest?.('.step-palette')) {
            event.dataTransfer.setData('text/plain', '');
            event.dataTransfer.effectAllowed = 'copy';
        }
    };
    document.addEventListener('dragstart', onDrag);

    return {
        dispose() {
            surface.removeEventListener('wheel', onWheel, { capture: true });
            window.removeEventListener('keydown', onKey);
            document.removeEventListener('dragstart', onDrag);
            sizes.disconnect();
            cards.disconnect();
        }
    };
}

// Drag, arrow keys or a double click on the handle set the width of the side panel.
export function attachSplit(handle, layout) {
    const MIN = 380, MAX = 640, START = 450, KEY = 'af.run.side-width';
    const set = (width, save) => {
        const value = Math.min(MAX, Math.max(MIN, Math.round(width)));
        layout.style.setProperty('--side-w', `${value}px`);
        handle.setAttribute('aria-valuenow', value);
        if (save) {
            try { localStorage.setItem(KEY, value); } catch { /* the width lasts for this page */ }
        }
    };
    const now = () => Number(handle.getAttribute('aria-valuenow'));
    let stored = null;
    try { stored = Number(localStorage.getItem(KEY)); } catch { /* no storage */ }
    set(stored || START, false);

    handle.addEventListener('pointerdown', event => {
        handle.setPointerCapture(event.pointerId);
        handle.classList.add('resizing');
        event.preventDefault();
    });
    handle.addEventListener('pointermove', event => {
        if (handle.hasPointerCapture(event.pointerId)) {
            set(layout.getBoundingClientRect().right - event.clientX - 8, false);
        }
    });
    handle.addEventListener('lostpointercapture', () => {
        handle.classList.remove('resizing');
        set(now(), true);
    });
    handle.addEventListener('dblclick', () => set(START, true));
    handle.addEventListener('keydown', event => {
        const step = { ArrowLeft: 24, ArrowRight: -24 }[event.key];
        if (step) {
            event.preventDefault();
            set(now() + step, true);
        }
    });
}
