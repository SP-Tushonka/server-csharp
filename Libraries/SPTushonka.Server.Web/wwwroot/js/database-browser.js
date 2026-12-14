const widthKey = "spt-database-details-width";
const minWidth = 380;
const minTableWidth = 640;

// Rows outside the view are not in the DOM, so the position is worked out from the row height
export function scrollToRow(container, index, attempt = 0) {
    const scroller = container?.querySelector(".mud-table-container");
    const row = scroller?.querySelector("tbody tr.mud-table-row");
    if (!scroller || !row) {
        // A freshly loaded table renders its first rows a few frames after Blazor reports the render done
        if (attempt < 30) {
            requestAnimationFrame(() => scrollToRow(container, index, attempt + 1));
        }

        return;
    }

    // offsetHeight is rounded, which would scroll to the wrong row after a few thousand rows
    scroller.scrollTop = Math.max(0, index * row.getBoundingClientRect().height - scroller.clientHeight / 2);
}

export function initResize(handle, workspace) {
    if (!handle || !workspace || handle.dataset.ready) {
        return;
    }

    handle.dataset.ready = "true";

    const clamp = (width) => Math.round(Math.min(Math.max(width, minWidth), workspace.clientWidth - minTableWidth));
    const apply = (width) => {
        const clamped = clamp(width);
        workspace.style.setProperty("--database-details-width", `${clamped}px`);
        handle.setAttribute("aria-valuenow", String(clamped));
        return clamped;
    };
    const save = (width) => {
        try {
            localStorage.setItem(widthKey, String(width));
        } catch {
            // Browsers can block storage. The width then lasts until the page reloads.
        }
    };

    let stored = 0;
    try {
        stored = Number(localStorage.getItem(widthKey)) || 0;
    } catch {
        stored = 0;
    }

    if (stored > 0) {
        apply(stored);
    }

    handle.addEventListener("pointerdown", (event) => {
        event.preventDefault();
        handle.setPointerCapture(event.pointerId);
        const right = workspace.getBoundingClientRect().right;

        const move = (moveEvent) => save(apply(right - moveEvent.clientX));
        const up = () => {
            handle.removeEventListener("pointermove", move);
            handle.removeEventListener("pointerup", up);
        };

        handle.addEventListener("pointermove", move);
        handle.addEventListener("pointerup", up);
    });

    handle.addEventListener("keydown", (event) => {
        if (event.key !== "ArrowLeft" && event.key !== "ArrowRight") {
            return;
        }

        event.preventDefault();
        const current = workspace.querySelector(".database-details-panel")?.getBoundingClientRect().width ?? minWidth;
        save(apply(current + (event.key === "ArrowLeft" ? 40 : -40)));
    });
}
