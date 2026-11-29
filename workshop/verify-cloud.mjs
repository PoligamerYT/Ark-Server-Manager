import assert from 'node:assert/strict';
import { randomBytes } from 'node:crypto';
import sharp from 'sharp';
import { Account, Client, ExecutionMethod, Functions, Query, Storage, TablesDB, Teams, Users } from 'node-appwrite';
import { endpoint, project, databaseId, functionId, bucketId, mediaDomain, moderatorsId } from './schema.mjs';
import { rowId, validatePackage } from './policy.mjs';

const testId = randomBytes(6).toString('hex');
const apiEndpoint = process.env.WORKSHOP_APPWRITE_ENDPOINT ?? endpoint;
const projectId = process.env.WORKSHOP_APPWRITE_PROJECT ?? project;
const client = () => new Client().setEndpoint(apiEndpoint).setProject(projectId);
const created = [];
let templateId, membershipId, screenshot, phase = 'initialization';
const chunks = [];
if (!process.env.WORKSHOP_APPWRITE_PROVISIONING_KEY && !process.stdin.isTTY)
    for await (const chunk of process.stdin) chunks.push(chunk);
const key = Buffer.concat(chunks).toString('utf8').trim() || process.env.WORKSHOP_APPWRITE_PROVISIONING_KEY;
if (!key) throw new Error('Supply the temporary test provisioning key over stdin.');
const admin = client().setKey(key);
const users = new Users(admin);
const tables = new TablesDB(admin);
const teams = new Teams(admin);
const storage = new Storage(admin);
const makeUser = async (suffix) => {
    const userId = randomBytes(16).toString('hex');
    const email = 'ark-workshop-' + testId + '-' + suffix + '@example.com';
    const password = randomBytes(24).toString('base64url');
    await users.create({ userId, email, password, name: 'Workshop Test ' + suffix });
    created.push(userId);
    await users.updateEmailVerification({ userId, emailVerification: true });
    const session = await users.createSession({ userId });
    const regular = client().setSession(session.secret);
    assert.equal((await new Account(regular).get()).$id, userId);
    return { userId, email, password, secret: session.secret, client: regular };
};
const call = async (user, action, data, expected = 200, headers = {}) => {
    phase = action + ' (' + expected + ')';
    const execution = await new Functions(user).createExecution({ functionId, method: ExecutionMethod.POST,
        body: JSON.stringify({ action, data }), headers: { 'content-type': 'application/json', ...headers } });
    if (execution.responseStatusCode !== expected && execution.errors)
        console.error(execution.errors.match(/Workshop operation failed \[[^\]]+\] ?[0-9]*/)?.[0] ?? 'Function execution failed.');
    assert.equal(execution.responseStatusCode, expected);
    return JSON.parse(execution.responseBody);
};
const denied = (error) => [401, 403, 404].includes(Number(error.code));
const samplePackage = '{"v":1,"g":"ase","s":{"3":2,"5":3}}';
const meta = { title: 'Verification ' + testId, category: 'PvE', tags: 'verification', changelog: 'Cloud integration',
    description: 'Temporary authorization integration fixture.', compatibility: '358.25', package: samplePackage };

try {
    const anonymous = client();
    await call(anonymous, 'health');
    const empty = await call(anonymous, 'browse', { category: 'PvE', tag: 'verification', sort: 'popular' });
    assert.ok(Array.isArray(empty.items));
    phase = 'set up ordinary cloud users';
    const a = await makeUser('A');
    const b = await makeUser('B');
    const moderator = await makeUser('M');
    assert.equal((await call(b.client, 'account')).id, b.userId);
    await call(anonymous, 'publish', { ...meta, id: '' }, 401);
    await call(b.client, 'publish', { ...meta, id: 'builtin:official-baseline' }, 422);
    phase = 'upload private WebP and thumbnail';
    const domain = process.env.WORKSHOP_APPWRITE_MEDIA_DOMAIN ?? (projectId === project ? mediaDomain : '');
    const base = domain ? 'https://' + domain : '';
    if (base) {
        const image = await sharp({ create: { width: 700, height: 450, channels: 3, background: '#4b789d' } }).webp().toBuffer();
        const tokenResponse = await fetch(apiEndpoint + '/account/jwts', { method: 'POST',
            headers: { 'x-appwrite-project': projectId, 'x-appwrite-session': b.secret, 'content-type': 'application/json' },
            body: JSON.stringify({ duration: 120 }) });
        assert.equal(tokenResponse.status, 201);
        const { jwt } = await tokenResponse.json();
        const result = await fetch(base + '/media/screenshot', { method: 'POST', body: image,
            headers: { 'content-type': 'image/webp', 'x-workshop-jwt': jwt } });
        assert.equal(result.status, 200);
        screenshot = (await result.json()).id;
        await call(a.client, 'publish', { ...meta, id: '', screenshots: [screenshot] }, 403);
    }
    const proposal = await call(b.client, 'publish',
        { ...meta, id: '', ownerId: a.userId, screenshots: screenshot ? [screenshot] : [] });
    templateId = proposal.id;
    const ownPending = await call(b.client, 'detail', { id: templateId });
    assert.equal(ownPending.item.ownerId, b.userId);
    assert.equal(ownPending.viewerSubscribed, true);
    await call(b.client, 'unsubscribe', { id: templateId }, 403);
    await call(anonymous, 'detail', { id: templateId }, 404);
    await call(a.client, 'publish', { ...meta, id: templateId }, 403);
    await call(a.client, 'delete', { id: templateId }, 403);
    await call(a.client, 'approve', { id: templateId }, 403);
    await call(a.client, 'takedown', { id: templateId }, 403);
    phase = 'direct TablesDB and Storage authorization';
    const table = { databaseId, tableId: 'templates', rowId: templateId };
    const file = { bucketId, fileId: rowId('preset', templateId, validatePackage(samplePackage).hash) };
    await assert.rejects(new TablesDB(a.client).updateRow({ ...table, data: { title: 'Unauthorized change' } }), denied);
    await assert.rejects(new TablesDB(a.client).deleteRow(table), denied);
    await assert.rejects(new Storage(a.client).updateFile({ ...file, name: 'unauthorized.json' }), denied);
    await assert.rejects(new Storage(a.client).deleteFile(file), denied);
    await assert.rejects(new Storage(a.client).getFileDownload(file), denied);
    assert.equal((await tables.getRow(table)).owner, b.userId);
    assert.equal((await storage.getFile(file)).$id, file.fileId);
    console.log('Two normal Appwrite accounts verified ownership via Function, TablesDB and Storage.');

    phase = 'setup confirmed test moderator';
    const membership = await teams.createMembership({ teamId: moderatorsId, userId: moderator.userId, roles: ['moderator'] });
    membershipId = membership.$id;
    assert.equal(membership.confirm, true);
    assert.equal((await call(moderator.client, 'account')).moderator, true);
    assert.ok((await call(moderator.client, 'moderation')).pending.some(entry => entry.id === templateId));
    if (screenshot) {
        const fileUrl = base + '/media/file?id=' + screenshot + '&template=' + templateId + '&version=1';
        phase = 'unapproved binary media access';
        assert.equal((await fetch(fileUrl)).status, 404);
    }
    await call(moderator.client, 'approve', { id: templateId });
    if (screenshot) {
        phase = 'published binary media access';
        const fileUrl = base + '/media/file?id=' + screenshot + '&template=' + templateId + '&version=1';
        const [full, thumbnail] = await Promise.all([fetch(fileUrl), fetch(fileUrl + '&thumbnail=1')]);
        assert.equal(full.status, 200);
        assert.equal(thumbnail.status, 200);
        assert.match(thumbnail.headers.get('content-type'), /^image\/webp/);
        const binary = async (response) => {
            const bytes = Buffer.from(await response.arrayBuffer());
            assert.equal(bytes.subarray(0, 4).toString('ascii'), 'RIFF', 'Image response is not a WebP container (' + bytes.length + ' bytes).');
            return bytes;
        };
        const [large, small] = await Promise.all([sharp(await binary(full)).metadata(),
            sharp(await binary(thumbnail)).metadata()]);
        assert.equal(large.width, 700);
        assert.equal(small.width, 400);
        console.log('Private upload, cross-owner identity checks, published WebP and the dedicated thumbnail verified.');
    }
    const discovered = await call(anonymous, 'browse', { category: 'PvE', tag: 'verification', search: testId, sort: 'recent' });
    assert.ok(discovered.items.some(entry => entry.id === templateId));
    assert.equal((await call(anonymous, 'download', { id: templateId, version: '1' })).package, samplePackage);
    assert.equal((await call(anonymous, 'detail', { id: templateId })).item.subscribers, 1);
    await call(a.client, 'subscribe', { id: templateId });
    await call(a.client, 'subscribe', { id: templateId });
    await call(b.client, 'subscribe', { id: templateId });
    assert.equal((await call(anonymous, 'detail', { id: templateId })).item.subscribers, 2);
    assert.ok((await call(a.client, 'subscriptions')).some(item => item.id === templateId));
    await call(b.client, 'unsubscribe', { id: templateId }, 403);
    await call(a.client, 'unsubscribe', { id: templateId });
    await call(a.client, 'unsubscribe', { id: templateId });
    await call(a.client, 'subscribe', { id: templateId });
    await call(a.client, 'rate', { id: templateId, rating: 4 });
    await call(a.client, 'comment', { id: templateId, text: 'Temporary comment' });
    await call(a.client, 'report', { id: templateId, text: 'Temporary report' });
    const detail = await call(anonymous, 'detail', { id: templateId });
    assert.equal(detail.item.subscribers, 2);
    assert.equal(detail.item.rating, 4);
    assert.equal(detail.comments[0].text, 'Temporary comment');
    assert.equal(detail.comments[0].creatorId, a.userId);
    assert.equal(detail.comments[0].canRemove, false);
    assert.equal(detail.comments[0].creatorModerator, false);
    const commentId = detail.comments[0].id;
    await call(b.client, 'profile', { name: 'Verification rename', bio: '<p class="intro">Workshop profile</p>' });
    const renamed = await call(anonymous, 'browse', { category: 'PvE', tag: 'verification', search: testId, sort: 'recent' });
    assert.equal(renamed.items.find(entry => entry.id === templateId).creator, 'Verification rename');
    const publicProfile = await call(anonymous, 'public-profile', { id: b.userId });
    assert.equal(publicProfile.name, 'Verification rename');
    assert.equal(publicProfile.bio, '<p class="intro">Workshop profile</p>');
    assert.ok(publicProfile.uploads.some(item => item.id === templateId));
    const viewer = await call(a.client, 'detail', { id: templateId });
    assert.equal(viewer.comments[0].canRemove, true);
    assert.equal(viewer.viewerRating, 4);
    assert.equal(viewer.viewerSubscribed, true);
    await call(a.client, 'rate', { id: templateId, rating: 5 });
    const rerated = await call(anonymous, 'detail', { id: templateId });
    assert.equal(rerated.item.rating, 5);
    assert.equal(rerated.item.ratings, 1);
    await call(a.client, 'unrate', { id: templateId });
    const unrated = await call(a.client, 'detail', { id: templateId });
    assert.equal(unrated.item.ratings, 0);
    assert.equal(unrated.viewerRating, null);
    await call(b.client, 'rate', { id: templateId, rating: 5 }, 403);
    await call(b.client, 'remove-comment', { id: templateId, commentId }, 403);
    await call(moderator.client, 'remove-comment', { id: templateId, commentId });
    assert.ok(!(await call(anonymous, 'detail', { id: templateId })).comments.some(comment => comment.id === commentId));
    await call(moderator.client, 'comment', { id: templateId, text: 'Moderator verification comment' });
    const moderatorComment = (await call(anonymous, 'detail', { id: templateId })).comments.find(comment => comment.creatorId === moderator.userId);
    assert.ok(moderatorComment?.creatorModerator);
    assert.equal(moderatorComment.creatorRole, 'moderator');
    const moderatorProfile = await call(anonymous, 'public-profile', { id: moderator.userId, sourceComment: moderatorComment.id });
    assert.ok(moderatorProfile.moderator);
    assert.equal(moderatorProfile.role, 'moderator');
    const revisedTitle = meta.title + ' revised';
    const revisedPackage = '{"v":1,"g":"ase","s":{"3":4,"5":3}}';
    await call(b.client, 'publish', { ...meta, id: templateId, baseVersion: '999', title: revisedTitle, package: revisedPackage }, 409);
    await call(b.client, 'publish', { ...meta, id: templateId, baseVersion: '1', title: revisedTitle, package: revisedPackage, changelog: 'Second revision' });
    assert.equal((await call(anonymous, 'detail', { id: templateId })).item.version, '1');
    assert.equal((await call(anonymous, 'download', { id: templateId, version: '1' })).package, samplePackage);
    await call(moderator.client, 'approve', { id: templateId });
    const revised = await call(anonymous, 'detail', { id: templateId });
    assert.equal(revised.item.version, '2');
    assert.equal(revised.item.title, revisedTitle);
    assert.equal((await call(anonymous, 'download', { id: templateId, version: '2' })).package, revisedPackage);
    await call(b.client, 'delete', { id: templateId });
    await call(b.client, 'detail', { id: templateId }, 404);
    await call(anonymous, 'download', { id: templateId, version: '2' }, 404);
    console.log('Cloud publication, moderation, search, download, rating, subscriptions, reports and version lifecycle verified.');
    phase = 'verify keyless token exchange and sign-out';
    let exchangePath, exchangeData;
    try {
        phase = 'create one-time synthetic code';
        const token = await users.createToken({ userId: a.userId, length: 6, expire: 60 });
        exchangePath = 'token';
        exchangeData = { userId: a.userId, secret: token.secret };
    } catch (error) {
        if (Number(error.code) !== 401 || error.type !== 'general_unauthorized_scope') throw error;
        exchangePath = 'email';
        exchangeData = { email: a.email, password: a.password };
    }
    phase = 'create keyless ' + exchangePath + ' session';
    const response = await fetch(apiEndpoint + '/account/sessions/' + exchangePath, { method: 'POST',
        headers: { 'X-Appwrite-Project': projectId, 'content-type': 'application/json' },
        body: JSON.stringify(exchangeData) });
    assert.ok(response.ok, 'Keyless token exchange returned ' + response.status);
    const cookieName = 'a_session_' + projectId;
    const cookie = JSON.parse(response.headers.get('x-fallback-cookies') ?? '{}')[cookieName] ??
        response.headers.getSetCookie().find(value => value.startsWith(cookieName + '='))?.slice(cookieName.length + 1).split(';')[0];
    assert.ok(cookie, 'Keyless exchange did not provide a session cookie');
    const encoded = decodeURIComponent(cookie);
    phase = 'validate keyless session cookie credentials';
    const ephemeral = new Account(client().setSession(encoded));
    assert.equal((await ephemeral.get()).$id, a.userId);
    phase = 'revoke keyless session';
    await ephemeral.deleteSession({ sessionId: 'current' });
    await assert.rejects(ephemeral.get(), denied);
    console.log('Keyless ' + exchangePath + ' session exchange, cookie and cloud sign-out verified.');

} catch (error) {
    console.error(phase + ': ' + (error.code ?? error.name) + ' ' + (error.type ?? (error.actual === undefined ? String(error.message).slice(0, 100) : 'actual=' + error.actual + ' ' + String(error.message).split('\n')[0])));
    process.exitCode = 1;
} finally {
    let failed = false;
    const cleanup = async (operation) => { try { await operation(); } catch { failed = true; } };
    if (membershipId) await cleanup(() => teams.deleteMembership({ teamId: moderatorsId, membershipId }));
    if (templateId) {
        const list = (tableId) => tables.listRows({ databaseId, tableId, queries: [Query.equal('template', [templateId]), Query.limit(100)] });
        for (const tableId of ['versions', 'interactions']) {
            await cleanup(async () => {
                const { rows } = await list(tableId);
                for (const row of rows) {
                    await cleanup(() => tables.deleteRow({ databaseId, tableId, rowId: row.$id }));
                    if (tableId === 'versions') {
                        try { await storage.deleteFile({ bucketId, fileId: row.asset }); }
                        catch (error) { if (Number(error.code) !== 404) failed = true; }
                    }
                }
            });
        }
        await cleanup(() => tables.deleteRow({ databaseId, tableId: 'templates', rowId: templateId }));
    }
    if (screenshot) await cleanup(async () => {
        const object = await tables.getRow({ databaseId, tableId: 'media', rowId: screenshot });
        await tables.deleteRow({ databaseId, tableId: 'media', rowId: screenshot });
        for (const fileId of new Set([object.asset, object.thumb].filter(Boolean)))
            await cleanup(() => storage.deleteFile({ bucketId, fileId }));
    });
    for (const userId of created) {
        await cleanup(async () => {
            try { await tables.deleteRow({ databaseId, tableId: 'profiles', rowId: userId }); }
            catch (error) { if (Number(error.code) !== 404) throw error; }
        });
        await cleanup(() => users.delete({ userId }));
    }
    if (failed) {
        console.error('Some test fixtures require cleanup.');
        process.exitCode = 1;
    }
}
