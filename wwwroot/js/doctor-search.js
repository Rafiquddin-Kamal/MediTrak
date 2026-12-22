// F4 doctor search page. Convenience only: the server validates every filter and re-checks the slot when booking.
// (The "Book Dr. X on ...?" question comes from the shared data-confirm handler in app.js, which runs first.)
(() => {
    // Leave empty filters out of the URL, so a search reads ?Specialty=Cardiology instead of ?Specialty=Cardiology&HospitalId=&MaxFee=&Date=.
    const search = document.getElementById('doctor-search-form');
    if (search) {
        search.addEventListener('submit', () => {
            search.querySelectorAll('input[name], select[name]').forEach(field => {
                if (field.value.trim() === '') field.disabled = true;
            });
        });
        // If the user comes back with the browser's Back button, the fields must be usable again.
        window.addEventListener('pageshow', () => {
            search.querySelectorAll('[disabled]').forEach(field => { field.disabled = false; });
        });
    }

    // Stop double clicks once a booking is confirmed: one click books one slot.
    document.querySelectorAll('form.book-earliest-form').forEach(form => {
        form.addEventListener('submit', event => {
            if (event.defaultPrevented) return; // the patient said "Cancel" to the confirmation
            document.querySelectorAll('form.book-earliest-form button[type="submit"]').forEach(button => {
                button.disabled = true;
            });
            const pressed = form.querySelector('button[type="submit"]');
            if (pressed) pressed.textContent = 'Booking…';
        });
    });
})();
