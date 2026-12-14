const pinsKey = "sic-pinned-mod-pages";

export function getPins() {
    try {
        const value = JSON.parse(localStorage.getItem(pinsKey) ?? "[]");
        return Array.isArray(value) ? value.filter((pin) => typeof pin === "string") : [];
    } catch {
        return [];
    }
}

export function setPins(pins) {
    try {
        localStorage.setItem(pinsKey, JSON.stringify(pins));
    } catch {
        // Browsers can block storage. The pins then last until the page reloads.
    }
}
