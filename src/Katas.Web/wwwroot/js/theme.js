// Theme toggle. Deliberately plain JS with no Blazor dependency so it works on
// statically-rendered pages and before the SignalR circuit connects.
(function () {
    var KEY = 'katas-theme';

    function systemPref() {
        return window.matchMedia && window.matchMedia('(prefers-color-scheme: light)').matches
            ? 'light' : 'dark';
    }

    function stored() {
        try { return localStorage.getItem(KEY); } catch (e) { return null; }
    }

    function current() {
        return document.documentElement.getAttribute('data-theme') || stored() || systemPref();
    }

    function apply(theme) {
        document.documentElement.setAttribute('data-theme', theme);
        try { localStorage.setItem(KEY, theme); } catch (e) { /* private mode */ }
        document.querySelectorAll('[data-theme-toggle]').forEach(function (btn) {
            var light = theme === 'light';
            btn.setAttribute('aria-pressed', String(light));
            btn.setAttribute('title', light ? 'Switch to dark theme' : 'Switch to light theme');
            btn.setAttribute('aria-label', light ? 'Switch to dark theme' : 'Switch to light theme');
        });
    }

    window.katasTheme = {
        toggle: function () { apply(current() === 'light' ? 'dark' : 'light'); },
        sync: function () { apply(current()); }
    };

    // Blazor swaps the DOM on navigation; re-label the button each time.
    document.addEventListener('DOMContentLoaded', window.katasTheme.sync);
    if (window.Blazor) { document.addEventListener('enhancedload', window.katasTheme.sync); }
})();
