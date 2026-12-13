(() => {
    const root = document.documentElement;
    const themeButton = document.getElementById('themeToggle');
    const themeIcon = document.getElementById('themeIcon');
    const menuButton = document.getElementById('menuToggle');
    const backdrop = document.getElementById('sidebarBackdrop');

    let savedTheme = null;
    try { savedTheme = localStorage.getItem('meditrak-theme'); } catch { /* storage may be unavailable */ }
    const initialTheme = savedTheme === 'dark' || savedTheme === 'light'
        ? savedTheme
        : (window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light');

    function applyTheme(theme) {
        root.setAttribute('data-theme', theme);
        if (themeIcon) themeIcon.textContent = theme === 'dark' ? '☀' : '☾';
        if (themeButton) themeButton.setAttribute('aria-label', theme === 'dark' ? 'Switch to light mode' : 'Switch to dark mode');
        try { localStorage.setItem('meditrak-theme', theme); } catch { /* theme still works for this page */ }
    }
    applyTheme(initialTheme);

    themeButton?.addEventListener('click', () => {
        applyTheme(root.getAttribute('data-theme') === 'dark' ? 'light' : 'dark');
    });

    function setSidebar(open) {
        document.body.classList.toggle('sidebar-open', open);
        menuButton?.setAttribute('aria-expanded', String(open));
    }
    menuButton?.addEventListener('click', () => setSidebar(!document.body.classList.contains('sidebar-open')));
    backdrop?.addEventListener('click', () => setSidebar(false));
    document.addEventListener('keydown', event => {
        if (event.key === 'Escape') setSidebar(false);
    });
    document.querySelectorAll('.sidebar-link').forEach(link => link.addEventListener('click', () => setSidebar(false)));

    // Any form with data-confirm="question" asks before submitting (booking, removing a day or a schedule).
    document.querySelectorAll('form[data-confirm]').forEach(form => {
        form.addEventListener('submit', event => {
            if (!window.confirm(form.dataset.confirm)) event.preventDefault();
        });
    });
})();
