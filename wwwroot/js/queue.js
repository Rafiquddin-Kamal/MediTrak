(() => {
    const root = document.getElementById("patientQueueStatus");
    if (!root) return;

    const renderEmpty = () => {
        root.innerHTML = '<div class="empty-state"><div class="empty-state-icon">◷</div><h3>No token for today</h3><p>Your receptionist has not checked you in yet.</p></div>';
    };

    const renderTokenShell = () => {
        root.innerHTML = '<div class="section-heading"><div><h2>Token #<span id="queueTokenNumber"></span></h2><p id="queueDoctorName"></p></div><span class="status-pill" id="queueStatus"></span></div>' +
            '<div class="row g-3"><div class="col-md-4"><div class="dashboard-card"><span class="text-muted">People ahead</span><div class="display-6 fw-semibold" id="queuePosition"></div></div></div>' +
            '<div class="col-md-4"><div class="dashboard-card"><span class="text-muted">Estimated wait</span><div class="display-6 fw-semibold"><span id="queueWait"></span> <small class="fs-6">min</small></div></div></div>' +
            '<div class="col-md-4"><div class="dashboard-card"><span class="text-muted">Priority</span><div class="fs-4 fw-semibold" id="queuePriority"></div></div></div></div>' +
            '<p class="text-muted mt-3 mb-0">Stay nearby. This page updates automatically while your queue is active.</p>';
    };

    const refresh = async () => {
        try {
            const response = await fetch("/Queue/Status", {
                headers: { "Accept": "application/json" },
                cache: "no-store",
                credentials: "same-origin"
            });
            if (!response.ok) return;
            const data = await response.json();
            if (!data.hasToken) {
                renderEmpty();
                return;
            }
            if (!document.getElementById("queueTokenNumber")) renderTokenShell();

            document.getElementById("queueTokenNumber").textContent = data.tokenNumber;
            document.getElementById("queueDoctorName").textContent = `With ${data.doctorName}`;
            document.getElementById("queueStatus").textContent = data.status;
            document.getElementById("queuePosition").textContent = data.position === 0 ? "Next" : data.position;
            document.getElementById("queueWait").textContent = data.estimatedWaitMinutes;
            document.getElementById("queuePriority").textContent = data.isEmergency ? "Emergency" : "Regular";
        } catch {
            // Keep the last server-confirmed status visible after a temporary network error.
        }
    };

    refresh();
    window.setInterval(refresh, 15000);
})();
