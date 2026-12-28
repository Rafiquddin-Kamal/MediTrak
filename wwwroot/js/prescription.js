// F17: adds and removes medicine rows. Convenience only; the server checks everything again.
(() => {
    const list = document.getElementById('items');
    const add = document.getElementById('addItem');
    const maxItems = 20;
    const rows = () => [...list.querySelectorAll('[data-item]')];

    // The server reads Items[0], Items[1]... and stops at a gap, so renumber after every change.
    const renumber = () => {
        rows().forEach((row, index) => row.querySelectorAll('[name],[for],[id],[data-valmsg-for]').forEach(el => {
            for (const attribute of ['name', 'for', 'id', 'data-valmsg-for']) {
                const value = el.getAttribute(attribute);
                if (value) el.setAttribute(attribute, value.replace(/Items\[\d+\]/, `Items[${index}]`).replace(/Items_\d+__/, `Items_${index}__`));
            }
        }));
        add.disabled = rows().length >= maxItems;
    };

    const clear = row => row.querySelectorAll('input:not([type=hidden]),select').forEach(el => { el.value = ''; });

    add.addEventListener('click', () => {
        const copy = rows()[0].cloneNode(true);
        clear(copy);
        copy.querySelectorAll('.text-danger').forEach(el => { el.textContent = ''; });
        list.append(copy);
        renumber();
        copy.querySelector('select').focus();
    });

    list.addEventListener('click', event => {
        const button = event.target.closest('[data-remove]');
        if (!button) return;
        const row = button.closest('[data-item]');
        if (rows().length === 1) clear(row); else row.remove();
        renumber();
    });
})();
