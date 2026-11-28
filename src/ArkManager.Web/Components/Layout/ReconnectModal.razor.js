// Set up event handlers
const reconnectModal = document.getElementById("components-reconnect-modal");
reconnectModal.addEventListener("components-reconnect-state-changed", handleReconnectStateChanged);

const retryButton = document.getElementById("components-reconnect-button");
retryButton.addEventListener("click", retry);

const resumeButton = document.getElementById("components-resume-button");
resumeButton.addEventListener("click", resume);

const updateKey = "ark-panel-update";
let updatePoll;
window.arkPanelUpdate = {
    watch(version) {
        sessionStorage.setItem(updateKey, String(Date.now()));
        clearInterval(updatePoll);
        updatePoll = setInterval(async () => {
            if (Date.now() - Number(sessionStorage.getItem(updateKey)) >= 10 * 60 * 1000) {
                window.arkPanelUpdate.clear();
                return;
            }
            try {
                const health = await fetch("/health", { cache: "no-store", signal: AbortSignal.timeout(2500) });
                if (!health.ok || (await health.json()).version === version) return;
                const response = await fetch("/api/manager-update", { cache: "no-store", signal: AbortSignal.timeout(2500) });
                if (!response.ok) return;
                const { status, history } = await response.json();
                if (status && ["Completed", "Rolled back"].includes(status.phase) && history?.[0]?.at === status.at)
                    reloadPanel();
            } catch { /* The supervisor is restarting the panel. */ }
        }, 1500);
    },
    clear() {
        clearInterval(updatePoll);
        sessionStorage.removeItem(updateKey);
    }
};

function reloadPanel() {
    const started = Number(sessionStorage.getItem(updateKey));
    if (started > 0 && Date.now() - started < 10 * 60 * 1000) {
        window.arkPanelUpdate.clear();
        location.replace("/?updates=true");
    } else location.reload();
}

function handleReconnectStateChanged(event) {
    if (event.detail.state === "show") {
        reconnectModal.showModal();
    } else if (event.detail.state === "hide") {
        reconnectModal.close();
    } else if (event.detail.state === "failed") {
        document.addEventListener("visibilitychange", retryWhenDocumentBecomesVisible);
    } else if (event.detail.state === "rejected") {
        reloadPanel();
    }
}

async function retry() {
    document.removeEventListener("visibilitychange", retryWhenDocumentBecomesVisible);

    try {
        // Reconnect will asynchronously return:
        // - true to mean success
        // - false to mean we reached the server, but it rejected the connection (e.g., unknown circuit ID)
        // - exception to mean we didn't reach the server (this can be sync or async)
        const successful = await Blazor.reconnect();
        if (!successful) {
            // We have been able to reach the server, but the circuit is no longer available.
            // We'll reload the page so the user can continue using the app as quickly as possible.
            const resumeSuccessful = await Blazor.resumeCircuit();
            if (!resumeSuccessful) {
                reloadPanel();
            } else {
                reconnectModal.close();
            }
        }
    } catch (err) {
        // We got an exception, server is currently unavailable
        document.addEventListener("visibilitychange", retryWhenDocumentBecomesVisible);
    }
}

async function resume() {
    try {
        const successful = await Blazor.resumeCircuit();
        if (!successful) {
            reloadPanel();
        }
    } catch {
        reconnectModal.classList.replace("components-reconnect-paused", "components-reconnect-resume-failed");
    }
}

async function retryWhenDocumentBecomesVisible() {
    if (document.visibilityState === "visible") {
        await retry();
    }
}
