import assert from 'node:assert/strict';
import { chromium } from 'playwright-core';

const baseURL = process.env.ARK_TEST_URL ?? 'http://127.0.0.1:5080';
const lanUrl = new URL(baseURL);
const checkLan = lanUrl.protocol === 'http:' && lanUrl.hostname === '127.0.0.1';
const browser = await chromium.launch({ channel: 'msedge', headless: true,
    args: checkLan ? ['--host-resolver-rules=MAP ark-manager.lan 127.0.0.1', '--no-proxy-server'] : [] });
const password = process.env.ARK_TEST_PASSWORD;
assert.ok(password, 'Set ARK_TEST_PASSWORD for a disposable instance with CommunityWorkshop__Enabled=false.');
const page = await browser.newPage({ baseURL, viewport: { width: 390, height: 844 }, acceptDownloads: true });
const failures = [];
page.on('pageerror', error => failures.push(error.message));
try {
    if (checkLan) {
        lanUrl.hostname = 'ark-manager.lan';
        const lan = await browser.newPage({ baseURL: lanUrl.href });
        await lan.goto('/community-workshop?login=1');
        await lan.getByLabel('Email address', { exact: true }).waitFor();
        const status = await lan.evaluate(async () => {
            const form = document.querySelector('#community-email').form;
            const data = new URLSearchParams(new FormData(form));
            data.set('action', 'otp-send');
            data.set('email', 'invalid-address');
            const response = await fetch(form.getAttribute('action'), { method: 'POST', body: data });
            return new URL(response.url).searchParams.get('status');
        });
        assert.equal(status, 'email');
        await lan.close();
    }
    await page.goto('/community-workshop');
    assert.equal(await page.getByRole('link', { name: 'Moderation', exact: true }).count(), 0);
    await page.getByText('Community catalog is offline. Official Server Settings is still available.').waitFor();
    await page.getByText('Subscribed', { exact: true }).waitFor();
    await page.waitForFunction(() => document.activeElement === document.querySelector('main.community > h1'));
    assert.equal(await page.getByRole('heading', { name: 'Community Workshop', level: 1 })
        .evaluate(heading => getComputedStyle(heading).outlineStyle), 'none');
    await page.keyboard.press('Tab');
    assert.ok(await page.evaluate(() => {
        const focused = document.activeElement;
        return focused.matches('a[href], button, input, select') && getComputedStyle(focused).outlineStyle !== 'none';
    }));
    await page.getByRole('link', { name: 'Official Server Settings' }).click();
    await page.getByRole('heading', { name: 'Official Server Settings' }).waitFor();
    assert.equal(await page.getByRole('heading', { name: 'Apply to a server' }).count(), 0);
    await page.getByLabel('Variant').selectOption('pvp');
    await page.getByRole('button', { name: 'Show settings' }).click();
    assert.match(page.url(), /mode=pvp/);
    const [download] = await Promise.all([page.waitForEvent('download'), page.getByRole('link', { name: 'Download template' }).click()]);
    const stream = await download.createReadStream();
    let raw = '';
    for await (const data of stream) raw += data;
    assert.equal(JSON.parse(raw).s[0], 0);
    assert.ok(await page.locator('main').evaluate(main => main.scrollWidth <= main.clientWidth));
    await page.getByRole('link', { name: 'Publish Template', exact: true }).click();
    await page.getByRole('link', { name: 'Sign in as administrator', exact: true }).waitFor();
    assert.equal((await page.request.get('/api/profiles')).status(), 401);
    assert.equal((await page.request.post('/community-workshop/action', { form: { action: 'apply' } })).status(), 400);

    await page.goto('/login');
    await page.getByLabel('Administrator password').fill(password);
    await page.getByRole('button', { name: 'Sign in', exact: true }).click();
    await page.locator('[data-ready="true"]').waitFor();
    await page.goto('/community-workshop?id=builtin%3Aofficial-baseline&mode=pvp');
    await page.getByRole('button', { name: 'Unsubscribe', exact: true }).click();
    await page.getByRole('button', { name: 'Subscribe', exact: true }).waitFor();
    assert.equal(await page.getByRole('heading', { name: 'Apply to a server' }).count(), 0);
    assert.equal(await page.getByRole('link', { name: 'Download template', exact: true }).count(), 1);
    assert.match(page.url(), /mode=pvp/);
    await page.goto('/');
    await page.locator('[data-ready="true"]').waitFor();
    await page.getByRole('button', { name: 'New profile', exact: true }).click();
    assert.equal(await page.locator('option[value="official:pve"], option[value="official:pvp"]').count(), 0);
    await page.goto('/community-workshop?id=builtin%3Aofficial-baseline');
    await page.getByRole('button', { name: 'Subscribe', exact: true }).click();
    await page.getByRole('button', { name: 'Unsubscribe', exact: true }).waitFor();
    await page.goto('/');
    await page.locator('[data-ready="true"]').waitFor();
    await page.getByRole('button', { name: 'New profile', exact: true }).click();
    await page.getByLabel('Profile template').selectOption('official:pve');
    await page.getByLabel('Profile name').fill('Workshop browser fixture');
    await page.getByRole('button', { name: 'Save profile' }).click();
    await page.getByRole('heading', { name: 'Workshop browser fixture' }).waitFor();
    await page.getByRole('link', { name: 'Save as template', exact: true }).click();
    await page.getByLabel('Template name').fill('Full private fixture');
    await page.getByRole('button', { name: 'Save private template' }).click();
    await page.getByText('Template ready to use when creating a profile.').waitFor();
    await page.getByRole('link', { name: 'Full private fixture', exact: true }).waitFor();
    await page.getByRole('link', { name: 'Edit Full private fixture', exact: true }).click();
    await page.getByRole('heading', { name: 'Edit private template' }).waitFor();
    await page.locator('[data-template-ready="true"]').waitFor();
    assert.equal(await page.getByLabel('Installation directory', { exact: true }).count(), 0);
    assert.equal(await page.getByLabel('Game port', { exact: true }).count(), 0);
    assert.equal(await page.getByLabel('Include the information URL when launching').count(), 0);
    await page.getByRole('button', { name: 'TEKWrapper', exact: true }).click();
    await page.getByText('TEKWrapper will not be installed for new servers.').waitFor();
    await page.getByRole('checkbox', { name: 'Install TEKWrapper after the ARK server files are ready' }).check();
    await page.getByText('TEKWrapper will be installed for new servers.').waitFor();
    await page.getByRole('button', { name: 'Administration', exact: true }).click();
    await page.getByLabel('Maximum players').fill('82');
    await page.getByRole('textbox', { name: 'Template name' }).fill('Edited private fixture');
    await page.getByRole('button', { name: 'Configuration', exact: true }).click();
    await page.getByRole('heading', { name: 'Server configuration' }).waitFor();
    assert.equal(await page.getByText('Copy settings from another profile', { exact: true }).count(), 0);
    assert.equal(await page.getByText('Import settings from an ASM profile', { exact: true }).count(), 0);
    await page.getByLabel('Find setting').fill('XPMultiplier');
    await page.locator('input[name="ark-config-ServerSettings-XPMultiplier"]').fill('2');
    await page.getByRole('button', { name: 'Mods', exact: true }).click();
    await page.getByLabel('Workshop IDs').fill('5566,7788');
    await page.getByRole('button', { name: 'Save template changes' }).click();
    await page.getByText('Private template saved.').waitFor();
    await page.getByRole('link', { name: 'Installed templates', exact: true }).click();
    await page.getByRole('region', { name: 'Private templates', exact: true })
        .getByRole('link', { name: 'Edited private fixture', exact: true }).waitFor();
    await page.getByRole('region', { name: 'Subscriptions', exact: true })
        .getByRole('link', { name: 'Official Server Settings', exact: true }).waitFor();

    const openProfileTemplates = async () => {
        await page.goto('/');
        await page.locator('[data-ready="true"]').waitFor();
        await page.getByRole('button', { name: 'Workshop browser fixture' }).click();
        await page.getByRole('button', { name: 'Configuration', exact: true }).click();
        return page.getByRole('region', { name: 'Apply a template' });
    };
    let profileTemplates = await openProfileTemplates();
    await profileTemplates.getByRole('combobox', { name: 'Template', exact: true }).selectOption('official:pvp');
    await profileTemplates.getByRole('button', { name: 'Preview settings', exact: true }).click();
    await profileTemplates.getByRole('heading', { name: 'Preview changes' }).waitFor();
    await profileTemplates.getByRole('button', { name: 'Back up and apply selected settings' }).click();
    await profileTemplates.getByText('Selected template settings applied.').waitFor();
    await page.goto('/community-workshop?id=builtin%3Aofficial-baseline');
    await page.getByRole('button', { name: 'Unsubscribe', exact: true }).click();
    await page.getByRole('button', { name: 'Subscribe', exact: true }).waitFor();
    profileTemplates = await openProfileTemplates();
    assert.equal(await profileTemplates.locator('option[value^="official:"]').count(), 0);
    await profileTemplates.getByRole('combobox', { name: 'Template', exact: true }).selectOption({ label: 'Edited private fixture' });
    await profileTemplates.getByRole('button', { name: 'Preview settings', exact: true }).click();
    const players = profileTemplates.getByRole('row').filter({ hasText: 'Maximum players' });
    const xp = profileTemplates.getByRole('row').filter({ hasText: 'XPMultiplier' });
    assert.equal(await players.getByRole('cell').nth(2).textContent(), '70');
    assert.equal(await players.getByRole('cell').nth(3).textContent(), '82');
    assert.equal(await xp.getByRole('cell').nth(2).textContent(), '1');
    assert.equal(await xp.getByRole('cell').nth(3).textContent(), '2');
    await xp.getByRole('checkbox', { name: 'Apply XPMultiplier' }).uncheck();
    const profilesBefore = await (await page.request.get('/api/profiles')).json();
    await profileTemplates.getByRole('button', { name: 'Back up and apply selected settings' }).click();
    await profileTemplates.getByText('Selected template settings applied.').waitFor();
    const profilesAfter = await (await page.request.get('/api/profiles')).json();
    const before = profilesBefore.find(profile => profile.name === 'Workshop browser fixture');
    const after = profilesAfter.find(profile => profile.id === before.id);
    assert.equal(after.maxPlayers, 82);
    const config = await (await page.request.get('/api/profiles/' + after.id + '/ini/GameUserSettings')).json();
    assert.match(config.text, /XPMultiplier=1(?:\r?\n|$)/);
    for (const field of ['directory', 'gamePort', 'queryPort', 'rconPort']) assert.equal(after[field], before[field]);
    await page.goto('/community-workshop?installed=1');

    const edition = await page.evaluate(() => {
        const values = document.querySelector('meta[name="ark-editions"]').content.split(' ');
        const edition = values.find(value => value !== 'default');
        window.arkTheme.select(edition);
        window.arkTheme.update('transparency', 24);
        window.workshopNavigationMarker = 'same-document';
        return edition;
    });
    const assertTheme = async () => {
        await page.locator('html[data-edition="' + edition + '"]').waitFor();
        const current = await page.evaluate(() => ({
            marker: window.workshopNavigationMarker,
            opacity: document.documentElement.style.getPropertyValue('--theme-panel-opacity')
        }));
        assert.deepEqual(current, { marker: 'same-document', opacity: '76%' });
    };
    const communityCookie = process.env.ARK_TEST_COMMUNITY_COOKIE;
    if (communityCookie)
        await page.context().addCookies([{ name: 'ark-community-session', value: communityCookie,
            domain: new URL(baseURL).hostname, path: '/community-workshop', httpOnly: true, sameSite: 'Strict' }]);
    await page.getByRole('link', { name: 'Publish Edited private fixture', exact: true }).click();
    if (communityCookie) {
        const picker = page.getByLabel('My private template');
        await picker.waitFor();
        assert.deepEqual(await picker.locator('option').allTextContents(), ['Choose a template', 'Edited private fixture']);
        assert.equal(await page.getByText('Settings to share', { exact: true }).count(), 0);
        assert.equal(await page.getByLabel('Settings source').count(), 0);
        assert.equal(await page.getByRole('checkbox', { name: 'Share Workshop mods in load order' }).isChecked(), false);
        await assertTheme();
        await page.getByRole('link', { name: 'My Workshop', exact: true }).click();
        await page.waitForURL(/account=1/);
    } else {
        await page.getByLabel('Email address').waitFor();
        assert.equal(await page.getByRole('button', { name: 'Continue with Email' }).isDisabled(), true);
    }
    await assertTheme();
    await page.getByRole('navigation', { name: 'Community Workshop' }).getByRole('link', { name: 'Installed templates' }).click();
    await page.getByRole('heading', { name: 'Installed templates' }).waitFor();
    await assertTheme();
    await page.getByRole('link', { name: 'ARK Server Manager', exact: true }).click();
    await page.locator('[data-ready="true"]').waitFor();
    const modeToggle = page.getByRole('button', { name: 'Switch theme', includeHidden: true });
    await modeToggle.waitFor({ state: 'hidden' });
    await page.evaluate(() => window.arkTheme.toggle());
    assert.equal(await page.locator('html').getAttribute('data-edition'), edition);
    await page.evaluate(() => window.arkTheme.select('default'));
    await modeToggle.waitFor({ state: 'visible' });
    await modeToggle.click();
    await page.locator('html[data-theme="light"]').waitFor();
    await page.evaluate(active => window.arkTheme.select(active), edition);
    await modeToggle.waitFor({ state: 'hidden' });
    await page.getByRole('button', { name: 'New profile', exact: true }).first().click();
    assert.equal(await page.getByRole('button', { name: 'Import server' }).count(), 0);
    await page.getByLabel('Query port', { exact: true }).fill('27119');
    await page.getByLabel('Profile template').selectOption({ label: 'Edited private fixture' });
    await page.waitForFunction(() => [...document.querySelectorAll('input[type="number"]')].some(input =>
        input.value === '82' && input.closest('label')?.textContent.trim() === 'Maximum players'));
    await page.getByText('TEKWrapper is scheduled to install after the ARK server files are ready.').waitFor();
    assert.equal(await page.getByLabel('Installation directory', { exact: true }).inputValue(), '');
    assert.equal(await page.getByLabel('Query port', { exact: true }).inputValue(), '27119');
    await page.getByLabel('Profile name').fill('Private template clone');
    await page.getByRole('button', { name: 'Save profile' }).click();
    await page.getByRole('heading', { name: 'Private template clone' }).waitFor();
    assert.equal(await page.getByRole('link', { name: 'Export profile' }).count(), 0);
    await page.getByRole('link', { name: 'Community Workshop', exact: true }).click();
    await page.getByRole('link', { name: 'Installed templates', exact: true }).click();
    await page.getByLabel('Confirm restore').check();
    await page.getByRole('button', { name: 'Restore backup' }).click();
    await page.getByText('Previous settings restored.').waitFor();
    await page.getByRole('link', { name: 'Edit Edited private fixture', exact: true }).click();
    const confirmation = page.getByRole('checkbox', { name: 'Confirm removal', exact: true });
    await confirmation.waitFor();
    assert.ok(await confirmation.evaluate(checkbox => {
        const input = checkbox.getBoundingClientRect();
        const label = checkbox.nextElementSibling.getBoundingClientRect();
        return input.right <= label.left && Math.abs((input.top + input.bottom) - (label.top + label.bottom)) <= 2;
    }));
    await confirmation.check();
    await page.getByRole('button', { name: 'Remove private template' }).click();
    await page.getByText('Private template removed.').waitFor();
    assert.equal(await page.getByRole('link', { name: 'Edited private fixture', exact: true }).count(), 0);
    const spanish = await browser.newPage({ baseURL });
    await spanish.context().addCookies([{ name: '.AspNetCore.Culture', value: 'c=es|uic=es', url: baseURL }]);
    await spanish.goto('/community-workshop');
    await spanish.getByRole('heading', { name: 'Taller de la comunidad' }).waitFor();
    await spanish.getByRole('link', { name: 'Publicar plantilla' }).waitFor();
    await spanish.getByRole('link', { name: 'Ajustes oficiales del servidor' }).click();
    await spanish.getByRole('heading', { name: 'Ajustes oficiales del servidor' }).waitFor();
    await spanish.close();
    assert.deepEqual(failures, []);
    console.log('Verified private template editing and removal, Workshop theme persistence, and creation from Official and private templates.');
} finally { await browser.close(); }
