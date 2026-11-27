import assert from "node:assert/strict";
import { chromium, request } from "playwright-core";

const baseURL = process.env.ARK_TEST_URL ?? "http://127.0.0.1:5080";
const password = process.env.ARK_TEST_PASSWORD;
assert.ok(password, "Set ARK_TEST_PASSWORD for a disposable manager instance.");
const fixture = "Browser fixture " + Date.now();
const browser = await chromium.launch({
    executablePath: process.env.ARK_TEST_BROWSER,
    channel: process.env.ARK_TEST_BROWSER ? undefined : "msedge",
    headless: true
});
const api = await request.newContext({ baseURL, maxRedirects: 0 });
try {
    assert.equal((await api.get("/api/profiles")).status(), 401);
    assert.equal((await (await api.get("/health")).json()).version, "1.2.0");
    assert.equal((await api.post("/session/login", { form: { password } })).status(), 400);
    const page = await browser.newPage({ viewport: { width: 1440, height: 1080 } });
    const browserErrors = [];
    page.on("pageerror", error => browserErrors.push(error.message));
    await page.goto(baseURL);
    await page.getByLabel("Language", { exact: true }).selectOption("es");
    await page.getByRole("button", { name: "Apply language", exact: true }).click();
    await page.locator('html[lang="es"]').waitFor();
    await page.getByLabel("Contraseña de administrador").fill(password);
    await page.getByRole("button", { name: "Iniciar sesión", exact: true }).click();
    await page.locator('[data-ready="true"]').waitFor();
    await page.getByRole("button", { name: "Ajustes del administrador", exact: true }).click();
    await page.getByLabel("Idioma", { exact: true }).selectOption("pt-BR");
    await page.getByRole("button", { name: "Aplicar idioma", exact: true }).click();
    await page.locator('html[lang="pt-BR"]').waitFor();
    await page.locator('[data-ready="true"]').waitFor();
    await page.getByRole("button", { name: "Configurações do gerenciador", exact: true }).click();
    await page.getByLabel("Idioma", { exact: true }).selectOption("en");
    await page.getByRole("button", { name: "Aplicar idioma", exact: true }).click();
    await page.locator('html[lang="en"]').waitFor();
    await page.locator('[data-ready="true"]').waitFor();
    await page.getByRole("button", { name: "Manager settings", exact: true }).click();
    await page.getByText("Installed version 1.2.0").waitFor();
    await page.getByText("No plug-ins configured.").waitFor();
    await page.getByRole("button", { name: "New profile", exact: true }).click();
    await page.getByLabel("Profile name").fill(fixture);
    await page.getByRole("button", { name: "Save profile" }).click();
    await page.getByRole("heading", { name: fixture }).waitFor();
    assert.equal(await page.getByRole("button", { name: "Start server" }).isDisabled(), true);
    if (process.env.ARK_TEST_PUBLIC_DIRECTORY === "1") {
        await page.getByRole("button", { name: "Check public listing" }).click();
        await page.getByText("Steam has no ARK listing for this address and query port.").waitFor();
    }
    if (process.env.ARK_TEST_SCREENSHOT)
        await page.screenshot({ path: process.env.ARK_TEST_SCREENSHOT, fullPage: true });

    await page.getByRole("button", { name: "Configuration", exact: true }).click();
    await page.getByLabel("Raw editor").check();
    const originalIni = "; keep this comment\n[ServerSettings]\nUnknownFixtureSetting=kept\n";
    await page.getByLabel("INI contents").fill(originalIni);
    await page.getByRole("button", { name: "Save configuration" }).click();
    await page.getByText("Configuration saved.").waitFor();
    await page.getByLabel("Raw editor").uncheck();
    await page.getByLabel("Find setting").fill("RCON");
    assert.ok(await page.getByLabel("RCON Port", { exact: true }).isDisabled());
    await page.getByLabel("Find setting").fill("Auto Save Period Minutes");
    assert.equal(await page.getByLabel("Auto Save Period Minutes", { exact: true }).getAttribute("min"), "1");
    assert.equal(await page.getByLabel("Auto Save Period Minutes", { exact: true }).getAttribute("max"), "720");
    await page.getByLabel("Find setting").fill("RCON Enabled");
    await page.getByLabel("RCON Enabled").selectOption("True");
    await page.getByRole("button", { name: "Save configuration" }).click();
    await page.getByText("Configuration saved.").waitFor();
    await page.getByLabel("Raw editor").check();
    const edited = await page.getByLabel("INI contents").inputValue();
    assert.ok(edited.includes(originalIni));
    assert.ok(edited.includes("RCONEnabled=True"));

    await page.locator("summary").filter({ hasText: "Import settings from an ASM profile" }).click();
    await page.getByLabel("ASM profile file").setInputFiles({
        name: "fixture.profile",
        mimeType: "application/json",
        buffer: Buffer.from(JSON.stringify({
            ProfileName: "Old fixture", EnablePVP: true, EnableDifficultyOverride: false, OverrideOfficialDifficulty: 10
        }))
    });
    await page.getByText(/Imported \d+ ASM settings/).waitFor();
    const migrationDraft = await page.getByLabel("INI contents").inputValue();
    assert.ok(migrationDraft.includes("ServerPVE=False") && migrationDraft.includes("UnknownFixtureSetting=kept"));
    assert.ok(!migrationDraft.includes("OverrideOfficialDifficulty"));

    await page.locator("summary").filter({ hasText: "Gameplay presets" }).click();
    await page.getByLabel("Preset name").fill("Fixture gameplay");
    await page.getByLabel("INI contents").fill(originalIni + "TamingSpeedMultiplier=5\n");
    await page.getByRole("button", { name: "Save draft as preset" }).click();
    await page.getByText("Gameplay preset saved.").waitFor();
    await page.getByLabel("INI contents").fill(edited);
    await page.getByRole("button", { name: "Apply to draft" }).click();
    await page.getByText("Preset applied to the draft.", { exact: false }).waitFor();
    const presetDraft = await page.getByLabel("INI contents").inputValue();
    assert.ok(presetDraft.includes("TamingSpeedMultiplier=5"));
    assert.ok(presetDraft.includes("RCONEnabled=True"));

    await page.getByLabel("Configuration file").selectOption("Game");
    await page.getByLabel("ASM profile file").setInputFiles({
        name: "advanced.profile",
        mimeType: "application/json",
        buffer: Buffer.from(JSON.stringify({
            ProfileName: "Advanced fixture",
            ConfigOverrideItemCraftingCosts: [{
                ItemClassString: "PrimalItemResource_Stone_C",
                BaseCraftingResourceRequirements: [{
                    ResourceItemTypeString: "PrimalItemResource_Flint_C", BaseResourceRequirement: 3, CraftingRequireExactResourceType: true
                }]
            }],
            PerLevelStatsMultiplier_Player: [1.5],
            OverrideMaxExperiencePointsPlayer: { HasValue: true, Value: 34 },
            EnableLevelProgressions: true,
            PlayerLevels: [{ XPRequired: 10, EngramPoints: 2 }, { XPRequired: 30, EngramPoints: 3 }],
            PGM_Enabled: true,
            PGM_Name: "FixtureWorld",
            PGM_Terrain: { MapSeed: 22, WaterFrequency: 1.25, TerrainScaleMultiplier: { X: 1, Y: 2, Z: 3 } },
            CustomGameSettings: [{ SectionName: "Fixture", SectionItems: [{ ItemKey: "CustomSetting", ItemValue: "Retained" }] }]
        }))
    });
    await page.getByText(/Imported \d+ ASM settings/).waitFor();
    const advanced = await page.getByLabel("INI contents").inputValue();
    assert.ok(advanced.includes('BaseCraftingResourceRequirements=((ResourceItemTypeString="PrimalItemResource_Flint_C",BaseResourceRequirement=3,bCraftingRequireExactResourceType=True))'));
    assert.ok(advanced.includes("ExperiencePointsForLevel[1]=30"));
    assert.ok(advanced.includes("OverrideMaxExperiencePointsPlayer=34"));
    assert.ok(advanced.includes("OverridePlayerLevelEngramPoints=3"));
    assert.ok(advanced.includes("PerLevelStatsMultiplier_Player[0]=1.5"));
    assert.ok(advanced.includes("PGTerrainPropertiesString=MapSeed=22;Water Frequency=1.25;TerrainScaleMultiplier=(X=1,Y=2,Z=3)"));
    assert.ok(advanced.includes("[Fixture]\nCustomSetting=Retained"));

    if (process.env.ARK_TEST_GAME_DATA === "1") {
        await page.getByLabel("Raw editor").uncheck();
        await page.getByLabel("Configuration file").selectOption("Game");
        await page.getByLabel("Game overrides").check();
        await page.getByLabel("Override type").selectOption("ConfigOverrideItemMaxQuantity");
        await page.locator("summary").filter({ hasText: "Procedural terrain" }).click();
        assert.equal(await page.getByLabel("Terrain value").inputValue(), "22");
        await page.getByLabel("Terrain value").fill("46");
        await page.getByLabel("Terrain value").press("Tab");
        await page.getByRole("button", { name: "Add rule", exact: true }).click();
        await page.getByRole("button", { name: "Find in catalog" }).click();
        await page.getByRole("searchbox", { name: "Find items" }).fill("PrimalItemResource_Stone_C");
        await page.getByLabel("Catalog results").selectOption("PrimalItemResource_Stone_C");
        await page.getByRole("button", { name: "Edit nested values" }).click();
        await page.getByRole("textbox", { name: "MaxItemQuantity" }).fill("1234");
        await page.getByRole("button", { name: "Apply nested values" }).click();
        await page.getByRole("button", { name: "Apply rule", exact: true }).click();
        await page.getByText(/ItemClassString="PrimalItemResource_Stone_C".*MaxItemQuantity=1234/).waitFor();
    }

    await page.getByRole("button", { name: "Players and tribes", exact: true }).click();
    await page.getByRole("heading", { name: "Saved players and tribes" }).waitFor();
    await page.getByRole("heading", { name: "Tribes", exact: true }).waitFor();
    await page.getByLabel("Steam account IDs").fill("76561198000000001");
    await page.getByRole("button", { name: "Save access list" }).click();
    await page.getByText("Access list saved.").waitFor();
    await page.getByLabel("Access list", { exact: true }).selectOption("exclusive");
    await page.getByText("Enable the exclusive join flag", { exact: false }).waitFor();
    assert.equal(await page.getByLabel("Steam account IDs").inputValue(), "");
    await page.getByLabel("Access list", { exact: true }).selectOption("administrators");
    await page.waitForFunction(() => Array.from(document.querySelectorAll("textarea")).some(editor => editor.value.trim() === "76561198000000001"));
    await page.getByRole("button", { name: "Metrics", exact: true }).click();
    await page.getByText("Readings appear after the game process has been sampled.").waitFor();

    await page.getByRole("button", { name: "Mods", exact: true }).click();
    await page.getByLabel("Workshop IDs").fill("123456,654321");
    await page.getByRole("button", { name: "Save load order" }).click();
    await page.getByText("Mod load order saved.").waitFor();
    assert.equal(await page.getByRole("row").count(), 3);

    await page.getByRole("button", { name: "Backups", exact: true }).click();
    await page.getByRole("button", { name: "Create backup" }).click();
    await page.getByRole("button", { name: "Restore all", exact: true }).waitFor();
    await page.getByRole("button", { name: "Restore world", exact: true }).waitFor();
    if (process.env.ARK_TEST_GAME_DATA === "1") {
        await page.getByRole("button", { name: "Game data", exact: true }).click();
        await page.getByRole("searchbox", { name: "Search" }).fill("PrimalItemResource_Stone_C");
        await page.getByText("PrimalItemResource_Stone_C", { exact: true }).waitFor();
        await page.locator("summary").filter({ hasText: "Manage catalog files" }).click();
        await page.getByLabel("Import .gamedata file").setInputFiles({
            name: "browser-catalog.gamedata",
            mimeType: "application/json",
            buffer: Buffer.from(JSON.stringify({ Items: [{ ClassName: "BrowserFixture_C", Name: "Browser catalog item" }] }))
        });
        await page.getByText("Catalog imported.").waitFor();
        await page.getByRole("searchbox", { name: "Search" }).fill("BrowserFixture_C");
        await page.getByText("Browser catalog item", { exact: true }).waitFor();
        await page.getByRole("button", { name: "Remove browser-catalog.gamedata", exact: true }).click();
        await page.getByRole("button", { name: "Confirm removal", exact: true }).click();
        await page.getByText("No matching game data.").waitFor();
    }

    await page.getByRole("button", { name: "Scheduler", exact: true }).click();
    await page.getByRole("button", { name: "Add schedule" }).click();
    await page.getByText("Schedule saved.").waitFor();
    await page.getByRole("button", { name: "Remove", exact: true }).click();

    const cookies = await page.context().storageState();
    const authenticated = await request.newContext({ baseURL, storageState: cookies, maxRedirects: 0 });
    assert.equal((await authenticated.get("/api/profiles")).status(), 200);
    assert.equal((await authenticated.post("/api/profiles", { data: { name: "missing CSRF" } })).status(), 400);
    const saved = (await (await authenticated.get("/api/profiles")).json()).find(profile => profile.name === fixture);
    assert.ok(saved);
    const profileUrl = "/api/profiles/" + saved.id;

    await page.getByRole("button", { name: "Switch theme" }).click();
    await page.waitForFunction(() => document.documentElement.dataset.theme === "light");
    await page.setViewportSize({ width: 390, height: 844 });
    const measures = await page.evaluate(() => ({ page: document.documentElement.scrollWidth, viewport: innerWidth }));
    assert.ok(measures.page <= measures.viewport, JSON.stringify(measures));
    if (process.env.ARK_TEST_MOBILE_SCREENSHOT)
        await page.screenshot({ path: process.env.ARK_TEST_MOBILE_SCREENSHOT, fullPage: true });
    await page.getByRole("button", { name: "Sign out", exact: true }).click();
    await page.getByLabel("Administrator password").waitFor();
    assert.deepEqual(browserErrors, []);
    await authenticated.dispose();

    const login = await api.get("/login");
    const loginToken = /name="__RequestVerificationToken" value="([^"]+)"/.exec(await login.text())?.[1];
    const backendSession = await api.post("/session/login", { form: { __RequestVerificationToken: loginToken, password } });
    assert.equal(backendSession.status(), 302);
    const detachedHeaders = { RequestVerificationToken: (await (await api.get("/api/token")).json()).token };
    await page.close();
    const job = await api.post(profileUrl + "/schedules", { headers: detachedHeaders, data: {
        operation: "Backup", intervalMinutes: 60, firstRun: new Date(Date.now() + 2500).toISOString()
    } });
    assert.equal(job.status(), 200);
    const jobId = (await job.json()).id;
    const until = Date.now() + 25_000;
    let outcome;
    while (Date.now() < until) {
        const schedules = await (await api.get(profileUrl + "/schedules")).json();
        outcome = schedules.find(schedule => schedule.id === jobId)?.result;
        if (outcome === "Completed") break;
        await new Promise(resolve => setTimeout(resolve, 1000));
    }
    assert.equal(outcome, "Completed");
    assert.equal((await (await api.get(profileUrl + "/backups")).json()).length, 2);
    assert.equal((await api.delete(profileUrl + "/schedules/" + jobId, { headers: detachedHeaders })).status(), 204);

    console.log("Authenticated browser, API, CSRF, configuration, mods, backup, scheduler, theme and mobile checks passed.");
} finally {
    await api.dispose();
    await browser.close();
}




