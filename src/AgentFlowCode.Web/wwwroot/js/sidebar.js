// The left menu (issue #32). Its layout is rendered statically, so the menu
// works here and needs no connection to the server. Loaded in the head: a
// collapsed menu is narrow from the first paint on.
(() => {
    const KEY = 'af.sidebar.collapsed';
    const root = document.documentElement;
    const TALK = 'af.talk.open';
    let collapsed = false, open = false, talk = false, follower = null;
    try { collapsed = localStorage.getItem(KEY) === '1'; talk = localStorage.getItem(TALK) === '1'; } catch { /* no storage: it starts expanded */ }

    const set = (element, name, value) => {
        if (element && element.getAttribute(name) !== value) {
            element.setAttribute(name, value);
        }
    };
    const apply = () => {
        for (const [name, on] of [['af-nav-collapsed', collapsed], ['af-nav-open', open], ['af-talk-open', talk]]) {
            if (root.classList.contains(name) !== on) {
                root.classList.toggle(name, on);
            }
        }
        set(document.querySelector('[data-nav=collapse]'), 'aria-expanded', String(!collapsed));
        set(document.querySelector('[data-nav=menu]'), 'aria-expanded', String(open));
        document.querySelectorAll('[data-nav=talk]').forEach(button => set(button, 'aria-expanded', String(talk)));
    };

    // The talk at the side. The start page is a talk itself, so there the button only leads to it.
    const tell = () => follower?.invokeMethodAsync('Opened', talk && !document.querySelector('.talk')).catch(() => { });
    const setTalk = value => {
        talk = value;
        try { localStorage.setItem(TALK, talk ? '1' : '0'); } catch { /* lasts for this page */ }
        apply();
        tell();
    };
    window.agentFlowTalk = {
        follow: dotnet => { follower = dotnet; tell(); },
        page: () => location.pathname,
        toEnd: element => {
            const go = () => element?.isConnected && element.scrollIntoView({ block: 'end', behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' });
            go();
            setTimeout(go, 900); // Shown parts load after the text and make it longer.
        },
    };

    document.addEventListener('click', event => {
        const action = event.target.closest?.('[data-nav]')?.dataset.nav;
        if (action === 'collapse') {
            collapsed = !collapsed;
            try { localStorage.setItem(KEY, collapsed ? '1' : '0'); } catch { /* lasts for this page */ }
        } else if (action === 'menu') {
            open = !open;
        } else if (action === 'talk') {
            open = false;
            const here = document.querySelector('.talk .talk-compose textarea');
            if (here) {
                here.focus();
            } else {
                setTalk(!talk);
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
    document.addEventListener('keydown', event => {
        if (event.key === 'Escape' && open) {
            open = false;
            apply();
        } else if (event.key === 'Escape' && event.target.closest?.('.af-dock')) {
            setTalk(false);
        } else if (event.key === 'Enter' && !event.shiftKey && !event.isComposing && event.target.matches?.('textarea[data-send]')) {
            event.preventDefault();
            event.target.form.requestSubmit();
        }
    });

    // Going to another page replaces the attributes with those the server sent.
    new MutationObserver(apply).observe(root, { attributes: true, attributeFilter: ['class'] });
    document.addEventListener('DOMContentLoaded', () => {
        apply();
        window.Blazor?.addEventListener('enhancedload', () => { apply(); tell(); });
    });
    apply();
})();

// Which device the page is open on, for the picture of the resources.
window.agentFlowBrowser = () => navigator.userAgent;
