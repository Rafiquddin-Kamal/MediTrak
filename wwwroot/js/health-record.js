// F8 – Health record pages (vanilla JS + Bootstrap).
// Everything here is convenience only: the server validates every rule again.
(() => {
    'use strict';

    // Bootstrap-styled HTML5 validation before submit.
    document.querySelectorAll('form.needs-validation').forEach((form) => {
        form.addEventListener('submit', (event) => {
            if (!form.checkValidity()) {
                event.preventDefault();
                event.stopPropagation();
            }
            form.classList.add('was-validated');
        });
    });

    // Ask before marking a history entry as resolved.
    document.querySelectorAll('form[data-confirm]').forEach((form) => {
        form.addEventListener('submit', (event) => {
            if (!window.confirm(form.dataset.confirm)) {
                event.preventDefault();
            }
        });
    });

    // Open the tab named in the URL (#visits, #history) and keep the URL in step with the open tab.
    const tabButtons = document.querySelectorAll('[data-bs-toggle="tab"]');
    if (tabButtons.length && window.bootstrap) {
        if (window.location.hash) {
            const target = document.querySelector(`[data-bs-target="${window.location.hash}"]`);
            if (target) {
                window.bootstrap.Tab.getOrCreateInstance(target).show();
            }
        }
        tabButtons.forEach((button) => {
            button.addEventListener('shown.bs.tab', (event) => {
                history.replaceState(null, '', event.target.dataset.bsTarget);
            });
        });
    }

    // Live BMI preview on the visit form.
    const weight = document.getElementById('WeightKg');
    const height = document.getElementById('HeightCm');
    const bmiOut = document.getElementById('bmiPreview');
    if (weight && height && bmiOut) {
        const updateBmi = () => {
            const kg = parseFloat(weight.value);
            const cm = parseFloat(height.value);
            bmiOut.textContent = kg > 0 && cm > 0 ? (kg / Math.pow(cm / 100, 2)).toFixed(1) : '—';
        };
        weight.addEventListener('input', updateBmi);
        height.addEventListener('input', updateBmi);
        updateBmi();
    }

    // ICD-10 codes are stored upper-case.
    const icd = document.getElementById('DiagnosisCode');
    if (icd) {
        icd.addEventListener('blur', () => {
            icd.value = icd.value.trim().toUpperCase();
        });
    }

    // Severity and reaction only apply to allergies.
    const type = document.getElementById('Type');
    if (type) {
        const severity = document.getElementById('Severity');
        const toggleAllergyFields = () => {
            const isAllergy = type.value === 'Allergy';
            document.querySelectorAll('[data-allergy-only]').forEach((el) => el.classList.toggle('d-none', !isAllergy));
            if (severity) {
                severity.required = isAllergy;
            }
        };
        type.addEventListener('change', toggleAllergyFields);
        toggleAllergyFields();
    }
})();
