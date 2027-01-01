// The colours (issue #85). Loaded in the head: they stand before the first paint.
// Nothing chosen: those of AgentFlow Code, light or dark as the system is.
(() => {
    const KEY = 'af.theme', root = document.documentElement, light = matchMedia('(prefers-color-scheme: light)');
    const chosen = () => { try { return localStorage.getItem(KEY); } catch { return null; } };
    const apply = () => {
        const theme = ['light', 'dark'].includes(chosen()) ? chosen() : 'code';
        const scheme = theme === 'code' ? (light.matches ? 'light' : 'dark') : theme;
        for (const [name, value] of [['data-theme', theme], ['data-scheme', scheme]]) {
            if (root.getAttribute(name) !== value) { root.setAttribute(name, value); }
        }
    };
    window.agentFlowTheme = {
        get: () => root.getAttribute('data-theme'),
        set: theme => { try { localStorage.setItem(KEY, theme); } catch { /* it holds for this page */ } apply(); },
    };
    light.addEventListener('change', apply);
    addEventListener('storage', event => event.key === KEY && apply()); // Chosen in another window.
    new MutationObserver(apply).observe(root, { attributes: true, attributeFilter: ['data-theme', 'data-scheme'] }); // The next page comes without them.
    apply();
})();
