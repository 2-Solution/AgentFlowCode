// AgentFlowCode UI interop: renders Mermaid graphs and keeps the app.css
// theme in sync with the OS color scheme.
window.agentFlow = {
    initialized: false,

    ensureMermaid: function () {
        if (!window.mermaid) {
            return false;
        }
        if (!this.initialized) {
            window.mermaid.initialize({
                startOnLoad: false,
                securityLevel: 'loose',
                theme: 'base',
                themeVariables: {
                    background: '#1a1a1f',
                    primaryColor: '#1a1a1f',
                    primaryTextColor: '#e8e8ea',
                    primaryBorderColor: '#2e2e36',
                    lineColor: '#2e2e36',
                    fontFamily: 'Inter, system-ui, sans-serif',
                    fontSize: '13px'
                },
                flowchart: { curve: 'basis', padding: 12 }
            });
            this.initialized = true;
        }
        return true;
    },

    renderGraph: async function (elementId, code) {
        if (!this.ensureMermaid()) {
            return false;
        }
        var container = document.getElementById(elementId);
        if (!container) {
            return false;
        }
        container.innerHTML = '';
        try {
            var renderId = 'aflow-' + Math.random().toString(36).slice(2);
            var result = await window.mermaid.render(renderId, code);
            container.innerHTML = result.svg;
            return true;
        } catch (e) {
            container.textContent = 'Graph rendering failed: ' + e;
            return false;
        }
    }
};
