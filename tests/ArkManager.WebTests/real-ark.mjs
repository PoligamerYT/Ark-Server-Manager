import assert from "node:assert/strict";
import { request } from "playwright-core";

const baseURL = process.env.ARK_TEST_URL ?? "http://127.0.0.1:5080";
const password = process.env.ARK_TEST_PASSWORD;
const rconPassword = process.env.ARK_TEST_RCON_PASSWORD;
const name = process.env.ARK_TEST_PROFILE;
assert.ok(password && rconPassword && name, "Set ARK_TEST_PASSWORD, ARK_TEST_RCON_PASSWORD and a dedicated fixture ARK_TEST_PROFILE.");
assert.match(rconPassword, /^[a-zA-Z0-9_-]{12,80}$/);
const api = await request.newContext({ baseURL, maxRedirects: 0, timeout: 30_000 });
const installedPollTimeout = 60 * 60_000;
const gameBudget = Number(process.env.ARK_TEST_MAX_GAME_MS ?? 120_000);
assert.ok(Number.isSafeInteger(gameBudget) && gameBudget >= 15_000, "Specify a game runtime of at least 15 seconds in milliseconds.");
let headers;
let path;
let started = false;

try {
    const login = await api.get("/login");
    assert.equal(login.status(), 200);
    const csrf = /name="__RequestVerificationToken" value="([^"]+)"/.exec(await login.text())?.[1];
    assert.ok(csrf);
    const session = await api.post("/session/login", { form: { __RequestVerificationToken: csrf, password } });
    assert.equal(session.status(), 302);
    assert.ok(session.headers()["set-cookie"]?.includes("ark-manager"));
    headers = { RequestVerificationToken: (await result(await api.get("/api/token"))).token };

    const tools = await result(await api.get("/api/steamcmd"));
    if (!tools.path)
        console.log("SteamCMD launcher", (await result(await api.post("/api/steamcmd/setup", { headers, timeout: 150_000 }))).path);

    const profiles = await result(await api.get("/api/profiles"));
    const fixture = profiles.find(profile => profile.name === name);
    const adopt = process.env.ARK_TEST_ADOPT === "1";
    assert.ok(!adopt || fixture, "The adopted test profile must exist.");
    const profile = adopt ? fixture : await result(await api.post("/api/profiles", {
        headers, data: {
            ...fixture, name, map: "TheIsland", listenAddress: "127.0.0.1", gamePort: Number(process.env.ARK_TEST_GAME_PORT ?? 7781),
            queryPort: Number(process.env.ARK_TEST_QUERY_PORT ?? 27019),
            rconPort: Number(process.env.ARK_TEST_RCON_PORT ?? 32334), launchOptions: "-NoBattlEye",
            autoStart: false, recover: false
        }
    }));
    path = "/api/profiles/" + profile.id;
    let installation = await result(await api.get(path + "/installation"));
    if (!installation.executablePresent)
        await operation("Install", installedPollTimeout);
    installation = await result(await api.get(path + "/installation"));
    assert.ok(installation.executablePresent);
    console.log("Dedicated server build", installation.buildId);

    if (process.env.ARK_TEST_OFFLINE !== "1") {
        if (!adopt) {
            const config = await result(await api.get(path + "/ini/GameUserSettings"));
            const ini = "[ServerSettings]\nRCONEnabled=True\nRCONPort=" + profile.rconPort + "\nServerAdminPassword=" + rconPassword +
                "\nServerPassword=" + rconPassword + "\n[/Script/Engine.GameSession]\nMaxPlayers=10\n[SessionSettings]\nSessionName=" + name.replace(/[^A-Za-z0-9 ]/g, "") + "\n";
            await result(await api.put(path + "/ini/GameUserSettings", { headers, data: { version: config.version, text: ini } }));
        }
        const deadline = Date.now() + gameBudget;
        const remaining = () => Math.max(0, deadline - Date.now());
        started = true;
        if (!adopt)
            await operation("Start", Math.min(15_000, remaining()));
        let check;
        await poll(Math.max(0, remaining() - 20_000), async () => {
            const status = await result(await api.get(path + "/status", { timeout: 3_000 }));
            assert.ok(status.pid, "Game process stopped during startup");
            const reply = await api.post(path + "/console", { headers, timeout: 9_000, data: { command: "ListPlayers" } });
            if (!reply.ok()) return false;
            check = await reply.text();
            return true;
        }, "RCON did not respond");
        console.log("Live RCON", check.trim() || "(empty valid reply)");
        const liveLog = await (await api.get(path + "/log", { timeout: 3_000 })).text();
        assert.ok(liveLog.length > 0, "The ready server has no log output.");
        console.log("Live server log returned", liveLog.length, "characters");

        const query = await api.get(path + "/query", { timeout: 3_000 });
        if (query.ok())
            console.log("Steam query", (await query.text()).trim() || "(no response)");
        await operation("Stop", remaining());
        started = false;
        assert.equal((await result(await api.get(path + "/status"))).pid, null);
    }
    await operation("Backup", 300_000);
    const backups = await result(await api.get(path + "/backups"));
    assert.ok(backups[0]?.name);
    await operation("Restore", 300_000, backups[0].name);
    if (process.env.ARK_TEST_VALIDATE === "1")
        await operation("Validate", installedPollTimeout);
    if (process.env.ARK_TEST_MOD_ID) {
        const mods = await result(await api.get(path + "/ini/GameUserSettings"));
        const id = process.env.ARK_TEST_MOD_ID;
        assert.match(id, /^[0-9]+$/);
        const withoutPrevious = mods.text.replace(/^\s*ActiveMods\s*=.*$/gim, "");
        const text = withoutPrevious.includes("[ServerSettings]")
            ? withoutPrevious.replace("[ServerSettings]", "[ServerSettings]\nActiveMods=" + id)
            : withoutPrevious + "\n[ServerSettings]\nActiveMods=" + id + "\n";
        await result(await api.put(path + "/ini/GameUserSettings", { headers, data: { version: mods.version, text } }));
        await operation("InstallMods", 300_000);
        installation = await result(await api.get(path + "/installation"));
        assert.ok(installation.mods.find(mod => mod.id === process.env.ARK_TEST_MOD_ID)?.installed);
    }
} finally {
    if (started) {
        try {
            await operation("ForceStop", 30_000);
        } catch (error) {
            console.error("Could not clean up the fixture game process", error.message);
        }
    }
    await api.dispose();
}

async function result(response) {
    const text = await response.text();
    if (!response.ok())
        throw new Error(response.status() + " " + text);
    return text ? JSON.parse(text) : null;
}

async function operation(name, maxTime, argument) {
    const now = Date.now();
    const url = path + "/operations/" + name + (argument ? "?argument=" + encodeURIComponent(argument) : "");
    await result(await api.post(url, { headers }));
    let last;
    await poll(maxTime, async () => {
        const logs = await result(await api.get(path + "/activity"));
        const recent = logs.filter(line => Date.parse(line.at) >= now - 1000);
        const latest = recent[0]?.message;
        if (latest && latest !== last) console.log(latest);
        last = latest;
        if (recent.some(line => line.message.startsWith(name + " failed.")))
            throw new Error(recent.find(line => line.message.startsWith(name + " failed.")).message);
        return recent.some(line => line.message === name + " completed");
    }, name + " did not finish");
}

async function poll(maxTime, condition, message) {
    const expiry = Date.now() + maxTime;
    do {
        if (await condition())
            return;
        const delay = Math.min(3000, expiry - Date.now());
        if (delay > 0)
            await new Promise(resolve => setTimeout(resolve, delay));
    } while (Date.now() < expiry);
    throw new Error(message);
}



