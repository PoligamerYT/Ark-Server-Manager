import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { mkdir, readFile, writeFile } from "node:fs/promises";
import { createServer } from "node:net";
import { join } from "node:path";
import { chromium, request } from "playwright-core";

const baseURL = process.env.ARK_TEST_URL ?? "http://127.0.0.1:5080";
const password = process.env.ARK_TEST_PASSWORD;
assert.ok(password, "Set ARK_TEST_PASSWORD for a disposable manager instance.");
const fixture = "Browser fixture " + Date.now();
const gameplayPreset = "Fixture gameplay " + Date.now();
const browser = await chromium.launch({
    executablePath: process.env.ARK_TEST_BROWSER,
    channel: process.env.ARK_TEST_BROWSER ? undefined : "msedge",
    headless: true
});
const api = await request.newContext({ baseURL, maxRedirects: 0 });
try {
    assert.equal((await api.get("/api/profiles")).status(), 401);
    const { version } = await (await api.get("/health")).json();
    assert.match(version, /^\d+\.\d+\.\d+$/);
    if (process.env.ARK_TEST_VERSION) assert.equal(version, process.env.ARK_TEST_VERSION);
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
    await page.getByText("Installed version " + version).waitFor();
    await page.getByText("No plug-ins configured.").waitFor();
    await page.getByRole("button", { name: "New profile", exact: true }).click();
    await page.getByLabel("Profile name").fill(fixture);
    await page.getByRole("button", { name: "Save profile" }).click();
    await page.getByRole("heading", { name: fixture }).waitFor();
    assert.equal(await page.getByRole("button", { name: "Start server" }).isDisabled(), true);
    const serverNavigation = page.getByRole("navigation", { name: "Server sections" });
    const sectionPicker = serverNavigation.getByRole("combobox", { name: "More sections" });
    assert.equal(await sectionPicker.inputValue(), "");
    assert.deepEqual(await sectionPicker.locator("optgroup").evaluateAll(groups =>
        groups.map(group => [group.label, Array.from(group.children, option => option.value)])), [
        ["Server tools", ["Backups", "Scheduler", "Players and tribes", "Game data", "TEKWrapper"]],
        ["Monitoring", ["Activity", "Metrics"]]
    ]);
    for (const width of [900, 390]) {
        await page.setViewportSize({ width, height: 900 });
        assert.ok(await serverNavigation.evaluate(nav => nav.scrollWidth <= nav.clientWidth));
    }
    await page.setViewportSize({ width: 1440, height: 1080 });
    await page.getByRole("button", { name: "Console", exact: true }).click();
    const command = page.getByLabel("RCON command", { exact: true });
    await command.fill("ListP");
    assert.equal(await command.getAttribute("list"), "rcon-command-suggestions");
    assert.equal(await page.locator('#rcon-command-suggestions option[value="ListPlayers"]').count(), 1);
    await page.getByRole("button", { name: "Administration", exact: true }).click();
    await page.getByLabel("Query port", { exact: true }).fill("27017");
    await page.getByLabel("Query port", { exact: true }).press("Tab");
    await page.getByRole("button", { name: "Save profile" }).click();
    await page.locator(".notice").filter({ hasText: "Profile saved." }).waitFor();
    const publicAddress = page.getByLabel("Public IPv4 address and query port", { exact: true });
    const checkListing = page.getByRole("button", { name: "Check public listing", exact: true });
    if (process.env.ARK_TEST_PUBLIC_DIRECTORY === "1") {
        await page.waitForFunction(() => /^(?:\d{1,3}\.){3}\d{1,3}:27017$/.test(document.querySelector('input[name="public-game-address"]')?.value ?? ""));
        assert.equal(await checkListing.isEnabled(), true);
    }
    for (const invalidEndpoint of ["203.0.113.20", "203.0.113.20:0", "203.0.113.20:65536", "127.0.0.1:27017"]) {
        await publicAddress.fill(invalidEndpoint);
        await checkListing.click();
        await page.getByText("Enter a public IPv4 address with a query port from 1 to 65535.").waitFor();
    }
    await publicAddress.fill("203.0.113.20:27019");
    await page.getByRole("button", { name: "Save IP as default", exact: true }).click();
    await page.getByText("Default public address saved.").waitFor();
    if (process.env.ARK_TEST_PUBLIC_DIRECTORY === "1") {
        await publicAddress.fill("203.0.113.21:27019");
        await checkListing.click();
        await page.getByText("Steam has no ARK listing for this address and query port.").waitFor();
        await page.getByText("203.0.113.21:27019", { exact: true }).waitFor();
    }
    if (process.env.ARK_TEST_SCREENSHOT)
        await page.screenshot({ path: process.env.ARK_TEST_SCREENSHOT, fullPage: true });

    await page.getByRole("button", { name: "Configuration", exact: true }).click();
    assert.equal(await page.locator('input[name="ark-config-SessionSettings-QueryPort"]').inputValue(), "27017");
    const serverName = page.locator('input[name="ark-config-SessionSettings-SessionName"]');
    await serverName.waitFor();
    assert.equal(await serverName.getAttribute("autocomplete"), "off");
    for (const setting of ["ServerPassword", "ServerAdminPassword", "SpectatorPassword"]) {
        const passwordField = page.locator('input[name="ark-config-ServerSettings-' + setting + '"]');
        assert.equal(await passwordField.getAttribute("autocomplete"), "section-arkconfig new-password");
    }
    await page.getByLabel("Raw editor").check();
    const originalIni = "; keep this comment\n[ServerSettings]\nUnknownFixtureSetting=kept\n";
    await page.getByLabel("INI contents").fill(originalIni + "\n[SessionSettings]\nQueryPort=27018\n");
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
    await page.getByLabel("Find setting").fill("CraftingSkillBonusMultiplier");
    await page.getByRole("button", { name: /matches in Game\.ini/ }).click();
    await page.getByLabel("Crafting Skill Bonus Multiplier", { exact: true }).waitFor();
    await page.getByLabel("Configuration file").selectOption("GameUserSettings");
    await page.getByLabel("Raw editor").check();
    const edited = await page.getByLabel("INI contents").inputValue();
    assert.ok(edited.includes(originalIni));
    assert.ok(edited.includes("[SessionSettings]\nQueryPort=27018"));
    assert.ok(edited.includes("RCONEnabled=True"));
    await page.getByRole("button", { name: "Administration", exact: true }).click();
    assert.equal(await page.getByLabel("Query port", { exact: true }).inputValue(), "27018");
    assert.equal(await publicAddress.inputValue(), "203.0.113.20:27018");
    await page.getByRole("button", { name: "Configuration", exact: true }).click();
    await page.getByLabel("Find setting").clear();
    await page.getByLabel("Raw editor").check();

    await page.locator("summary").filter({ hasText: "Import settings from an ASM profile" }).click();
    await page.getByLabel("ASM profile file").setInputFiles({
        name: "fixture.profile",
        mimeType: "application/json",
        buffer: Buffer.from(JSON.stringify({
            ProfileName: "Old fixture", EnablePVP: true, EnableDifficultyOverride: false, OverrideOfficialDifficulty: 10,
            MOTD: "First line\r\nSecond line", KickIdlePlayersPeriod: 900,
            MaxTributeDinos: { HasValue: true, Value: 15 }, MaxTributeItems: null
        }))
    });
    await page.getByText(/Imported \d+ ASM settings/).waitFor();
    const migrationDraft = await page.getByLabel("INI contents").inputValue();
    assert.ok(migrationDraft.includes("ServerPVE=False") && migrationDraft.includes("UnknownFixtureSetting=kept"));
    assert.ok(!migrationDraft.includes("OverrideOfficialDifficulty"));
    assert.ok(migrationDraft.includes("Message=First line\\nSecond line"));
    assert.ok(migrationDraft.includes("KickIdlePlayersPeriod=900") && migrationDraft.includes("MaxTributeDinos=15"));
    assert.ok(!migrationDraft.includes("MaxTributeItems="));

    await page.locator("summary").filter({ hasText: "Gameplay presets" }).click();
    await page.getByLabel("Preset name").fill(gameplayPreset);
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
            ItemStatClamps_Armor: 560,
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
    assert.ok(advanced.includes("ItemStatClamps[1]=560"));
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

    await sectionPicker.selectOption("Players and tribes");
    await page.getByRole("heading", { name: "Saved players and tribes" }).waitFor();
    await page.getByRole("heading", { name: "Tribes", exact: true }).waitFor();
    await page.getByLabel("Steam account IDs").fill("76561198000000001");
    await page.getByLabel("Import access entries from an ASM profile").setInputFiles({
        name: "access.profile",
        mimeType: "application/json",
        buffer: Buffer.from(JSON.stringify({
            ProfileName: "Access fixture",
            ServerFilesAdmins: [{ PlayerId: "76561198000000009", PlayerName: "Legacy player" }]
        }))
    });
    await page.getByText(/Added 1 account IDs/).waitFor();
    assert.ok((await page.getByLabel("Steam account IDs").inputValue()).includes("76561198000000009"));
    await page.getByRole("button", { name: "Save access list" }).click();
    await page.getByText("Access list saved.").waitFor();
    await page.getByLabel("Access list", { exact: true }).selectOption("exclusive");
    await page.getByText("Enable the exclusive join flag", { exact: false }).waitFor();
    assert.equal(await page.getByLabel("Steam account IDs").inputValue(), "");
    await page.getByLabel("Access list", { exact: true }).selectOption("administrators");
    await page.waitForFunction(() => Array.from(document.querySelectorAll("textarea")).some(editor => editor.value.includes("76561198000000001") && editor.value.includes("76561198000000009")));
    await sectionPicker.selectOption("Metrics");
    await page.getByText("Readings appear after the game process has been sampled.").waitFor();

    await page.getByRole("button", { name: "Mods", exact: true }).click();
    await page.getByLabel("Workshop IDs").fill("123456,654321");
    await page.locator("summary").filter({ hasText: "Edit load order" }).click();
    await page.getByRole("button", { name: "Move 654321 up" }).click();
    await page.waitForFunction(() => document.querySelector('input[placeholder="Comma-separated IDs, first loaded first"]').value === "654321,123456");
    const browseWorkshop = page.locator("summary").filter({ hasText: "Browse Workshop" });
    assert.ok(await browseWorkshop.evaluate(summary => summary.getBoundingClientRect().top - summary.parentElement.getBoundingClientRect().top <= 2));
    await browseWorkshop.click();
    if (process.env.ARK_TEST_WORKSHOP_LIVE === "1") {
        await page.getByRole("searchbox", { name: "Search Workshop" }).fill("structures plus");
        await page.getByRole("button", { name: "Search Workshop", exact: true }).click();
        const item = page.locator(".workshop-cards > li").filter({ has: page.locator('a[href*="id=731604991"]') });
        await item.waitFor({ timeout: 25000 });
        await item.locator('.workshop-mod-art img[src^="https://"]').waitFor();
        assert.ok((await item.locator(".workshop-mod-copy p").textContent()).trim());
    }
    await page.getByLabel("Import desktop Workshop cache").setInputFiles({
        name: "workshopcache_346110.json", mimeType: "application/json",
        buffer: Buffer.from(JSON.stringify({ publishedfiledetails: [
            { publishedfileid: "731604991", consumer_appid: "346110", title: "Cache fixture mod", time_updated: 1700000000,
                preview_url: "https://images.steamusercontent.com/ugc/1/preview/", short_description: "Cache fixture building tools." },
            { publishedfileid: "111222333", consumer_appid: 440, title: "Other game mod" }
        ] }))
    });
    await page.getByText("Imported 1 Workshop items.").waitFor();
    await page.getByRole("searchbox", { name: "Search Workshop" }).fill("Cache fixture");
    await page.getByRole("button", { name: "Search Workshop", exact: true }).click();
    await page.getByText("Cache fixture building tools.", { exact: true }).waitFor();
    await page.getByRole("button", { name: "Add Cache fixture mod" }).click();
    await page.waitForFunction(() => document.querySelector('input[placeholder="Comma-separated IDs, first loaded first"]').value === "654321,123456,731604991");
    await page.getByRole("button", { name: "Remove 731604991" }).click();
    await page.getByRole("button", { name: "Save load order" }).click();
    await page.getByText("Mod load order saved.").waitFor();
    assert.equal(await page.getByRole("row").count(), 3);
    const pendingMod = page.getByRole("row").filter({ has: page.locator('a[href$="id=123456"]') });
    await pendingMod.getByRole("cell").last().getByRole("button", { name: "Remove", exact: true }).click();
    await page.getByRole("alertdialog").getByRole("button", { name: "Confirm", exact: true }).click();
    await pendingMod.waitFor({ state: "hidden" });
    assert.equal(await page.getByLabel("Workshop IDs").inputValue(), "654321");
    if (process.env.ARK_TEST_WORKSHOP_LIVE === "1") {
        const profiles = await (await page.request.get(new URL("/api/profiles", baseURL).href)).json();
        const directory = profiles.find(profile => profile.name === fixture).directory;
        const modsPath = join(directory, "ShooterGame", "Content", "Mods");
        const id = "2594067220";
        await mkdir(join(modsPath, id), { recursive: true });
        await writeFile(join(modsPath, id + ".mod"), "Browser fixture");
        const installed = page.getByRole("region", { name: "Installed Workshop files" });
        await installed.getByRole("button", { name: "Scan mod files" }).click();
        const row = installed.getByRole("row").filter({ has: page.locator(`a[href*="id=${id}"]`) });
        await row.locator('.workshop-mod-art img[src^="https://"]').waitFor({ timeout: 20000 });
        assert.ok((await row.locator(".workshop-mod-copy p").textContent()).trim());
        assert.notEqual(await row.getByRole("link").textContent(), id);
    }

    await sectionPicker.selectOption("Backups");
    await page.getByRole("button", { name: "Create backup" }).click();
    await page.getByRole("button", { name: "Restore all", exact: true }).waitFor();
    await page.getByRole("button", { name: "Restore world", exact: true }).waitFor();
    await page.getByRole("button", { name: "Delete backup", exact: true }).click();
    await page.getByRole("alertdialog").getByRole("button", { name: "Confirm", exact: true }).click();
    await page.getByText("No backups for this profile.").waitFor();
    if (process.env.ARK_TEST_GAME_DATA === "1") {
        await sectionPicker.selectOption("Game data");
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

    await sectionPicker.selectOption("Scheduler");
    await page.getByRole("button", { name: "Add schedule" }).click();
    await page.getByText("Schedule saved.").waitFor();
    await page.getByRole("button", { name: "Pause", exact: true }).click();
    await page.getByText("Paused", { exact: true }).waitFor();
    await page.getByRole("button", { name: "Run now", exact: true }).click();
    await page.getByRole("alertdialog").getByRole("button", { name: "Confirm", exact: true }).click();
    await page.getByText("Schedule queued.").waitFor();
    await page.getByRole("row").filter({ hasText: "Paused" }).filter({ hasText: "Completed" }).waitFor();
    await page.getByRole("button", { name: "Resume", exact: true }).click();
    await page.getByRole("button", { name: "Pause", exact: true }).waitFor();
    await page.getByRole("button", { name: "Remove", exact: true }).click();
    await page.locator("summary").filter({ hasText: "Import desktop ASM schedules" }).click();
    const shutdownTime = new Date(Date.now() + 3_600_000).toISOString().slice(11, 16);
    const scheduleFixture = {
        name: "automation.profile",
        mimeType: "application/json",
        buffer: Buffer.from(JSON.stringify({ ProfileName: "Automation", EnableAutoBackup: true,
            EnableAutoShutdown1: true, AutoShutdownTime1: shutdownTime, ShutdownDaysOfTheWeek1: 34,
            RestartAfterShutdown1: false, UpdateAfterShutdown1: true }))
    };
    const scheduleFile = page.getByLabel("ASM profile", { exact: true });
    await scheduleFile.setInputFiles(scheduleFixture);
    await page.getByLabel("Backup interval (minutes)").fill("180");
    await page.getByLabel("Original time zone").fill("UTC");
    await page.getByRole("button", { name: "Import schedules", exact: true }).click();
    await page.getByText("Imported 2 scheduled operation(s).").waitFor();
    await page.getByRole("row").filter({ hasText: "Save and back up without stopping" }).getByText("every 180 min").waitFor();
    await page.getByRole("row").filter({ hasText: "Stop and update server and mods" }).getByText("Monday, Friday").waitFor();

    const cookies = await page.context().storageState();
    const authenticated = await request.newContext({ baseURL, storageState: cookies, maxRedirects: 0 });
    assert.equal((await authenticated.get("/api/profiles")).status(), 200);
    assert.equal((await authenticated.post("/api/profiles", { data: { name: "missing CSRF" } })).status(), 400);
    const saved = (await (await authenticated.get("/api/profiles")).json()).find(profile => profile.name === fixture);
    assert.ok(saved);
    const profileUrl = "/api/profiles/" + saved.id;
    assert.equal((await api.get(profileUrl + "/support")).status(), 401);
    const support = await authenticated.get(profileUrl + "/support");
    assert.equal(support.status(), 200);
    assert.equal(support.headers()["content-type"], "application/zip");
    assert.ok((await support.body()).includes(Buffer.from("diagnostics.json")));
    const primary = process.platform === "win32"
        ? join(saved.directory, "Engine", "Binaries", "ThirdParty", "Steamworks", "Steamv132", "Win64", "steam_api64.dll")
        : join(saved.directory, "ShooterGame", "Binaries", "Linux", "libsteam_api.so");
    const stock = Buffer.from("disposable stock Steam API fixture");
    if (process.env.ARK_TEST_TEK_INSTALL === "1") {
        await mkdir(join(primary, ".."), { recursive: true });
        await writeFile(primary, stock);
    }
    await sectionPicker.selectOption("TEKWrapper");
    const tekHeading = page.locator(".panel-heading").filter({ has: page.getByRole("heading", { name: "TEKWrapper", exact: true }) });
    await tekHeading.waitFor();
    const tekInstall = tekHeading.getByRole("button", { name: "Install TEKWrapper", exact: true });
    await tekInstall.waitFor();
    assert.equal(await tekInstall.isDisabled(), process.env.ARK_TEST_TEK_INSTALL !== "1");
    assert.equal(await page.getByRole("button", { name: "Check native layout", exact: true }).count(), 0);
    assert.equal(await page.getByRole("button", { name: "Check upstream release", exact: true }).count(), 0);
    assert.equal(await page.getByRole("link", { name: "Upstream releases", exact: true }).count(), 0);
    if (process.env.ARK_TEST_TEK_INSTALL === "1") {
        page.once("dialog", dialog => dialog.accept());
        await tekInstall.click();
        await page.getByText(/installed and verified/).waitFor({ timeout: 120_000 });
        const managed = await (await authenticated.get(profileUrl + "/tek-information")).json();
        assert.equal(managed.management.managed.version, "1.1.1.0");
        assert.equal(managed.native.condition, "Official");
        const launchWithTek = await (await authenticated.get(profileUrl + "/launch")).json();
        assert.equal(launchWithTek.arguments.filter(argument => argument === "-NoBattlEye").length, 1);
        await page.getByRole("button", { name: "Administration", exact: true }).click();
        await page.getByText("Launch switches", { exact: true }).click();
        const battleEye = page.getByRole("checkbox", { name: "Disable BattlEye", exact: true });
        assert.ok(await battleEye.isChecked());
        assert.ok(await battleEye.isDisabled());
        await sectionPicker.selectOption("TEKWrapper");
        page.once("dialog", dialog => dialog.accept());
        await tekHeading.getByRole("button", { name: "Repair TEKWrapper", exact: true }).waitFor();
        await tekHeading.getByRole("button", { name: "Uninstall and restore original", exact: true }).click();
        await page.getByText("TEKWrapper uninstalled and the original native layout restored.").waitFor();
        const launchWithoutTek = await (await authenticated.get(profileUrl + "/launch")).json();
        assert.ok(!launchWithoutTek.arguments.includes("-NoBattlEye"));
        await page.getByRole("button", { name: "Administration", exact: true }).click();
        await page.getByText("Launch switches", { exact: true }).click();
        assert.ok(!await battleEye.isChecked());
        assert.ok(await battleEye.isEnabled());
        await sectionPicker.selectOption("TEKWrapper");
        assert.equal(createHash("sha256").update(await readFile(primary)).digest("hex"),
            createHash("sha256").update(stock).digest("hex"));
    }
    await page.getByLabel("Metadata JSON", { exact: true }).fill('{"ServerName":"","ServerDescription":{"Taming":2.5}}');
    await page.getByLabel("External metadata URL").fill("https://example.com/server-information.json");
    await page.getByLabel("Include the information URL when launching").check();
    await page.getByRole("button", { name: "Save metadata" }).click();
    await page.getByText("Metadata saved.").waitFor();
    const launch = await (await authenticated.get(profileUrl + "/launch")).json();
    assert.equal(launch.arguments.filter(value => value.startsWith("-TWInfoFileUrl=")).length, 1);
    assert.equal((await api.get("/tek-information/" + saved.id + ".json")).status(), 404);

    if (process.env.ARK_TEST_LEGACY_LOCALES === "1") {
        await page.getByRole("button", { name: "Configuration", exact: true }).click();
        await page.getByRole("button", { name: "Manager settings", exact: true }).click();
        await page.getByLabel("Language", { exact: true }).selectOption("de-DE");
        await page.getByRole("button", { name: "Apply language", exact: true }).click();
        await page.locator('html[lang="de-DE"]').waitFor();
        await page.locator('[data-ready="true"]').waitFor();
        await page.getByRole("button", { name: fixture }).click();
        await page.getByRole("button", { name: "Konfiguration", exact: true }).click();
        await page.getByLabel("Konfigurationsdatei").waitFor();
        await page.getByLabel("Texteditor", { exact: true }).waitFor();
        await page.getByRole("searchbox").fill("RCON");
        const rconLabels = page.locator(".setting label span");
        await rconLabels.first().waitFor();
        assert.ok((await rconLabels.allTextContents()).includes("Aktiviere RCON"), (await rconLabels.allTextContents()).join(", "));
        await page.getByRole("button", { name: "Aufgabenplanung", exact: true }).click();
        await page.getByRole("heading", { name: "Geplante Vorgänge", exact: true }).waitFor();
        await page.getByRole("row").filter({ hasText: "Montag, Freitag" }).waitFor();
        await page.getByRole("button", { name: "Mods", exact: true }).click();
        await page.locator("summary").filter({ hasText: "Workshop durchsuchen" }).click();
        await page.getByRole("button", { name: "Workshop-Suche", exact: true }).waitFor();
        await page.getByRole("button", { name: "Serverübersicht", exact: true }).click();
        await page.getByRole("row").filter({ hasText: fixture }).getByText("Nicht installiert", { exact: true }).waitFor();
        await page.goto(baseURL + "/not-found");
        await page.getByRole("heading", { name: "Seite nicht gefunden", exact: true }).waitFor();
        await page.getByRole("link", { name: "Zurück zur Verwaltung" }).click();
        await page.locator('[data-ready="true"]').waitFor();
        await page.getByRole("button", { name: "Verwaltungseinstellungen", exact: true }).click();
        await page.getByLabel("Sprache", { exact: true }).selectOption("en");
        await page.getByRole("button", { name: "Sprache übernehmen", exact: true }).click();
        await page.locator('[data-ready="true"]').waitFor();
    }

    await page.getByRole("button", { name: "Import server", exact: true }).first().click();
    const tournament = "Tournament fixture " + Date.now();
    await page.getByLabel("Profile file", { exact: true }).setInputFiles({
        name: "tournament.profile", mimeType: "application/json", buffer: Buffer.from(JSON.stringify({
            ProfileName: tournament, SOTF_Enabled: true, SOTF_EvoEventInterval: 2.5,
            SOTF_BattleNumOfTribesToStartGame: 16, CustomGameSettings: [
                { SectionName: "Fixture", SectionItems: [{ ItemKey: "TestRule", ItemValue: "Migrated" }] }
            ]
        }))
    });
    const previewAll = page.getByLabel("Preview settings for all three INI files");
    await previewAll.waitFor();
    assert.ok(await previewAll.isChecked());
    await page.getByRole("button", { name: "Import", exact: true }).click();
    await page.getByText(/Previewing \d+ ASM settings/).waitFor();
    const tournamentProfile = (await (await authenticated.get("/api/profiles")).json()).find(profile => profile.name === tournament);
    assert.equal(tournamentProfile.survivalOfTheFittest, true);
    const tournamentUrl = "/api/profiles/" + tournamentProfile.id;
    assert.equal((await (await authenticated.get(tournamentUrl + "/ini/Game")).json()).text, "");
    await page.getByLabel("Raw editor").check();
    assert.ok((await page.getByLabel("INI contents").inputValue()).includes("BattleNumOfTribesToStartGame=16"));
    await page.getByRole("button", { name: "Save configuration" }).click();
    await page.getByText("Configuration saved.").waitFor();
    await page.getByLabel("Configuration file").selectOption("Game");
    await page.waitForFunction(() => document.querySelector('#raw-config')?.value.includes("TestRule=Migrated"));
    await page.getByRole("button", { name: "Save configuration" }).click();
    await page.getByText("Configuration saved.").waitFor();
    await page.getByRole("button", { name: "Administration", exact: true }).click();
    await page.getByText("Steam app 445400").waitFor();
    const tournamentLaunch = await (await authenticated.get(tournamentUrl + "/launch")).json();
    assert.ok(tournamentLaunch.arguments[0].includes("?EvoEventInterval=2.5"));

    await page.getByRole("button", { name: "Server monitor", exact: true }).click();
    await page.getByRole("heading", { name: "Server monitor", exact: true }).waitFor();
    await page.getByRole("row").filter({ hasText: tournament }).waitFor();
    await page.getByLabel("Select " + fixture, { exact: true }).check();
    await page.getByLabel("Select " + tournament, { exact: true }).check();
    await page.getByRole("button", { name: "Back up selected", exact: true }).click();
    await page.getByRole("button", { name: "Confirm batch", exact: true }).click();
    await page.getByText("Finished 2 of 2 selected operations.").waitFor();
    assert.equal((await (await authenticated.get(tournamentUrl + "/backups")).json()).length, 1);
    if (process.env.ARK_TEST_REMOTE_CONSOLE_PORT) {
        const fixturePort = Number(process.env.ARK_TEST_REMOTE_CONSOLE_PORT);
        const consolePassword = "Fixture RCON password";
        const listener = createServer(socket => {
            let buffered = Buffer.alloc(0);
            socket.on("data", chunk => {
                buffered = Buffer.concat([buffered, chunk]);
                while (buffered.length >= 4 && buffered.length >= 4 + buffered.readInt32LE(0)) {
                    const length = buffered.readInt32LE(0);
                    const id = buffered.readInt32LE(4);
                    const type = buffered.readInt32LE(8);
                    const message = buffered.subarray(12, length + 2).toString("utf8");
                    buffered = buffered.subarray(length + 4);
                    assert.ok(type === 3 || (type === 2 && message === "ListPlayers"));
                    const body = Buffer.from(type === 3 ? "" : "1. Remote fixture, 76561198000001234");
                    const reply = Buffer.alloc(body.length + 14);
                    reply.writeInt32LE(body.length + 10, 0);
                    reply.writeInt32LE(type === 3 && message !== consolePassword ? -1 : id, 4);
                    reply.writeInt32LE(type === 3 ? 2 : 0, 8);
                    body.copy(reply, 12);
                    if (type === 3) socket.write(reply);
                    else socket.end(reply);
                }
            });
        });
        await new Promise(resolve => listener.listen(fixturePort, "127.0.0.1", resolve));
        try {
            await page.getByText("Remote RCON console", { exact: true }).click();
            await page.getByLabel("Remote RCON server").selectOption("Console fixture");
            await page.getByLabel("Remote RCON password").fill(consolePassword);
            await page.getByRole("button", { name: "List remote players" }).click();
            await page.locator('pre[aria-label="Remote RCON response"]').filter({ hasText: "Remote fixture" }).waitFor();
        } finally {
            await new Promise(resolve => listener.close(resolve));
        }
    }
    await page.getByRole("button", { name: "Open console for " + fixture, exact: true }).click();
    await page.getByRole("heading", { name: "Server console", exact: true }).waitFor();

    const csrf = { RequestVerificationToken: (await (await authenticated.get("/api/token")).json()).token };
    async function setGameUserSettings(url, text) {
        const endpoint = url + "/ini/GameUserSettings";
        const current = await (await authenticated.get(endpoint)).json();
        assert.ok((await authenticated.put(endpoint, { headers: csrf, data: { ...current, text } })).ok());
    }
    const syncTargets = [];
    const syncStamp = Date.now();
    for (const name of ["Sync destination A " + syncStamp, "Sync destination B " + syncStamp]) {
        const response = await authenticated.post("/api/profiles", { headers: csrf, data: { name } });
        assert.ok(response.ok());
        const profile = await response.json();
        syncTargets.push(profile);
        await setGameUserSettings("/api/profiles/" + profile.id, "[ServerSettings]\nServerPassword=keep\nServerHardcore=False");
    }
    await setGameUserSettings(profileUrl, "[ServerSettings]\nServerPassword=source\nServerHardcore=True");
    const syncSource = (await (await authenticated.get("/api/profiles")).json()).find(profile => profile.id === saved.id);
    assert.ok((await authenticated.post("/api/profiles", { headers: csrf, data: { ...syncSource, retainBackups: 7 } })).ok());
    await page.reload();
    await page.locator('[data-ready="true"]').waitFor();
    await page.locator(".sidebar").getByRole("button", { name: fixture }).click();
    await page.getByRole("button", { name: "Configuration", exact: true }).click();
    await page.getByText("Synchronize profiles", { exact: true }).click();
    for (const profile of syncTargets) await page.getByLabel(profile.name, { exact: true }).check();
    await page.getByLabel("Rules", { exact: true }).check();
    await page.getByLabel("Profile automation and process settings", { exact: true }).check();
    await page.getByRole("button", { name: "Preview synchronization" }).click();
    await page.getByRole("list", { name: "Synchronization preview" }).getByText(/Sync destination B/).waitFor();
    await page.getByRole("button", { name: "Apply synchronization" }).click();
    await page.getByText("Synchronized 2 profiles.").waitFor();
    for (const target of syncTargets) {
        const config = await (await authenticated.get("/api/profiles/" + target.id + "/ini/GameUserSettings")).json();
        assert.match(config.text, /ServerHardcore=True/);
        assert.match(config.text, /ServerPassword=keep/);
    }
    const updatedProfiles = await (await authenticated.get("/api/profiles")).json();
    assert.ok(syncTargets.every(target => updatedProfiles.find(profile => profile.id === target.id)?.retainBackups === 7));

    if (process.env.ARK_TEST_HOST_FILES === "1") {
        const modsDirectory = join(saved.directory, "ShooterGame", "Content", "Mods");
        await mkdir(join(modsDirectory, "778899"), { recursive: true });
        await writeFile(join(modsDirectory, "778899.mod"), "fixture descriptor");
        await page.getByRole("button", { name: "Mods", exact: true }).click();
        await page.getByText("Installed Workshop files", { exact: true }).click();
        await page.getByRole("button", { name: "Scan mod files" }).click();
        await page.getByRole("row").filter({ hasText: "778899" }).getByText("Inactive", { exact: true }).waitFor();
        await page.getByRole("button", { name: "Add complete mods to draft" }).click();
        await page.waitForFunction(() => [...document.querySelectorAll("input")].some(input => input.value === "778899"));
        assert.equal(await page.getByLabel("Workshop IDs").inputValue(), "778899");

        const saveDirectory = join(saved.directory, "ShooterGame", "Saved", saved.saveDirectoryName || "SavedArks");
        await mkdir(saveDirectory, { recursive: true });
        const playerId = "76561198000001234";
        const playerSave = Buffer.from("Disposable player fixture");
        await writeFile(join(saveDirectory, playerId + ".arkprofile"), playerSave);
        await sectionPicker.selectOption("Players and tribes");
        await page.getByRole("button", { name: "View player " + playerId }).click();
        const download = page.getByRole("link", { name: "Download player save" });
        const path = await download.getAttribute("href");
        assert.equal((await api.get(path)).status(), 401);
        assert.deepEqual(await (await authenticated.get(path)).body(), playerSave);
    }

    await page.getByRole("button", { name: "Switch theme" }).click();
    await page.waitForFunction(() => document.documentElement.dataset.theme === "light");
    await page.setViewportSize({ width: 390, height: 844 });
    const measures = await page.evaluate(() => ({ page: document.documentElement.scrollWidth, viewport: innerWidth }));
    assert.ok(measures.page <= measures.viewport, JSON.stringify(measures));
    if (process.env.ARK_TEST_MOBILE_SCREENSHOT)
        await page.screenshot({ path: process.env.ARK_TEST_MOBILE_SCREENSHOT, fullPage: true });
    await page.getByRole("button", { name: "Manager settings", exact: true }).click();
    const appearance = page.getByRole("region", { name: "Appearance" });
    await appearance.getByRole("button", { name: "Default is active" }).waitFor();
    assert.equal(await appearance.locator(".theme-preview").count(), 5);
    const themePageTime = await page.evaluate(() => performance.timeOrigin);
    const measurePanels = () => page.locator(".main > .content").evaluate(content => ({
        content: content.getBoundingClientRect().width,
        panel: content.querySelector(".appearance-panel").getBoundingClientRect().width
    }));
    const panelWidths = new Map();
    const editionControls = new Set();
    for (const width of [390, 900, 1440, 1920]) {
        await page.setViewportSize({ width, height: 1000 });
        panelWidths.set(width, await measurePanels());
    }
    await page.setViewportSize({ width: 390, height: 844 });
    for (const [edition, name] of [["tanya", "Tanya Degurechaff"], ["cc", "C.C."], ["zero-two", "Zero Two"], ["kurei-kei", "Kurei Kei"]]) {
        await appearance.getByRole("button", { name: "Apply " + name + " theme", exact: true }).click();
        await appearance.getByRole("button", { name: name + " is active", exact: true }).waitFor();
        await page.locator('html[data-edition="' + edition + '"]').waitFor({ state: "attached" });
        assert.ok(await page.locator('[data-scene="' + edition + '"]').isVisible());
        assert.equal(await page.locator('[data-scene="' + edition + '"]').evaluate(scene => getComputedStyle(scene).pointerEvents), "none");
        editionControls.add(await appearance.getByRole("button", { name: "Reset theme preferences" }).evaluate(button => {
            const style = getComputedStyle(button);
            return [style.borderRadius, style.backgroundImage].join("|");
        }));
        assert.ok(await appearance.locator('.theme-preview[data-preview]:not([data-preview="default"]) button').evaluateAll(buttons =>
            buttons.every(button => {
                const style = getComputedStyle(button);
                const color = new Option().style;
                color.color = style.getPropertyValue("--edition-text").trim();
                return style.color === color.color;
            })));
        const art = await api.get("/themes/" + edition + "/character.webp");
        assert.equal(art.status(), 200);
        assert.equal(art.headers()["content-type"], "image/webp");
        assert.equal(await page.evaluate(() => performance.timeOrigin), themePageTime);
        for (const [width, baseline] of panelWidths) {
            await page.setViewportSize({ width, height: 1000 });
            assert.deepEqual(await measurePanels(), baseline, edition + " changed panel width at " + width);
            assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
        }
        if (process.env.ARK_TEST_THEME_SCREENSHOTS) {
            await page.setViewportSize({ width: 1440, height: 1050 });
            await appearance.screenshot({ path: join(process.env.ARK_TEST_THEME_SCREENSHOTS, edition + ".png") });
            await page.evaluate(() => window.scrollTo(0, 0));
            await page.screenshot({ path: join(process.env.ARK_TEST_THEME_SCREENSHOTS, edition + "-desktop.png") });
        }
        await page.setViewportSize({ width: 390, height: 844 });
    }
    assert.equal(editionControls.size, 4);
    await appearance.getByRole("slider", { name: /Panel transparency/ }).fill("25");
    await appearance.getByRole("slider", { name: /Background opacity/ }).fill("60");
    await appearance.getByRole("slider", { name: /Background dimming/ }).fill("40");
    await appearance.getByRole("checkbox", { name: "Show character artwork" }).uncheck();
    await appearance.getByRole("checkbox", { name: "Animate decorative lighting" }).check();
    await page.locator("html[data-character=false][data-edition-motion=true]").waitFor({ state: "attached" });
    await page.emulateMedia({ reducedMotion: "reduce" });
    assert.equal(await page.locator('[data-scene="kurei-kei"]').evaluate(scene => getComputedStyle(scene, "::after").animationName), "none");
    await page.reload();
    await page.locator('[data-ready="true"]').waitFor();
    await page.locator("html[data-edition=kurei-kei][data-character=false][data-edition-motion=true]").waitFor({ state: "attached" });
    const styles = await page.evaluate(() => ["--theme-panel-opacity", "--theme-background-opacity", "--theme-dim"]
        .map(name => document.documentElement.style.getPropertyValue(name)));
    assert.deepEqual(styles, ["75%", "0.6", "0.4"]);
    await page.getByRole("button", { name: "Manager settings", exact: true }).click();
    await appearance.getByRole("button", { name: "Apply Default theme", exact: true }).click();
    await appearance.getByRole("button", { name: "Default is active" }).waitFor();
    assert.equal(await page.locator("html").getAttribute("data-theme"), "light");
    assert.equal(await page.locator("html").getAttribute("data-edition"), null);
    await appearance.getByRole("button", { name: "Reset theme preferences", exact: true }).click();
    await page.locator("html[data-theme=dark]").waitFor({ state: "attached" });
    await appearance.getByRole("button", { name: "Apply Zero Two theme", exact: true }).click();
    await appearance.getByRole("checkbox", { name: "Show character artwork" }).waitFor();
    assert.ok(await appearance.getByRole("checkbox", { name: "Show character artwork" }).isChecked());
    assert.equal(await appearance.getByRole("slider", { name: /Panel transparency/ }).inputValue(), "14");
    await page.getByText("Import desktop manager preferences", { exact: true }).click();
    await page.getByLabel("Desktop manager preference file").setInputFiles({
        name: "user.config", mimeType: "text/xml", buffer: Buffer.from(
            '<configuration><userSettings><Config><setting name="AutoBackup_BackupPeriod"><value>45</value></setting>' +
            '<setting name="ServerAdminPassword"><value>fixture-secret</value></setting></Config></userSettings></configuration>')
    });
    await page.getByText("Prepared 1 manager preferences.").waitFor();
    assert.deepEqual(JSON.parse(await page.getByLabel("Manager configuration preview").inputValue()), {
        Manager: { LegacyBackupMinutes: 45 }
    });
    await page.getByText("Manager activity", { exact: true }).click();
    await page.getByRole("button", { name: "Refresh manager activity" }).click();
    await page.getByLabel("Find manager activity").fill("Sync destination A");
    await page.getByRole("row").filter({ hasText: "Synchronized settings from another profile." }).first().waitFor();
    await page.getByRole("link", { name: "Download activity", exact: true }).waitFor();
    await page.getByRole("button", { name: "Sign out", exact: true }).click();
    await page.getByLabel("Administrator password").waitFor();
    await page.locator("html[data-edition=zero-two]").waitFor({ state: "attached" });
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
    assert.equal((await (await api.get(profileUrl + "/backups")).json()).length, 3);
    assert.equal((await api.delete(profileUrl + "/schedules/" + jobId, { headers: detachedHeaders })).status(), 204);

    console.log("Authenticated browser, API, CSRF, configuration, mods, backup, scheduler, theme and mobile checks passed.");
} finally {
    await api.dispose();
    await browser.close();
}




