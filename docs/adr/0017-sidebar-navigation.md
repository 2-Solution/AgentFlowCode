# 0017 — Sidebar navigation layout

- Status: Accepted
- Date: 2027-01-01

## Context

The app navigated through a horizontal top bar (`af-topbar` in
`MainLayout.razor`). The catalog had grown (Tasks, Workflows, Inference
Systems, Projects) and the UI backlog asked for a left sidebar with icons,
collapsible on desktop and a hamburger drawer on mobile, plus a visible
logo/wordmark and the application version.

## Decision Drivers

- No external CDN assets or icon fonts — icons and logo are authored
  inline SVG, colored through design tokens (ADR 0009)
- Keep changes in the navigation/layout layer so page content stays
  untouched
- Accessibility: nav landmark, visible focus, `aria-expanded` on both
  toggles, tooltips when labels are hidden

## Decision

- `MainLayout.razor` renders an `af-shell` flex layout: a left `af-sidebar`
  (sticky, token surface + border) and the page content in `.af-main`
  (`.af-container` unchanged). The sidebar holds the logo + "AgentFlowCode"
  wordmark, a `nav` landmark with four `NavLink`s (same routes, same
  `active` classes as before) each with an inline SVG icon, and a footer
  with the version and the collapse toggle.
- **Collapsible on desktop (≥ 768px):** the toggle adds `is-collapsed` —
  the sidebar shrinks to a 72 px icon rail, labels and the wordmark are not
  rendered, collapsed links carry a `title` tooltip. The state persists in
  `localStorage` (`af.sidebar.collapsed`) through the small JS module
  `MainLayout.razor.js`; storage failures degrade to an expanded sidebar.
- **Mobile (< 768px):** the sidebar becomes an off-canvas drawer, opened by
  a hamburger button in an `af-mobilebar`; it closes on backdrop click,
  Escape key or navigating (link click). A new `--overlay` token (dark and
  light) colors the backdrop.
- All sidebar styles live in `MainLayout.razor.css` (scoped, token
  consumers); `app.css` only lost the old top bar rules and gained
  `--overlay`.
- **Version:** `<Version>1.0.0</Version>` in
  `AgentFlowCode.Web.csproj` is the single source; `AppVersion` reads the
  assembly `InformationalVersion` (build metadata after `+` stripped) and
  the footer shows `v<AppVersion.Value>`.
- Both the collapsed-state and the mobile-drawer behaviour are covered by
  bUnit tests (`SidebarNavigationTests`) — JS interop through a registered
  `SetupModule` mock.
