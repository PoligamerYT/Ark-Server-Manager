import { randomBytes } from 'node:crypto';
import { Account, Client, Query, Storage, TablesDB, Teams } from 'node-appwrite';
import { handleMedia, requireMedia } from './media.mjs';
import { InputFile } from 'node-appwrite/file';
import { bucketId, categories, databaseId, moderatorsId } from './schema.mjs';
import { contract, hash, isId, plain, reject, requireModerator, requireOwner, rowId, tags, validId,
    validatePackage, workshopStaffRole, WorkshopError } from './policy.mjs';

const pageSize = 18;
const commentPageSize = 12;
const maxVersions = 20;
const published = 'published';
const pending = 'pending';
const official = contract.baseline.listing;
const database = { databaseId };
const iso = () => new Date().toISOString();
const readJson = (value) => JSON.parse(value);
const eq = (column, value) => Query.equal(column, [value]);
const order = (column) => Query.orderDesc(column);
const defaultName = (id) => 'Survivor ' + hash(id).slice(0, 6).toUpperCase();

async function confirmedStaff(teams, userIds) {
    const staff = new Map();
    try {
        const { memberships } = await teams.listMemberships({ teamId: moderatorsId,
            queries: [Query.equal('userId', userIds), Query.limit(userIds.length)] });
        for (const member of memberships) {
            const role = workshopStaffRole(member);
            if (role && userIds.includes(member.userId)) staff.set(member.userId, role);
        }
    } catch (error) {
        if (![401, 403, 404, 429, 500, 502, 503, 504].includes(Number(error.code))) throw error;
    }
    return staff;
}

export default async ({ req, res, error }) => {
    try {
        const client = new Client().setEndpoint(process.env.APPWRITE_FUNCTION_API_ENDPOINT)
            .setProject(process.env.APPWRITE_FUNCTION_PROJECT_ID);
        const key = req.headers['x-appwrite-key'];
        if (!key) reject(503);
        const backend = new Workshop(client.setKey(key));
        if (req.path.startsWith('/media/')) {
            const user = await backend.identity(req.headers, true);
            return await handleMedia(backend, req, res, user);
        }
        if (req.method !== 'POST') reject(405);
        if (Buffer.byteLength(req.bodyText ?? '') > 18_000) reject(413);
        let input;
        try { input = JSON.parse(req.bodyText); } catch { reject(400); }
        if (!input || typeof input.action !== 'string') reject(400);
        if (input.action === 'health') return res.json({ contract: contract.v });
        const user = await backend.identity(req.headers);
        const result = await backend.dispatch(input.action, input.data ?? {}, user);
        return res.json(result);
    } catch (exception) {
        if (exception instanceof WorkshopError) return res.json({ error: 'Workshop request failed' }, exception.status);
        const status = Number(exception.code);
        error('Workshop operation failed [' + (String(exception.type ?? exception.name).replace(/[^a-z0-9_-]/gi, '').slice(0, 80)) +
            '] ' + (Number.isInteger(status) ? status : ''));
        return res.json({ error: 'Workshop request failed' },
            [401, 403, 404, 409, 413, 429, 507].includes(status) ? status : 503);
    }
};

export class Workshop {
    constructor(client) {
        this.rows = new TablesDB(client);
        this.files = new Storage(client);
        this.teams = new Teams(client);
        this.connection = client.config;
    }

    async identity(headers, domain = false) {
        const claimed = headers['x-appwrite-user-id'];
        const jwt = domain ? headers['x-workshop-jwt'] : headers['x-appwrite-user-jwt'];
        if (!jwt || (!domain && !claimed)) return null;
        const client = new Client().setEndpoint(process.env.APPWRITE_FUNCTION_API_ENDPOINT)
            .setProject(process.env.APPWRITE_FUNCTION_PROJECT_ID).setJWT(jwt);
        const account = await new Account(client).get();
        if ((!domain && account.$id !== claimed) || !account.status || !account.emailVerification) reject(401);
        const userId = account.$id;
        const [profile, staff] = await Promise.all([this.get('profiles', userId), confirmedStaff(new Teams(client), [userId])]);
        return { id: userId, name: profile?.name ?? defaultName(userId),
            bio: profile?.bio ?? '', avatar: profile?.avatar || null, suspended: profile?.suspended === 1,
            moderator: staff.has(userId), role: staff.get(userId) ?? null };
    }

    async dispatch(action, input, user) {
        if (action === 'browse') return this.browse(input);
        if (action === 'detail') return this.detail(validId(input.id), user, input.commentsAfter);
        if (action === 'public-profile') return this.publicProfile(input, user);
        if (action === 'download') return this.download(input);
        if (action === 'installed') return this.installed(input.ids);
        if (!user) reject(401);
        if (action === 'account') return this.account(user);
        if (action === 'subscriptions') return this.subscriptions(user);
        if (action === 'moderation') {
            requireModerator(user);
            return this.moderation();
        }
        if (user.suspended) reject(403);
        await this.rateLimit('writes', user.id, 45, 3600);
        switch (action) {
            case 'publish': return this.publish(input, user);
            case 'profile':
                {
                const fields = { name: plain(input.name, 40, 2), bio: plain(input.bio, 2500) };
                if (input.avatar) {
                    await requireMedia(this, user, input.avatar, 'avatar');
                    fields.avatar = input.avatar;
                }
                if (input.removeAvatar === true) fields.avatar = '';
                if (await this.get('profiles', user.id)) await this.set('profiles', user.id, fields);
                else await this.create('profiles', user.id, { avatar: '', ...fields, suspended: 0 });
                }
                return { ok: true };
            case 'approve': case 'takedown': case 'suspend': case 'dismiss':
                requireModerator(user);
                return this.moderate(action, validId(input.id), user);
            case 'delete': return this.remove(validId(input.id), user);
            case 'remove-comment': return this.removeComment(validId(input.id), validId(input.commentId), user);
            case 'subscribe-default': return this.subscription(official.id, user, true, true);
            case 'subscribe': case 'unsubscribe': return this.subscription(validId(input.id), user, action === 'subscribe');
            case 'rate': case 'unrate': case 'comment': case 'report':
                return this.interact(action, input, user);
            default: return reject(404);
        }
    }

    async readAsset(fileId, maximum) {
        if (!isId(fileId)) reject(503);
        const { endpoint, project, key } = this.connection;
        const response = await fetch(endpoint + '/storage/buckets/' + bucketId + '/files/' + fileId + '/download', {
            headers: { 'X-Appwrite-Project': project, 'X-Appwrite-Key': key },
            redirect: 'error', signal: AbortSignal.timeout(8000)
        });
        if (response.status === 404) reject(404);
        if (!response.ok || Number(response.headers.get('content-length')) > maximum) reject(503);
        // The SDK parses JSON downloads into objects before returning them. Preserve exact bytes for hashing.
        const bytes = new Uint8Array(await response.arrayBuffer());
        if (bytes.length === 0 || bytes.length > maximum) reject(503);
        return bytes;
    }

    async get(tableId, rowId, transactionId) {
        try { return await this.rows.getRow({ ...database, tableId, rowId, transactionId }); }
        catch (exception) { if (Number(exception.code) === 404) return null; throw exception; }
    }
    async must(table, id, transaction) {
        return await this.get(table, id, transaction) ?? reject(404);
    }
    async list(tableId, queries = [], limit = pageSize, transactionId) {
        const result = await this.rows.listRows({ ...database, tableId, queries: [...queries, Query.limit(limit)],
            transactionId, total: false });
        return result.rows;
    }
    create(tableId, rowId, data, transactionId) {
        return this.rows.createRow({ ...database, tableId, rowId, data, permissions: [], transactionId });
    }
    set(tableId, rowId, data, transactionId) {
        return this.rows.updateRow({ ...database, tableId, rowId, data, transactionId });
    }
    put(tableId, rowId, data, transactionId) {
        return this.rows.upsertRow({ ...database, tableId, rowId, data, permissions: [], transactionId });
    }
    async delete(tableId, rowId, transactionId) {
        try { await this.rows.deleteRow({ ...database, tableId, rowId, transactionId }); }
        catch (exception) { if (Number(exception.code) !== 404) throw exception; }
    }
    async atomic(operation) {
        const transaction = await this.rows.createTransaction({ ttl: 60 });
        const transactionId = transaction.$id;
        try {
            const value = await operation(transactionId);
            await this.rows.updateTransaction({ transactionId, commit: true });
            return value;
        } catch (exception) {
            try { await this.rows.updateTransaction({ transactionId, rollback: true }); } catch { /* TTL expires it. */ }
            throw exception;
        }
    }

    async browse(input) {
        const expressions = [eq('status', published)];
        if (input.category) {
            if (!categories.includes(input.category)) reject();
            expressions.push(eq('category', input.category));
        }
        if (input.tag) expressions.push(Query.contains('tags', tags(plain(input.tag, 24, 1))));
        if (input.search) {
            const term = plain(input.search, 80).replace(/[^\p{L}\p{N} -]/gu, ' ');
            if (term.length < 3) return { items: [], next: null };
            expressions.push(Query.search('title', term));
        }
        expressions.push(order(({ popular: 'subscribers', rated: 'rating' })[input.sort] ?? 'updated'));
        if (input.cursor) expressions.push(Query.cursorAfter(validId(input.cursor)));
        const [rows, featured] = await Promise.all([this.list('templates', expressions, pageSize + 1),
            input.cursor ? null : this.get('templates', official.id)]);
        const page = rows.slice(0, pageSize).filter(row => row.$id !== official.id);
        if (featured?.status === published) page.push(featured);
        const items = await this.summaries(page);
        const listing = featured?.status === published ? items.pop() : null;
        return { items, official: listing, publicProfiles: true,
            next: rows.length > pageSize ? rows[pageSize - 1].$id : null };
    }

    summary(row, candidate) {
        const meta = candidate ?? readJson(row.detail);
        return { id: row.$id, ownerId: row.owner, creator: meta.creator, title: meta.title, category: meta.category,
            tags: meta.tags, description: meta.description, version: String(candidate ? row.pending : row.latest || row.pending),
            status: candidate ? pending : row.status, subscribers: row.subscribers ?? 0, rating: row.rating, ratings: row.ratings,
            compatibility: meta.compatibility, cover: meta.cover ?? null };
    }

    async summaries(rows) {
        if (!rows.length) return [];
        const owners = [...new Set(rows.map(row => row.owner))];
        const profiles = await this.list('profiles', [Query.equal('$id', owners)], owners.length);
        const names = new Map(profiles.filter(profile => !profile.suspended).map(profile => [profile.$id, profile.name]));
        return rows.map(row => {
            const item = this.summary(row);
            item.creator = names.get(row.owner) ?? item.creator;
            return item;
        });
    }

    async detail(id, user, commentsAfter) {
        const row = await this.must('templates', id);
        const allowed = user?.id === row.owner || user?.moderator;
        if (row.status === 'removed' || (row.status !== published && !allowed)) reject(404);
        const visible = row.status === published;
        const comments = [eq('kind', 'comment'), eq('template', id), order('$createdAt'), order('$id')];
        if (visible && commentsAfter) {
            const cursor = await this.get('interactions', validId(commentsAfter));
            if (cursor) {
                if (cursor.kind !== 'comment' || cursor.template !== id) reject(404);
                comments.push(Query.cursorAfter(cursor.$id));
            }
        }
        const [releases, messages, profile, vote, subscription] = await Promise.all([
            this.list('versions', [eq('template', id)], maxVersions),
            visible ? this.list('interactions', comments, commentPageSize + 1) : [],
            this.get('profiles', row.owner),
            visible && user && user.id !== row.owner ? this.get('interactions', rowId('interaction', 'rate', id, user.id)) : null,
            visible && user ? this.get('interactions', rowId('interaction', 'subscribe', id, user.id)) : null
        ]);
        const candidate = allowed ? releases.find(version => version.number === row.pending) : null;
        const item = this.summary(row, row.status !== published && candidate ? readJson(candidate.data).meta : null);
        if (profile && !profile.suspended) item.creator = profile.name;
        const page = messages.slice(0, commentPageSize);
        const authors = new Map([[row.owner, profile]]);
        const otherAuthors = [...new Set(page.map(message => message.owner))].filter(owner => owner !== row.owner);
        const [profiles, staff] = await Promise.all([
            otherAuthors.length ? this.list('profiles', [Query.equal('$id', otherAuthors)], otherAuthors.length) : [],
            confirmedStaff(this.teams, [row.owner, ...otherAuthors])
        ]);
        for (const author of profiles) authors.set(author.$id, author);
        const creatorRole = profile?.suspended ? null : staff.get(row.owner) ?? null;
        return { item, avatar: profile?.suspended ? null : profile?.avatar || null, publicProfiles: true,
            creatorRole, creatorModerator: creatorRole !== null,
            pending: Boolean(candidate), versions: releases.filter(version => version.status === published || allowed)
            .sort((first, second) => second.number - first.number).map(version => ({
                version: String(version.number), changelog: readJson(version.data).changelog, hash: version.hash,
                bytes: version.bytes, date: version.$createdAt, status: version.status, screenshots: readJson(version.data).screenshots ?? []
            })), viewerRating: vote?.score ?? null, viewerSubscribed: user?.id === row.owner || subscription?.state === 'active',
            nextComments: messages.length > commentPageSize ? messages[commentPageSize - 1].$id : null,
            comments: page.map(message => {
                const { creator, message: text } = readJson(message.text);
                const author = authors.get(message.owner);
                const creatorRole = author?.suspended ? null : staff.get(message.owner) ?? null;
                return { id: message.$id, creator: author && !author.suspended ? author.name : creator,
                    avatar: author && !author.suspended ? author.avatar || null : null, text, date: message.$createdAt,
                    creatorId: author?.suspended ? null : message.owner,
                    creatorRole, creatorModerator: creatorRole !== null,
                    canRemove: Boolean(user && !user.suspended && (user.moderator || user.id === message.owner)),
                    isTemplateAuthor: message.owner === row.owner };
            }) };
    }

    async installed(ids) {
        if (!Array.isArray(ids) || ids.length > 30 || ids.some(id => !isId(id))) reject();
        if (ids.length === 0) return {};
        const rows = await this.list('templates', [Query.equal('$id', ids), eq('status', published)], 30);
        return Object.fromEntries((await this.summaries(rows)).map(item => [item.id, item]));
    }

    async account(user) {
        const owned = await this.list('templates', [eq('owner', user.id), order('$createdAt')], 50);
        return { id: user.id, name: user.name, bio: user.bio, moderator: user.moderator, role: user.role ?? null, avatar: user.avatar, suspended: user.suspended,
            uploads: owned.filter(row => row.status !== 'removed').map(row => ({ ...this.summary(row), creator: user.name })), favorites: [] };
    }

    async subscriptions(user) {
        const rows = await this.list('interactions', [eq('kind', 'subscribe'), eq('owner', user.id), eq('state', 'active'), order('$createdAt')], 100);
        const ids = rows.map(row => row.template);
        const subscribed = [];
        for (let offset = 0; offset < ids.length; offset += 30)
            subscribed.push(...Object.values(await this.installed(ids.slice(offset, offset + 30))));
        return subscribed;
    }

    async publicProfile({ id, sourceComment }, user) {
        if (typeof id !== 'string' || !/^[a-zA-Z0-9][a-zA-Z0-9._-]{0,35}$/.test(id)) reject(404);
        const [profile, releases] = await Promise.all([
            this.get('profiles', id),
            this.list('templates', [eq('owner', id), eq('status', published), order('$createdAt')], 50)
        ]);
        if (profile?.suspended) reject(404);
        let commenterName;
        if (!profile && releases.length === 0 && user?.id !== id) {
            const comment = isId(sourceComment) ? await this.get('interactions', sourceComment) : null;
            if (comment?.kind !== 'comment' || comment.owner !== id) reject(404);
            const template = await this.get('templates', comment.template);
            if (template?.status !== published) reject(404);
            commenterName = readJson(comment.text).creator;
        }
        const uploads = releases.map(row => ({ ...this.summary(row), ...(profile ? { creator: profile.name } : {}) }));
        const staff = await confirmedStaff(this.teams, [id]);
        return { id, name: profile?.name ?? uploads[0]?.creator ?? commenterName ?? defaultName(id),
            bio: profile?.bio ?? '', avatar: profile?.avatar || null, uploads, moderator: staff.has(id), role: staff.get(id) ?? null };
    }

    async seedOfficial() {
        const existing = await this.get('templates', official.id);
        if (existing) {
            if (existing.owner !== official.owner) throw new Error('The official listing ID belongs to a different account.');
            return;
        }
        const version = Number(contract.baseline.version);
        const raw = JSON.stringify({ v: contract.v, g: contract.edition, s: { 0: 1, ...contract.baseline.values } });
        const pkg = validatePackage(raw);
        const asset = rowId('preset', official.id, pkg.hash);
        const profile = await this.get('profiles', official.owner);
        const meta = { title: official.title, description: official.description, category: 'PvE', tags: ['official', 'pve', 'pvp'],
            creator: profile?.name ?? defaultName(official.owner), compatibility: '', cover: null };
        let uploaded = false;
        try {
            await this.files.createFile({ bucketId, fileId: asset, file: InputFile.fromBuffer(Buffer.from(raw), 'preset.json'), permissions: [] });
            uploaded = true;
        } catch (error) {
            if (Number(error.code) !== 409) throw error;
        }
        try {
            await this.atomic(async transaction => {
                await this.create('templates', official.id, { owner: official.owner, status: published, category: meta.category,
                    title: meta.title, tags: meta.tags, updated: iso(), downloads: 0, trending: 0, trendPeriod: '',
                    latest: version, pending: 0, rating: 0, ratings: 0, subscribers: 1, detail: JSON.stringify(meta) }, transaction);
                await this.writeSubscription(official.id, official.owner, 'active', transaction);
                await this.create('versions', rowId('version', official.id, version), { template: official.id, number: version,
                    status: published, asset, hash: pkg.hash, bytes: pkg.bytes,
                    data: JSON.stringify({ meta, changelog: '', screenshots: [] }) }, transaction);
            });
        } catch (error) {
            if (Number(error.code) !== 409 || (await this.get('templates', official.id))?.owner !== official.owner) throw error;
        }
        if (uploaded) await this.bump('storage', 'all', 1, pkg.bytes);
    }

    async ensureOwnerSubscriptions() {
        let cursor;
        for (;;) {
            const rows = await this.list('templates', [Query.orderAsc('$id'), ...(cursor ? [Query.cursorAfter(cursor)] : [])], 50);
            for (const row of rows)
                if (row.status !== 'removed')
                    await this.subscription(row.$id, { id: row.owner }, true, true);
            if (rows.length < 50) return;
            cursor = rows.at(-1).$id;
        }
    }

    async publish(input, user) {
        const pkg = validatePackage(input.package);
        const meta = { title: plain(input.title, 100, 3), description: plain(input.description, 1800, 5),
            category: plain(input.category, 24, 1), tags: tags(input.tags), compatibility: plain(input.compatibility, 40),
            creator: user.name };
        const normalizedTitle = meta.title.normalize('NFKC').toLowerCase().replace(/[^a-z]/g, '');
        if (!categories.includes(meta.category) || ['officialserversettingsbaseline', 'officiallikearksurvivalevolved'].includes(normalizedTitle) ||
            (meta.compatibility && !/^[0-9][0-9A-Za-z.+ -]{0,39}$/.test(meta.compatibility))) reject();
        const changelog = plain(input.changelog, 700);
        const screenshots = input.screenshots ?? [];
        if (!Array.isArray(screenshots) || screenshots.length > 3 || new Set(screenshots).size !== screenshots.length) reject();
        await Promise.all(screenshots.map(id => requireMedia(this, user, id, 'screenshot')));
        meta.cover = screenshots[0] ?? null;
        const isNew = input.id === '';
        const id = isNew ? randomBytes(16).toString('hex') : validId(input.id);
        const current = isNew ? null : await this.must('templates', id);
        if (current) {
            requireOwner(current, user);
            if (current.pending || ['removed', 'hidden'].includes(current.status)) reject(409);
            if (input.baseVersion != null && input.baseVersion !== String(current.latest)) reject(409);
        } else {
            const active = await this.list('templates', [eq('owner', user.id)], 50);
            if (active.length >= 50) reject(507);
        }
        await this.rateLimit('publish', user.id, 8, 86400);
        const versions = isNew ? [] : await this.list('versions', [eq('template', id)], maxVersions);
        if (versions.length >= maxVersions) reject(507);
        const number = versions.reduce((maximum, row) => Math.max(maximum, row.number), 0) + 1;
        const asset = rowId('preset', id, pkg.hash);
        let newAsset = false;
        try {
            await this.files.createFile({ bucketId, fileId: asset,
                file: InputFile.fromBuffer(Buffer.from(input.package), 'preset.json'), permissions: [] });
            newAsset = true;
        } catch (exception) {
            if (Number(exception.code) !== 409) throw exception;
        }
        // A deterministic version ID and the template row make concurrent proposals conflict.
        await this.atomic(async (transaction) => {
            if (isNew) {
                await this.create('templates', id, { owner: user.id, status: pending, category: meta.category,
                    title: meta.title, tags: meta.tags, updated: iso(), downloads: 0, trending: 0, trendPeriod: '',
                    latest: 0, pending: number, rating: 0, ratings: 0, subscribers: 1, detail: JSON.stringify(meta) }, transaction);
                await this.writeSubscription(id, user.id, 'active', transaction);
            } else {
                const fresh = await this.must('templates', id, transaction);
                requireOwner(fresh, user);
                if (fresh.pending || fresh.latest !== current.latest || ['removed', 'hidden'].includes(fresh.status)) reject(409);
                await this.set('templates', id, { pending: number }, transaction);
            }
            await this.create('versions', rowId('version', id, number), { template: id, number, status: pending,
                asset, hash: pkg.hash, bytes: pkg.bytes, data: JSON.stringify({ meta, changelog, screenshots }) }, transaction);
        });
        if (newAsset) await this.bump('storage', 'all', 1, pkg.bytes);
        return { id, version: String(number) };
    }

    async download(input) {
        const id = validId(input.id);
        const current = await this.must('templates', id);
        if (current.status !== published) reject(404);
        if (typeof input.version !== 'string' || !/^[1-9][0-9]{0,4}$/.test(input.version)) reject();
        const version = await this.must('versions', rowId('version', id, Number(input.version)));
        if (version.status !== published) reject(404);
        const file = await this.readAsset(version.asset, contract.maxBytes);
        const raw = Buffer.from(file).toString('utf8');
        const info = validatePackage(raw);
        if (version.hash !== info.hash || version.bytes !== info.bytes) reject(503);
        return { package: raw, hash: version.hash, version: String(version.number) };
    }

    async subscription(id, user, subscribe, onlyIfMissing = false) {
        const kind = 'subscribe';
        const key = rowId('interaction', kind, id, user.id);
        for (let attempt = 0; ; attempt++) {
            try {
                return await this.atomic(async transaction => {
                    const template = await this.must('templates', id, transaction);
                    const owner = template.owner === user.id;
                    if (owner && !subscribe) reject(403);
                    if (subscribe && template.status !== published && (!owner || template.status === 'removed')) reject(404);
                    const previous = await this.get('interactions', key, transaction);
                    const wasSubscribed = previous?.state === 'active';
                    if (previous && ((!owner && onlyIfMissing) || wasSubscribed === subscribe)) return { ok: true };
                    const state = subscribe ? 'active' : 'inactive';
                    await this.writeSubscription(id, user.id, state, transaction);
                    if (wasSubscribed !== subscribe)
                        await this.set('templates', id, { subscribers: Math.max(0, (template.subscribers ?? 0) + (subscribe ? 1 : -1)) }, transaction);
                    return { ok: true };
                });
            } catch (error) {
                if (Number(error.code) !== 409 || attempt >= 2) throw error;
            }
        }
    }

    writeSubscription(id, userId, state, transaction) {
        return this.put('interactions', rowId('interaction', 'subscribe', id, userId),
            { kind: 'subscribe', owner: userId, template: id, text: '', score: 0, state }, transaction);
    }

    async interact(action, input, user) {
        const id = validId(input.id);
        const template = await this.must('templates', id);
        if (template.status !== published) reject(404);
        const kind = action === 'unrate' ? 'rate' : action;
        if (kind === 'rate' && template.owner === user.id) reject(403);
        const interaction = rowId('interaction', kind, id, user.id);
        if (kind === 'rate') {
            const removing = action === 'unrate';
            const score = removing ? 0 : input.rating;
            if (!removing && (!Number.isInteger(score) || score < 1 || score > 5)) reject();
            await this.atomic(async (transaction) => {
                const fresh = await this.must('templates', id, transaction);
                if (fresh.status !== published) reject(404);
                const old = await this.get('interactions', interaction, transaction);
                if (removing && !old) return;
                const count = fresh.ratings + (removing ? -1 : old ? 0 : 1);
                const sum = Math.round(fresh.ratings * fresh.rating) + score - (old?.score ?? 0);
                if (removing) await this.delete('interactions', interaction, transaction);
                else await this.put('interactions', interaction, { kind, owner: user.id, template: id, text: '', score, state: '' }, transaction);
                await this.set('templates', id, { ratings: count, rating: count === 0 ? 0 : sum / count }, transaction);
            });
        } else if (action === 'comment') {
            const message = plain(input.text, 600, 2);
            await this.create('interactions', randomBytes(16).toString('hex'),
                { kind, owner: user.id, template: id, text: JSON.stringify({ creator: user.name, message }), score: 0, state: '' });
        } else {
            const reason = plain(input.text, 400, 5);
            await this.create('interactions', interaction, { kind, owner: user.id, template: id, text: reason, score: 0, state: 'open' });
        }
        return { ok: true };
    }

    async remove(id, user) {
        await this.atomic(async (transaction) => {
            const row = await this.must('templates', id, transaction);
            requireOwner(row, user);
            if (row.status !== 'removed') await this.set('templates', id, { status: 'removed', pending: 0 }, transaction);
        });
        return { ok: true };
    }

    async removeComment(id, commentId, user) {
        await this.atomic(async transaction => {
            const template = await this.must('templates', id, transaction);
            if (template.status !== published) reject(404);
            const comment = await this.must('interactions', commentId, transaction);
            if (comment.kind !== 'comment' || comment.template !== id) reject(404);
            if (comment.owner !== user.id) {
                requireModerator(user);
                await this.create('interactions', randomBytes(16).toString('hex'), { kind: 'audit', owner: user.id,
                    template: id, text: 'remove-comment:' + commentId, score: 0, state: '' }, transaction);
            }
            await this.delete('interactions', commentId, transaction);
        });
        return { ok: true };
    }

    async moderate(action, id, user) {
        await this.atomic(async (transaction) => {
            if (action === 'dismiss') {
                const row = await this.must('interactions', id, transaction);
                if (row.kind !== 'report') reject(404);
                await this.set('interactions', id, { state: 'resolved' }, transaction);
            } else {
                const row = await this.must('templates', id, transaction);
                if (row.status === 'removed') reject(409);
                if (action === 'approve') {
                    if (!row.pending) reject(409);
                    const release = await this.must('versions', rowId('version', id, row.pending), transaction);
                    const meta = readJson(release.data).meta;
                    await this.set('versions', release.$id, { status: published }, transaction);
                    await this.set('templates', id, { status: published, pending: 0, latest: release.number,
                        title: meta.title, category: meta.category, tags: meta.tags, detail: JSON.stringify(meta), updated: iso() }, transaction);
                } else {
                    await this.set('templates', id, { status: 'hidden', pending: 0 }, transaction);
                    if (action === 'suspend') {
                        if (row.owner === user.id) reject(403);
                        const profile = await this.get('profiles', row.owner, transaction);
                        if (profile) await this.set('profiles', row.owner, { suspended: 1 }, transaction);
                        else await this.create('profiles', row.owner, { name: readJson(row.detail).creator, bio: '', suspended: 1, avatar: '' }, transaction);
                    }
                }
            }
            await this.create('interactions', randomBytes(16).toString('hex'),
                { kind: 'audit', owner: user.id, template: id, text: action, score: 0, state: '' }, transaction);
        });
        return { ok: true };
    }


    async moderation() {
        const [possible, reports, stored, largest, versions, media] = await Promise.all([
            this.list('templates', [Query.greaterThan('pending', 0), order('$createdAt')], 30),
            this.list('interactions', [eq('kind', 'report'), eq('state', 'open'), order('$createdAt')], 30),
            this.get('usage', rowId('usage', 'storage', 'all')),
            this.list('versions', [order('bytes')], 1),
            this.rows.listRows({ ...database, tableId: 'versions', queries: [Query.limit(1)], total: true }),
            this.get('usage', rowId('usage', 'storage-media', 'all'))
        ]);
        const pendingEntries = await Promise.all(possible.map(async row => {
            const release = await this.must('versions', rowId('version', row.$id, row.pending));
            return this.summary(row, readJson(release.data).meta);
        }));
        return { pending: pendingEntries, reports: reports.map(row => ({
            id: row.$id, itemId: row.template, reason: row.text, date: row.$createdAt
        })), usage: { storedBytes: stored?.bytes ?? 0, storedMediaBytes: media?.bytes ?? 0,
            releases: versions.total, largestPackage: largest[0]?.bytes ?? 0,
            averageBytes: stored?.count ? stored.bytes / stored.count : 0 } };
    }

    async rateLimit(kind, owner, limit, seconds) {
        const period = String(Math.floor(Date.now() / (seconds * 1000)));
        const key = rowId('rate', kind, owner, period);
        const existing = await this.get('usage', key);
        if (!existing) {
            try { await this.create('usage', key, { kind: 'rate', period, count: 1, bytes: 0 }); return; }
            catch (exception) { if (Number(exception.code) !== 409) throw exception; }
        }
        try {
            await this.rows.incrementRowColumn({ ...database, tableId: 'usage', rowId: key, column: 'count', value: 1, max: limit });
        } catch (exception) {
            if ([400, 409, 422].includes(Number(exception.code))) reject(429);
            throw exception;
        }
    }

    async bump(kind, period, count, bytes) {
        const key = rowId('usage', kind, period);
        if (!await this.get('usage', key)) {
            try { await this.create('usage', key, { kind, period, count, bytes }); return; }
            catch (exception) { if (Number(exception.code) !== 409) throw exception; }
        }
        await this.atomic(async (transactionId) => {
            const row = { ...database, tableId: 'usage', rowId: key, transactionId };
            await this.rows.incrementRowColumn({ ...row, column: 'count', value: count });
            await this.rows.incrementRowColumn({ ...row, column: 'bytes', value: bytes });
        });
    }
}
