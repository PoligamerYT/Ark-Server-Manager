import assert from "node:assert/strict";
import { chromium } from "playwright-core";

const baseURL = "http://127.0.0.1:5080";
const password = process.env.ARK_TEST_PASSWORD;
const previous = process.env.ARK_TEST_PREVIOUS;
const current = process.env.ARK_TEST_CURRENT;
assert.ok(password && previous && current, "Set the disposable service credentials and test versions.");

const browser = await chromium.launch({ headless: true, executablePath: process.env.ARK_TEST_BROWSER });
try {
    const page = await browser.newPage({ baseURL });
    page.on("dialog", dialog => dialog.accept());
    await page.goto("/");
    await page.getByLabel("Administrator password").fill(password);
    await page.getByRole("button", { name: "Sign in", exact: true }).click();
    await page.locator('[data-ready="true"]').waitFor();
    assert.equal((await (await page.request.get("/health")).json()).version, previous);
    const csrf = (await (await page.request.get("/api/token")).json()).token;
    const created = await page.request.post("/api/profiles", {
        headers: { RequestVerificationToken: csrf },
        data: { name: "Native release verification" }
    });
    assert.ok(created.ok(), "Could not persist the test profile.");
    const readProfiles = async () => (await (await page.request.get("/api/profiles")).json())
        .map(profile => ({ tekWrapperInstallPending: false, ...profile }));
    const saved = await readProfiles();
    assert.ok(saved.some(profile => profile.name === "Native release verification"));
    const waitForUpdateHistory = (phase, version) => page.waitForFunction(async expected => {
        try {
            const response = await fetch("/api/manager-update", { cache: "no-store" });
            if (!response.ok) return false;
            const { history } = await response.json();
            return history[0]?.phase === expected.phase && history[0]?.version === expected.version;
        } catch {
            return false;
        }
    }, { phase, version }, { polling: 250, timeout: 60_000 });

    await page.getByRole("button", { name: "Manager settings", exact: true }).click();
    await page.getByRole("button", { name: "Check for updates", exact: true }).click();
    await page.getByRole("link", { name: `GitHub release ${current}` }).waitFor();
    await page.getByRole("button", { name: "Update now", exact: true }).click();
    await page.getByText(`Installed version ${current}`, { exact: true }).waitFor({ timeout: 180_000 });
    assert.deepEqual(await readProfiles(), saved);
    await waitForUpdateHistory("Completed", current);

    await page.getByRole("button", { name: "Roll back panel binaries", exact: true }).click();
    await page.getByText(`Installed version ${previous}`, { exact: true }).waitFor({ timeout: 120_000 });
    assert.deepEqual(await readProfiles(), saved);
    await waitForUpdateHistory("Rolled back", previous);
    console.log(`Verified native browser update ${previous} to ${current} and rollback with the same profile and session.`);
} finally {
    await browser.close();
}
