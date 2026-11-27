window.arkTheme = {
    toggle() {
        const theme = document.documentElement.dataset.theme === "light" ? "dark" : "light";
        document.documentElement.dataset.theme = theme;
        try { localStorage.setItem("ark-theme", theme); } catch {}
    }
};
try {
    document.documentElement.dataset.theme = localStorage.getItem("ark-theme") === "light" ? "light" : "dark";
} catch {}

window.arkConsole = { scrollToEnd(element) { if (element) element.scrollTop = element.scrollHeight; } };
