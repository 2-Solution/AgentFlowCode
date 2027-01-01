// The left menu (issue #32). Its layout is rendered statically, so the menu
// works here and needs no connection to the server. Loaded in the head: a
// collapsed menu is narrow from the first paint on.
(() => {
    const KEY = 'af.sidebar.collapsed';
    const root = document.documentElement;
    const TALK = 'af.talk.beside';
    // talk: the talk stands beside the pages, as long as there is room for both.
    // over: without that room it was asked for on this page and covers it.
    // wide: the menu was widened by hand although the talk needs the room.
    let collapsed = false, open = false, talk = true, over = false, wide = false, follower = null, told = null, path = location.pathname;
    try { collapsed = localStorage.getItem(KEY) === '1'; talk = localStorage.getItem(TALK) !== '0'; } catch { /* no storage: it starts expanded */ }

    const set = (element, name, value) => {
        if (element && element.getAttribute(name) !== value) {
            element.setAttribute(name, value);
        }
    };
    // The workflow designer has three columns and needs more room than the other pages.
    const fits = () => innerWidth >= (/^\/workflows\/./.test(location.pathname) ? 1500 : 1180);
    const shown = () => location.pathname !== '/' && (fits() ? talk : over);
    const narrow = () => collapsed || (shown() && innerWidth < 1800 && !wide);
    const apply = () => {
        const beside = shown() && fits();
        const room = innerWidth - (innerWidth < 768 ? 0 : narrow() ? 72 : 240) - (beside ? 400 : 0);
        for (const [name, on] of [['af-nav-collapsed', narrow()], ['af-nav-open', open], ['af-talk-open', shown()], ['af-talk-beside', beside], ['af-page-narrow', room < 1100]]) {
            if (root.classList.contains(name) !== on) {
                root.classList.toggle(name, on);
            }
        }
        set(document.querySelector('[data-nav=collapse]'), 'aria-expanded', String(!narrow()));
        set(document.querySelector('[data-nav=menu]'), 'aria-expanded', String(open));
        document.querySelectorAll('[data-nav=talk]').forEach(button => set(button, 'aria-expanded', String(shown())));
        tell();
    };

    // The start page is the talk itself, so there the button only leads to it.
    const tell = () => {
        if (follower && told !== shown()) {
            told = shown();
            follower.invokeMethodAsync('Opened', told).catch(() => { });
        }
    };
    const setTalk = value => {
        if (fits()) {
            talk = value;
            try { localStorage.setItem(TALK, talk ? '1' : '0'); } catch { /* lasts for this page */ }
        } else {
            over = value;
        }
        apply();
    };
    window.agentFlowTalk = {
        follow: dotnet => { follower = dotnet; told = null; tell(); },
        page: () => location.pathname,
        toEnd: end => end?.isConnected && follow(end.parentElement),
    };
    const calm = () => matchMedia('(prefers-reduced-motion: reduce)').matches;

    // Moves the talk up to what was said last. An answer longer than the window
    // stops at the question, so it is read from its beginning. Shown parts load
    // after the text: it follows them for a moment, unless the person scrolls.
    let unfollow = () => { };
    const follow = lines => {
        unfollow();
        const own = getComputedStyle(lines).overflowY === 'auto';
        const go = () => {
            const box = own ? lines : document.scrollingElement;
            const asked = [...lines.querySelectorAll('.chat-line.is-person')].pop();
            const edge = own ? lines.getBoundingClientRect().top + 8 : innerWidth < 768 ? 76 : 24;
            const top = asked ? box.scrollTop + asked.getBoundingClientRect().top - edge : Infinity;
            box.scrollTo({ top: Math.min(top, box.scrollHeight - box.clientHeight), behavior: calm() ? 'auto' : 'smooth' });
        };
        const watch = new ResizeObserver(go);
        for (const child of lines.children) {
            watch.observe(child);
        }
        const timer = setTimeout(() => unfollow(), 4000);
        const stops = ['wheel', 'touchmove', 'pointerdown'];
        unfollow = () => {
            watch.disconnect();
            clearTimeout(timer);
            stops.forEach(name => removeEventListener(name, unfollow));
            unfollow = () => { };
        };
        stops.forEach(name => addEventListener(name, unfollow, { passive: true }));
        go();
    };

    // The input of the start page glides to the bottom once something is typed,
    // and what stood below it moves up. The page keeps its place afterwards.
    document.addEventListener('input', event => {
        const page = event.target.matches?.('.talk-compose textarea') && event.target.closest('.talk.is-fresh:not([data-down])');
        if (!page) {
            return;
        }
        const parts = [...page.querySelectorAll(':scope > section, .talk-compose')];
        const before = parts.map(part => part.getBoundingClientRect().top);
        page.dataset.down = '';
        if (!calm()) {
            parts.forEach((part, i) => {
                const by = before[i] - part.getBoundingClientRect().top;
                part.animate([{ transform: `translateY(${by}px)` }, { transform: 'none' }], { duration: 520, easing: 'cubic-bezier(.22, .8, .24, 1)' });
            });
        }
    });

    document.addEventListener('click', event => {
        const action = event.target.closest?.('[data-nav]')?.dataset.nav;
        if (action === 'collapse') {
            wide = narrow();
            collapsed = !wide;
            try { localStorage.setItem(KEY, collapsed ? '1' : '0'); } catch { /* lasts for this page */ }
        } else if (action === 'menu') {
            open = !open;
        } else if (action === 'talk') {
            open = false;
            const here = document.querySelector('.talk .talk-compose textarea');
            if (here) {
                here.focus();
            } else {
                setTalk(!shown());
            }
        } else if (action === 'talk-close') {
            setTalk(false);
            document.querySelector('.af-sidebar [data-nav=talk]')?.focus();
        } else if (action === 'close' || event.target.closest?.('.af-sidebar a')) {
            open = false;
        } else {
            return;
        }
        apply();
    });
    // The list of projects closes after a choice, a click beside it, and Escape.
    document.addEventListener('click', event => document.querySelectorAll('.af-project[open]').forEach(list => {
        if (!event.target.closest?.('.af-project summary')) {
            list.open = false;
        }
    }));
    document.addEventListener('keydown', event => {
        const list = event.key === 'Escape' && document.querySelector('.af-project[open]');
        if (list) {
            list.open = false;
            list.querySelector('summary').focus();
        } else if (event.key === 'Escape' && open) {
            open = false;
            apply();
        } else if (event.key === 'Escape' && event.target.closest?.('.af-dock')) {
            setTalk(false);
        } else if (event.key === 'Enter' && !event.isComposing && event.target.matches?.('textarea[data-send]')) {
            // Enter sends, Alt and Enter makes a new line; browsers do nothing for that by themselves.
            event.preventDefault();
            if (event.altKey) {
                const field = event.target;
                field.setRangeText('\n', field.selectionStart, field.selectionEnd, 'end');
                field.dispatchEvent(new Event('input', { bubbles: true }));
            } else if (!event.repeat) {
                event.target.form.requestSubmit();
            }
        }
    });

    // Going to another page replaces the attributes with those the server sent.
    addEventListener('resize', apply);
    new MutationObserver(apply).observe(root, { attributes: true, attributeFilter: ['class'] });
    document.addEventListener('DOMContentLoaded', () => {
        apply();
        window.Blazor?.addEventListener('enhancedload', () => {
            if (path !== location.pathname) {
                path = location.pathname;
                over = false;
            }
            apply();
        });
    });
    apply();
})();

// Copy buttons. Over plain http browsers have no clipboard object, so there is a second way.
document.addEventListener('click', async event => {
    const button = event.target.closest?.('button[data-copy]');
    if (!button) {
        return;
    }
    let copied = true;
    try {
        await navigator.clipboard.writeText(button.dataset.copy);
    } catch {
        const field = document.createElement('textarea');
        field.value = button.dataset.copy;
        field.style.position = 'fixed';
        document.body.append(field);
        field.select();
        copied = document.execCommand('copy');
        field.remove();
    }
    button.classList.add(copied ? 'is-copied' : 'is-stuck');
    setTimeout(() => button.classList.remove('is-copied', 'is-stuck'), 1500);
});

// Which device the page is open on, for the picture of the resources.
window.agentFlowBrowser = () => navigator.userAgent;
