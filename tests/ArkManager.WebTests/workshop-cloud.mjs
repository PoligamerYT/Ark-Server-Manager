import assert from 'node:assert/strict';
import { randomBytes } from 'node:crypto';
import { createRequire } from 'node:module';
import { chromium } from 'playwright-core';

const require = createRequire(new URL('../../workshop/package.json', import.meta.url));
const { Client, Query, Storage, TablesDB, Users } = require('node-appwrite');
const sharp = require('sharp');
const key = process.env.WORKSHOP_APPWRITE_PROVISIONING_KEY;
const adminPassword = process.env.ARK_TEST_PASSWORD;
assert.ok(adminPassword, 'Set ARK_TEST_PASSWORD for a disposable local manager.');
const endpoint = process.env.WORKSHOP_APPWRITE_ENDPOINT ?? 'https://nyc.cloud.appwrite.io/v1';
const project = process.env.WORKSHOP_APPWRITE_PROJECT ?? '6b0ac5a30030d8f8bf9b';
const baseURL = process.env.ARK_TEST_URL ?? 'http://127.0.0.1:5080';
assert.ok(key, 'Supply the temporary fixture key only to this browser test process.');

const client = new Client().setEndpoint(endpoint).setProject(project).setKey(key);
const users = new Users(client);
const tables = new TablesDB(client);
const files = new Storage(client);
const databaseId = 'ark-workshop-v1';
const bucketId = 'ark-workshop-presets-v1';
const fixture = randomBytes(8).toString('hex');
const email = 'ark-browser-' + fixture + '@example.com';
const browser = await chromium.launch({ channel: 'msedge', headless: true });
let userId, phase = 'opening Workshop';
const messages = [];
const attempt = async (operation) => { try { return await operation(); } catch { return null; } };
try {
    const page = await browser.newPage({ baseURL, viewport: { width: 390, height: 844 } });
    page.on('pageerror', error => messages.push(error.name));
    await page.goto('/community-workshop');
    await page.getByText(/No community templates match|Discover templates/).first().waitFor();
    assert.equal(await page.getByText(/catalog is offline/i).count(), 0);
    assert.equal((await page.request.get('/api/profiles')).status(), 401);
    await page.goto('/login');
    await page.getByLabel('Administrator password').fill(adminPassword);
    await page.getByRole('button', { name: 'Sign in', exact: true }).click();
    await page.locator('[data-ready="true"]').waitFor();
    await page.getByRole('button', { name: 'New profile', exact: true }).click();
    await page.getByLabel('Profile template').selectOption('official:pvp');
    await page.getByLabel('Profile name').fill('Workshop browser profile ' + fixture);
    await page.getByRole('button', { name: 'Save profile' }).click();
    await page.getByRole('link', { name: 'Save as template', exact: true }).click();
    const templateName = 'Private publishing fixture ' + fixture;
    await page.getByLabel('Template name').fill(templateName);
    await page.getByRole('button', { name: 'Save private template' }).click();
    await page.getByRole('link', { name: 'Publish ' + templateName, exact: true }).click();
    phase = 'requesting email OTP from the panel';
    await page.getByLabel('Email address').fill(email);
    await page.getByRole('button', { name: 'Continue with Email' }).click();
    await page.getByLabel('Six-digit code').waitFor();
    const match = await users.list({ queries: [Query.equal('email', [email]), Query.limit(1)] });
    userId = match.users[0]?.$id;
    assert.ok(userId, 'The panel started an Appwrite registration');

    phase = 'exchanging an Appwrite email code in the panel';
    const response = await fetch(endpoint + '/account/tokens/email', { method: 'POST',
        headers: { 'x-appwrite-project': project, 'x-appwrite-key': key, 'content-type': 'application/json' },
        body: JSON.stringify({ userId, email }) });
    assert.equal(response.status, 201);
    const token = await response.json();
    assert.match(typeof token.secret === 'string' && /^[0-9]{6}$/.test(token.secret) ? 'numeric' : 'other', /^numeric$/);
    const otpInput = page.getByLabel('Six-digit code');
    await otpInput.fill(token.secret);
    assert.equal(await otpInput.evaluate(input => input.validity.valid), true);
    await page.getByRole('button', { name: 'Verify and continue' }).click();
    await page.getByRole('heading', { name: 'Publish Template', exact: true }).waitFor();
    await page.getByText('Signed in to Community Workshop.').waitFor();
    assert.equal(await page.getByLabel('My private template').locator('option:checked').textContent(), templateName);
    assert.equal(await page.getByText('Settings to share', { exact: true }).count(), 0);
    assert.equal((await users.get({ userId })).emailVerification, true);
    phase = 'publishing a preset with a browser-optimized image';
    await page.getByLabel('Title', { exact: true }).fill('Workshop browser fixture ' + fixture);
    await page.getByLabel('Description', { exact: true }).fill('Temporary browser verification template.');
    const png = await sharp({ create: { width: 1040, height: 640, channels: 3, background: '#41607e' } }).png().toBuffer();
    await page.getByLabel('Screenshots (up to three)').setInputFiles({ name: 'fixture.png', mimeType: 'image/png', buffer: png });
    await page.getByRole('button', { name: 'Submit for review', exact: true }).click();
    await page.getByText('Template submitted for review.').waitFor();
    await page.getByRole('heading', { name: 'Workshop browser fixture ' + fixture }).waitFor();
    assert.equal(await page.getByRole('heading', { name: 'Apply to a server' }).count(), 0);
    await page.reload();
    await page.getByRole('link', { name: 'My Workshop' }).waitFor();
    await page.getByRole('button', { name: 'Sign out' }).click();
    await page.getByText('Signed out of Community Workshop.').waitFor();
    assert.equal(await page.getByRole('link', { name: 'My Workshop' }).count(), 0);
    assert.deepEqual(messages, []);
    console.log('Live browser OTP request and code exchange, persistent session, resume publish, screenshot upload and sign-out verified.');
} catch (error) {
    console.error('Workshop browser failed while ' + phase + ' (' + error.name + ').');
    if (error.name === 'AssertionError') console.error(String(error.message).split('\n')[0]);
    process.exitCode = 1;
} finally {
    await browser.close();
    const cleanup = async (work) => {
        try { await work(); } catch { process.exitCode = 1; console.error('Cloud browser fixture cleanup failed.'); }
    };
    if (!userId) {
        const result = await attempt(() => users.list({ queries: [Query.equal('email', [email]), Query.limit(1)] }));
        userId = result?.users[0]?.$id;
    }
    if (userId) {
        const rows = (tableId, id, field = 'owner') => tables.listRows({
            databaseId, tableId, queries: [Query.equal(field, [id]), Query.limit(50)]
        });
        const remove = (tableId, rowId) => tables.deleteRow({ databaseId, tableId, rowId });
        await cleanup(async () => {
            const own = await rows('templates', userId);
            for (const template of own.rows) {
                const releases = await rows('versions', template.$id, 'template');
                for (const release of releases.rows) {
                    await remove('versions', release.$id);
                    await attempt(() => files.deleteFile({ bucketId, fileId: release.asset }));
                }
                await remove('templates', template.$id);
            }
            const media = await rows('media', userId);
            for (const item of media.rows) {
                await remove('media', item.$id);
                await files.deleteFile({ bucketId, fileId: item.asset });
                if (item.thumb && item.thumb !== item.asset) await files.deleteFile({ bucketId, fileId: item.thumb });
            }
        });
        await cleanup(() => users.delete({ userId }));
    }
}
