// F2 booking page: stop double clicks once a booking is confirmed. The server re-checks everything.
// (The "are you sure?" question comes from the shared data-confirm handler in app.js, which runs first.)
(() => {
    document.querySelectorAll('form.slot-form').forEach(form => {
        form.addEventListener('submit', event => {
            if (event.defaultPrevented) return;
            document.querySelectorAll('form.slot-form button[type="submit"]').forEach(button => { button.disabled = true; });
        });
    });
})();
