(() => {
    const root = document.documentElement;
    const editions = new Set(document.querySelector('meta[name="ark-editions"]').content.split(" "));
    const defaults = { edition: "default", background: 80, transparency: 14, dim: 22, character: true, animation: false };
    const legacyKey = "ark-theme";
    const preferencesKey = "ark-edition-preferences";
    let mode = "dark";
    let preferences = { ...defaults };

    const read = key => {
        try { return localStorage.getItem(key); } catch { return null; }
    };
    const write = (key, value) => {
        try { localStorage.setItem(key, value); } catch { /* This tab can still be themed. */ }
    };
    const number = (value, fallback, max) =>
        Number.isFinite(value) ? Math.min(max, Math.max(0, Math.round(value))) : fallback;
    const normalize = value => ({
        edition: editions.has(value?.edition) ? value.edition : defaults.edition,
        background: number(value?.background, defaults.background, 100),
        transparency: number(value?.transparency, defaults.transparency, 35),
        dim: number(value?.dim, defaults.dim, 70),
        character: typeof value?.character === "boolean" ? value.character : defaults.character,
        animation: typeof value?.animation === "boolean" ? value.animation : defaults.animation
    });

    function paint() {
        root.dataset.theme = mode;
        if (preferences.edition === "default") {
            delete root.dataset.edition;
            delete root.dataset.character;
            delete root.dataset.editionMotion;
        } else {
            root.dataset.edition = preferences.edition;
            root.dataset.character = String(preferences.character);
            root.dataset.editionMotion = String(preferences.animation);
        }
        root.style.setProperty("--theme-background-opacity", preferences.background / 100);
        root.style.setProperty("--theme-panel-opacity", `${100 - preferences.transparency}%`);
        root.style.setProperty("--theme-dim", preferences.dim / 100);
    }

    function apply(value) {
        preferences = normalize(value);
        paint();
        write(preferencesKey, JSON.stringify(preferences));
        return { ...preferences };
    }

    function restore() {
        mode = read(legacyKey) === "light" ? "light" : "dark";
        try { preferences = normalize(JSON.parse(read(preferencesKey))); }
        catch { preferences = { ...defaults }; }
        paint();
    }

    window.arkTheme = {
        get: () => ({ ...preferences }),
        select: edition => apply({ ...preferences, edition }),
        update: (key, value) => apply({ ...preferences, [key]: value }),
        reset() {
            mode = "dark";
            write(legacyKey, mode);
            return apply(defaults);
        },
        toggle() {
            if (preferences.edition !== "default")
                return apply({ ...preferences, edition: "default" });
            mode = mode === "light" ? "dark" : "light";
            write(legacyKey, mode);
            paint();
        }
    };

    restore();
})();

window.arkConsole = { scrollToEnd(element) { if (element) element.scrollTop = element.scrollHeight; } };
