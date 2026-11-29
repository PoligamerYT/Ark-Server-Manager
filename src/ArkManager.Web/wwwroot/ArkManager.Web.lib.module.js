export function afterWebStarted(blazor) {
    blazor.addEventListener("enhancedload", () => {
        window.arkTheme?.repaint();
        window.arkWorkshopBiographies?.();
    });
}
