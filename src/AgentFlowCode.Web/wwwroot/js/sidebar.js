// The left menu (issue #32). Its layout is rendered statically, so the menu
// works here and needs no connection to the server. Loaded in the head: a
// collapsed menu is narrow from the first paint on.
(() => {
    const KEY = 'af.sidebar.collapsed';
    const root = document.documentElement;
    const TALK = 'af.talk.beside', SIDE = 'af.side';
    // talk: the talk stands beside the page. Who goes straight to a page sees the page alone;
    //       what is opened from the talk opens beside it (issue #68).
    // over: without that room it was asked for on this page and covers it.
    // wide: the menu was widened by hand although the talk needs the room.
    let collapsed = false, open = false, talk = false, over = false, wide = false, follower = null, told = null;
    // side: what stands there, the talk or the TODOs (issue #128). Each has a page that is the same thing in full.
    let side = 'talk';
    const HOME = { talk: '/', todos: '/todos' };
    // path: the page that stands there; the address is ahead of it while the next one loads.
    // straight: the way to the next page was the menu. brought: the talk chose the page, and nobody touched it since.
    let path = location.pathname, straight = false, brought = false;
    try {
        collapsed = localStorage.getItem(KEY) === '1';
        talk = sessionStorage.getItem(TALK) === '1' && performance.getEntriesByType('navigation')[0]?.type === 'reload';
        side = sessionStorage.getItem(SIDE) === 'todos' ? 'todos' : 'talk';
    } catch { /* no storage: it starts expanded */ }

    const set = (element, name, value) => {
        if (element && element.getAttribute(name) !== value) {
            element.setAttribute(name, value);
        }
    };
    // The workflow designer has three columns and needs more room than the other pages.
    const fits = (page = path) => innerWidth >= (/^\/workflows\/./.test(page) ? 1500 : 1180);
    const shown = () => path !== '/' && path !== HOME[side] && (fits() ? talk : over);
    const narrow = () => collapsed || (shown() && innerWidth < 1800 && !wide);
    const apply = () => {
        const beside = shown() && fits();
        const room = innerWidth - (innerWidth < 768 ? 0 : narrow() ? 72 : 240) - (beside ? 400 : 0);
        for (const [name, on] of [['af-nav-collapsed', narrow()], ['af-nav-open', open], ['af-talk-open', shown()], ['af-talk-beside', beside], ['af-side-todos', side === 'todos'], ['af-page-narrow', room < 1100]]) {
            if (root.classList.contains(name) !== on) {
                root.classList.toggle(name, on);
            }
        }
        set(document.querySelector('[data-nav=collapse]'), 'aria-expanded', String(!narrow()));
        set(document.querySelector('[data-nav=menu]'), 'aria-expanded', String(open));
        document.querySelectorAll('[data-nav=talk]').forEach(button => set(button, 'aria-expanded', String(shown() && side === 'talk')));
        for (const name of ['talk', 'todos']) {
            set(document.querySelector(`[data-nav=side-${name}]`), 'aria-pressed', String(side === name));
        }
        tell();
    };

    const tell = () => {
        const now = `${shown()} ${shown() && fits()} ${side}`;
        if (follower && !leaving && told !== now) {
            told = now;
            follower.invokeMethodAsync('Placed', shown(), shown() && fits(), side === 'talk').catch(() => { });
        }
    };
    const setTalk = value => {
        if (fits()) {
            keep(value);
        } else {
            over = value;
        }
        apply();
    };
    const choose = to => {
        side = to;
        try { sessionStorage.setItem(SIDE, side); } catch { /* lasts until the page is loaded again */ }
    };
    const turn = to => {
        choose(to);
        apply();
        const lines = to === 'talk' && shown() && document.querySelector('.af-dock .chat-lines');
        if (lines) {
            follow(lines, true); // Out of sight it lost its place.
        }
    };
    // Shows one of the two; on the page that is the same thing the side goes.
    const show = to => shown() && path !== HOME[to] ? turn(to) : move(() => {
        turn(to);
        if (path !== HOME[to]) {
            setTalk(true);
        }
    });
    const keep = value => {
        talk = value;
        try { sessionStorage.setItem(TALK, talk ? '1' : '0'); } catch { /* lasts until the page is loaded again */ }
    };

    // Talk and page glide: each change is made at once, then both move from where they stood.
    const MS = 420;
    let leaving = null, running = [];
    const part = name => document.querySelector(name);
    const moved = x => ({ transform: `translateX(${x}px)` });
    const glide = (element, from, to = { transform: 'none' }, stay = false, duration = MS) => {
        if (!element) {
            return Promise.resolve();
        }
        const way = element.animate([from, to], { duration, easing: 'cubic-bezier(.22, .8, .24, 1)', fill: stay ? 'forwards' : 'none' });
        running.push(way);
        return way.finished.catch(() => { });
    };
    const rest = () => {
        running.forEach(way => way.cancel());
        running = [];
        leaving?.();
        leaving = null;
        part('.af-shell')?.removeAttribute('data-moving');
    };
    const middle = box => box.left + box.width / 2;
    // The menu gets its new width at once as well; what it gained comes into sight while the rest moves.
    const widen = change => {
        const menu = part('.af-sidebar'), was = menu.getBoundingClientRect().width;
        part('.af-shell')?.setAttribute('data-moving', '');
        change();
        const more = menu.getBoundingClientRect().width - was;
        return more > 1 ? glide(menu, { clipPath: `inset(0 ${more}px 0 0)` }, { clipPath: 'inset(0)' }) : Promise.resolve();
    };
    // change: shows or hides the talk, or has put another page in its place already.
    // arrives: null when the page stays, 'start' when the talk or the TODOs brought it from their own page, else 'page'.
    const move = (change, arrives = null) => {
        if (calm()) {
            return change();
        }
        rest();
        const dock = part('.af-dock'), page = part('.af-main');
        const was = dock?.getBoundingClientRect(), left = page?.getBoundingClientRect().left;
        const before = was?.width > 0;
        leaving = before ? () => { } : null; // What is said stays in sight until the talk is gone.
        const all = [widen(change)];
        const now = dock?.getBoundingClientRect();
        if (!before && now?.width > 0) {
            // From the start page it comes from the middle, where the talk just was.
            const from = arrives === 'start' ? (innerWidth + now.left) / 2 - now.width / 2 - now.left : -now.width;
            all.push(glide(dock, arrives === 'start' ? moved(from) : { ...moved(from), opacity: .4 }));
            leaving = null;
            tell();
        } else if (before && !now?.width) {
            dock.style.cssText = `display:flex;position:fixed;top:0;bottom:0;left:${was.left}px;width:${was.width}px;z-index:1`;
            leaving = () => dock.style.cssText = '';
            all.push(glide(dock, { transform: 'none' }, moved(-was.width), true));
        } else {
            leaving = null;
            tell();
        }
        if (arrives === 'start') {
            all.push(glide(page, { ...moved(innerWidth - page.getBoundingClientRect().left), opacity: .5 }));
        } else if (arrives && before === now?.width > 0) {
            all.push(glide(page, { opacity: 0 }, { opacity: 1 }, false, 160)); // Chosen in the menu: it is just there.
        } else if (Math.abs(left - page.getBoundingClientRect().left) > 1) {
            all.push(glide(page, moved(left - page.getBoundingClientRect().left)));
        }
        const mine = running;
        Promise.all(all).then(() => {
            if (mine === running) {
                rest();
                tell();
            }
        });
    };
    // Called once the next page stands there.
    const arrive = () => {
        apply(); // The next page came without the classes; what is measured is how it stood.
        const from = path;
        if (location.pathname === HOME[side]) {
            settle();
        } else {
            path = location.pathname;
            rest();
            const alone = straight, here = path, home = from === '/' || from === '/todos';
            path = from; // What is measured first is how it stood.
            move(() => {
                path = here;
                over = false;
                if (from === '/' && !alone) {
                    choose('talk');
                }
                if (alone || home) {
                    keep(!alone);
                }
                apply();
            }, home && !alone ? 'start' : 'page');
        }
        straight = false;
    };
    // Its own page stands there. What was beside the page goes to the middle and turns into it on the way.
    const settle = async () => {
        const dock = part('.af-dock'), at = dock?.getBoundingClientRect(), page = part('.af-main');
        const mine = running;
        const show = () => {
            path = HOME[side];
            over = false;
            apply();
        };
        if (calm() || !at?.width) {
            rest();
            show();
            if (!calm()) {
                glide(page, { opacity: 0 }, { opacity: 1 }, false, 160).then(rest);
            }
            return;
        }
        // It stays where it is until the other one has something to show.
        page.style.opacity = 0;
        for (const until = performance.now() + 1500; part('.talk.is-unknown') && performance.now() < until;) {
            await new Promise(requestAnimationFrame);
        }
        page.style.opacity = '';
        if (mine !== running || location.pathname !== HOME[side]) {
            return; // Something else was asked for meanwhile.
        }
        rest();
        dock.style.cssText = `display:flex;position:fixed;top:0;bottom:0;left:${at.left}px;width:${at.width}px;z-index:1;pointer-events:none`;
        leaving = () => dock.style.cssText = '';
        const all = [widen(show)];
        const by = middle(part('.talk, .af-main .todos').getBoundingClientRect()) - middle(at), its = running;
        all.push(
            glide(dock, { transform: 'none', opacity: 1 }, { ...moved(by), opacity: 0 }, true),
            glide(page, { ...moved(-by), opacity: 0 }, { transform: 'none', opacity: 1 }));
        Promise.all(all).then(() => {
            if (its === running) {
                rest();
                tell();
            }
        });
    };
    // The page goes at once; what stood beside it follows when its own page is there.
    const close = () => {
        if (!calm()) {
            rest();
            glide(part('.af-main'), { opacity: 1 }, { opacity: 0 }, true, 160);
        }
        go(shown() ? HOME[side] : '/');
    };
    const go = page => window.Blazor?.navigateTo ? window.Blazor.navigateTo(page) : location.assign(page);
    window.agentFlowTalk = {
        follow: dotnet => { follower = dotnet; told = null; tell(); },
        page: () => location.pathname,
        show: () => { if (!shown() || side !== 'talk') { show('talk'); apply(); } },
        // The talk shows a page that fits what was said: from the start page, or in place of one it brought before.
        brings: page => {
            const to = '/' + page.replace(/^\//, '');
            return to !== path && fits(to) && (path === '/' || (brought && shown() && side === 'talk'));
        },
        bring: page => {
            const to = '/' + page.replace(/^\//, '');
            if (window.agentFlowTalk.brings(page)) {
                straight = false;
                brought = true;
                go(to);
            }
        },
        // opens: the talk just came into sight. mine: the person said it, so it is looked at in any case.
        toEnd: (end, opens, mine) => {
            const lines = end?.isConnected && end.parentElement;
            if (!lines) {
                return;
            }
            if (!opens && !mine && away) {
                lines.parentElement.dataset.news = ''; // Who reads further up is not pulled away.
            } else {
                follow(lines, opens);
            }
        },
    };
    const calm = () => matchMedia('(prefers-reduced-motion: reduce)').matches;

    // Moves the talk up to what was said last. An answer longer than the window
    // stops at the question, so it is read from its beginning. Shown parts load
    // after the text: it follows them for a moment, unless the person scrolls.
    // A talk that opens stands at its end at once, whatever still loads (issue #95).
    let unfollow = () => { }, away = false;
    const boxOf = lines => getComputedStyle(lines).overflowY === 'auto' ? lines : document.scrollingElement;
    const follow = (lines, opens = false) => {
        unfollow();
        delete lines.parentElement.dataset.news;
        away = false;
        const box = boxOf(lines), own = box === lines;
        const go = () => {
            if (opens) {
                box.scrollTo({ top: box.scrollHeight, behavior: 'instant' });
                return;
            }
            const asked = [...lines.querySelectorAll('.chat-line.is-person')].pop();
            const edge = own ? lines.getBoundingClientRect().top + 8 : innerWidth < 768 ? 76 : 24;
            const top = asked ? box.scrollTop + asked.getBoundingClientRect().top - edge : Infinity;
            box.scrollTo({ top: Math.min(top, box.scrollHeight - box.clientHeight), behavior: calm() ? 'auto' : 'smooth' });
        };
        const watch = new ResizeObserver(go);
        for (const child of lines.children) {
            watch.observe(child);
        }
        if (!own) {
            watch.observe(document.body); // What stands above the talk loads on its own.
        }
        const timer = setTimeout(() => unfollow(), 4000);
        const stops = ['wheel', 'touchmove', 'pointerdown', 'keydown'];
        let on = true;
        const stop = event => {
            if (event.type !== 'keydown' || ['PageUp', 'PageDown', 'Home', 'End', 'ArrowUp', 'ArrowDown'].includes(event.key)) {
                unfollow();
            }
        };
        unfollow = () => {
            on = false;
            watch.disconnect();
            clearTimeout(timer);
            stops.forEach(name => removeEventListener(name, stop));
            unfollow = () => { };
        };
        stops.forEach(name => addEventListener(name, stop, { passive: true }));
        go();
        // Going to another page sets the scroll position back to the top, at a moment nobody tells.
        const until = performance.now() + 1500;
        const hold = () => {
            if (on && opens && lines.isConnected && performance.now() < until) {
                if (box.scrollHeight - box.clientHeight - box.scrollTop > 2) {
                    go();
                }
                requestAnimationFrame(hold);
            }
        };
        hold();
    };
    addEventListener('scroll', () => {
        const lines = document.querySelector('.af-dock .chat-lines') ?? document.querySelector('.chat-lines');
        if (lines) {
            const box = boxOf(lines);
            away = box.scrollHeight - box.clientHeight - box.scrollTop > 240;
            if (!away) {
                delete lines.parentElement.dataset.news;
            }
        }
    }, { capture: true, passive: true });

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

    addEventListener('popstate', () => straight = !talk);
    for (const name of ['pointerdown', 'keydown']) {
        document.addEventListener(name, event => {
            if (event.target.closest?.('.af-main') && path !== '/') {
                brought = false;
            }
        });
    }
    document.addEventListener('click', event => {
        const link = event.target.closest?.('a[href]');
        if (link && !event.ctrlKey && !event.metaKey && !event.shiftKey) {
            straight = !!link.closest('.af-sidebar, .af-mobilebar, .af-todo');
            if (link.closest('.todos')) {
                choose('todos');
            }
            if (link.closest('.af-page-bar')) {
                event.preventDefault();
                close();
                return;
            }
        }
        const action = event.target.closest?.('[data-nav]')?.dataset.nav;
        if (action === 'collapse' && innerWidth < 768) {
            open = false;
        } else if (action === 'collapse') {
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
            } else if (shown() && side === 'talk') {
                move(() => setTalk(false));
            } else {
                show('talk');
            }
        } else if (action === 'side-talk' || action === 'side-todos') {
            show(action.slice(5));
        } else if (action === 'talk-end') {
            follow(event.target.closest('.chat').querySelector('.chat-lines'), true);
        } else if (action === 'talk-close') {
            move(() => setTalk(false));
            document.querySelector('.af-sidebar [data-nav=talk]')?.focus();
        } else if (action === 'close' || event.target.closest?.('.af-sidebar a')) {
            open = false;
        } else {
            return;
        }
        apply();
    });
    // The list of projects and the menu of the account close after a choice, a click beside it, and Escape.
    document.addEventListener('click', event => document.querySelectorAll('.af-project[open], .af-user-menu[open]').forEach(list => {
        if (!list.querySelector('summary').contains(event.target)) {
            list.open = false;
        }
    }));
    document.addEventListener('keydown', event => {
        const list = event.key === 'Escape' && document.querySelector('.af-project[open], .af-user-menu[open]');
        if (list) {
            list.open = false;
            list.querySelector('summary').focus();
        } else if (event.key === 'Escape' && open) {
            open = false;
            apply();
        } else if (event.key === 'Escape' && event.target.closest?.('.af-dock')) {
            move(() => setTalk(false));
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
                arrive();
            } else {
                apply();
            }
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
