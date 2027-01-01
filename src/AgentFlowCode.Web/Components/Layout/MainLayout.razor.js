// Collapse persistence for the sidebar (issue #4): a single boolean in
// localStorage, read on first render and written on every toggle. Storage
// failures (privacy modes, disabled storage) degrade to an expanded sidebar.

export function getSidebarCollapsed() {
    try {
        return localStorage.getItem("af.sidebar.collapsed") === "1";
    } catch {
        return false;
    }
}

export function setSidebarCollapsed(collapsed) {
    try {
        localStorage.setItem("af.sidebar.collapsed", collapsed ? "1" : "0");
    } catch {
        // Ignore: the in-session state is already applied.
    }
}
