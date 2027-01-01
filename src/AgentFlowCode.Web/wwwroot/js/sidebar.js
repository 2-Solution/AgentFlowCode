// The left menu (issue #32). Its layout is rendered statically, so the menu
// works here and needs no connection to the server. Loaded in the head: a
// collapsed menu is narrow from the first paint on.
(() => {
    const KEY = 'af.sidebar.collapsed';
    const root = document.documentElement;
    let collapsed = false, open = false;
    try { collapsed = localStorage.getItem(KEY) === '1'; } catch { /* no storage: it starts expanded */ }

    const set = (element, name, value) => {
        if (element && element.getAttribute(name) !== value) {
            element.setAttribute(name, value);
        }
    };
    const apply = () => {
        for (const [name, on] of [['af-nav-collapsed', collapsed], ['af-nav-open', open]]) {
            if (root.classList.contains(name) !== on) {
                root.classList.toggle(name, on);
            }
        }
        set(document.querySelector('[data-nav=collapse]'), 'aria-expanded', String(!collapsed));
        set(document.querySelector('[data-nav=menu]'), 'aria-expanded', String(open));
    };

    document.addEventListener('click', event => {
        const action = event.target.closest?.('[data-nav]')?.dataset.nav;
        if (action === 'collapse') {
            collapsed = !collapsed;
            try { localStorage.setItem(KEY, collapsed ? '1' : '0'); } catch { /* lasts for this page */ }
        } else if (action === 'menu') {
            open = !open;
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
        }
    });

    // Going to another page replaces the attributes with those the server sent.
    new MutationObserver(apply).observe(root, { attributes: true, attributeFilter: ['class'] });
    document.addEventListener('DOMContentLoaded', () => {
        apply();
        window.Blazor?.addEventListener('enhancedload', apply);
    });
    apply();
})();

// Which device the page is open on, for the picture of the resources.
window.agentFlowBrowser = () => navigator.userAgent;
