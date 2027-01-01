// Shows what changed by itself (ADR 0061). Elements with data-live carry a key;
// data-mark is what may change about one, data-lane the column it stands in.
// The page renders as always, this compares before and after: what moved glides,
// what is new or gone fades, and what changed lights up for a moment.
window.agentFlowLive = (() => {
    const areas = new WeakMap();
    const GLIDE = { duration: 520, easing: 'cubic-bezier(.3, .1, .2, 1)', id: 'live' };
    const LIGHT = { duration: 2600, easing: 'ease-out', id: 'live-light' };
    const still = matchMedia('(prefers-reduced-motion: reduce)');

    const place = (element, origin) => {
        const box = element.getBoundingClientRect();
        return { x: box.left - origin.left, y: box.top - origin.top, w: box.width, h: box.height };
    };
    const light = element => element.animate([
        { boxShadow: '0 0 0 2px var(--accent-text)', backgroundColor: 'var(--accent-soft)' },
        { boxShadow: '0 0 0 2px var(--accent-text)', backgroundColor: 'var(--accent-soft)', offset: .5 },
        { boxShadow: '0 0 0 2px transparent' }], LIGHT);

    const leave = (area, item) => {
        const ghost = item.element;
        if (ghost.isConnected) { return; }
        ghost.removeAttribute('data-live');
        ghost.removeAttribute('id');
        ghost.setAttribute('aria-hidden', 'true');
        ghost.inert = true;
        Object.assign(ghost.style, { position: 'absolute', left: `${item.at.x}px`, top: `${item.at.y}px`, width: `${item.at.w}px`, height: `${item.at.h}px`, margin: 0, boxSizing: 'border-box', pointerEvents: 'none' });
        area.append(ghost);
        ghost.animate([{ opacity: 1, transform: 'none' }, { opacity: 0, transform: 'scale(.96)' }], { ...GLIDE, duration: 320 }).finished.catch(() => { }).then(() => ghost.remove());
    };

    // lit: what is different now happened by itself. Otherwise the person at the page did it, who knows.
    const settle = (area, lit) => {
        if (!area?.isConnected) { return; }
        const before = areas.get(area), now = new Map(), origin = area.getBoundingClientRect();
        const elements = [...area.querySelectorAll('[data-live]')];
        // Where things are seen now, also halfway through an earlier move.
        const seen = new Map(elements.map(e => [e, place(e, origin)]));
        for (const element of elements) {
            element.getAnimations().filter(a => a.id === 'live').forEach(a => a.cancel());
        }
        for (const element of elements) {
            now.set(element.dataset.live, { element, at: place(element, origin), mark: element.dataset.mark, lane: element.dataset.lane });
        }
        areas.set(area, now);
        if (!before) { return; }

        for (const [key, item] of now) {
            const old = before.get(key), { element, at } = item;
            if (!old) {
                if (!still.matches) { element.animate([{ opacity: 0, transform: 'translateY(-8px)' }, { opacity: 1, transform: 'none' }], GLIDE); }
                if (lit) { light(element); }
                continue;
            }

            const from = old.element === element && Math.abs(seen.get(element).y - at.y) + Math.abs(seen.get(element).x - at.x) > 1 ? seen.get(element) : old.at;
            const x = from.x - at.x, y = from.y - at.y, changed = old.lane !== item.lane;
            if (Math.abs(x) + Math.abs(y) > 1 && !still.matches) {
                element.animate(changed
                    ? [{ transform: `translate(${x}px, ${y}px)`, zIndex: 5, position: 'relative' },
                        { transform: `translate(${x * .5}px, ${y * .5}px) scale(1.04)`, zIndex: 5, position: 'relative', offset: .5 },
                        { transform: 'none', zIndex: 5, position: 'relative' }]
                    : [{ transform: `translate(${x}px, ${y}px)` }, { transform: 'none' }], changed ? { ...GLIDE, duration: 900 } : GLIDE);
            }
            if (lit && (changed || old.mark !== item.mark)) {
                light(element);
                if (changed) { element.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: still.matches ? 'auto' : 'smooth' }); }
            }
        }
        if (!still.matches) {
            for (const [key, item] of before) {
                if (!now.has(key)) { leave(area, item); }
            }
        }
    };

    // The end of a list loads more a little before it is seen. Watched anew after each part, so a tall window is filled.
    const watched = new WeakMap();
    const more = end => {
        if (!end?.isConnected) { return; }
        watched.get(end)?.disconnect();
        const watcher = new IntersectionObserver(entries => {
            if (entries.some(e => e.isIntersecting)) {
                watcher.disconnect();
                end.querySelector('button')?.click();
            }
        }, { rootMargin: '500px' });
        watched.set(end, watcher);
        watcher.observe(end);
    };

    // Some browsers start no drag without data.
    document.addEventListener('dragstart', e => {
        const key = e.target.closest?.('[data-live][draggable=true]')?.dataset.live;
        if (key) { e.dataTransfer.setData('text/plain', key); }
    });
    return { settle, more };
})();

// Steps as a chart or as a table (issue #93): what was chosen last, and on a phone the table first.
window.agentFlowSteps = {
    get: () => {
        try { const last = localStorage.getItem('af.run.view'); if (last) { return last; } } catch { /* nothing is kept */ }
        return matchMedia('(max-width: 767.98px)').matches ? 'table' : 'chart';
    },
    set: view => { try { localStorage.setItem('af.run.view', view); } catch { /* it holds for this page */ } },
};
