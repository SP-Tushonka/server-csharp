const modal = document.getElementById("components-reconnect-modal");
const retryButton = document.getElementById("components-reconnect-button");
const resumeButton = document.getElementById("components-resume-button");

// Blazor gives up before a restarted server is back
const retryEveryMs = 5000;
let retryTimer = 0;

modal.addEventListener("components-reconnect-state-changed", (event) => {
    stopRetrying();
    switch (event.detail.state) {
        case "show":
            modal.showModal();
            break;
        case "hide":
            modal.close();
            break;
        case "failed":
            retryTimer = setInterval(retryWhenVisible, retryEveryMs);
            break;
        case "rejected":
        case "resume-failed":
            // The server no longer knows this session, which happens after a restart
            location.reload();
            break;
    }
});

retryButton.addEventListener("click", retry);
resumeButton.addEventListener("click", resume);
for (const button of modal.querySelectorAll(".sic-reconnect-reload")) {
    button.addEventListener("click", () => location.reload());
}

function stopRetrying() {
    clearInterval(retryTimer);
    retryTimer = 0;
}

async function retryWhenVisible() {
    if (document.visibilityState === "visible") {
        await retry();
    }
}

async function retry() {
    try {
        // False means the server answered but no longer knows this session
        if (await Blazor.reconnect()) {
            return;
        }

        if (await Blazor.resumeCircuit()) {
            stopRetrying();
            modal.close();
        } else {
            location.reload();
        }
    } catch {
        // The server is still unreachable. The timer tries again.
    }
}

async function resume() {
    try {
        if (!(await Blazor.resumeCircuit())) {
            location.reload();
        }
    } catch {
        modal.classList.replace("components-reconnect-paused", "components-reconnect-resume-failed");
    }
}
