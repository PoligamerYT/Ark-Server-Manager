import { Client, Functions, Query, Storage, TablesDB } from 'node-appwrite';
import { bucketId, databaseId, endpoint, functionId, project } from './schema.mjs';

const apply = process.argv.includes('--prune');
let key = process.env.WORKSHOP_APPWRITE_PROVISIONING_KEY;
if (!key && !process.stdin.isTTY) {
    const chunks = [];
    for await (const chunk of process.stdin) chunks.push(chunk);
    key = Buffer.concat(chunks).toString('utf8').trim();
}
if (!key) throw new Error('Supply a temporary maintenance credential.');
const client = new Client().setEndpoint(process.env.WORKSHOP_APPWRITE_ENDPOINT ?? endpoint)
    .setProject(process.env.WORKSHOP_APPWRITE_PROJECT ?? project).setKey(key);
const tables = new TablesDB(client);
const storage = new Storage(client);
const functions = new Functions(client);
const cutoff = Date.now() - 48 * 3_600_000;

async function collect(list, baseQueries = []) {
    const result = [];
    let cursor;
    for (let page = 0; page < 500; page++) {
        const rows = await list([...baseQueries, Query.limit(100), ...(cursor ? [Query.cursorAfter(cursor)] : [])]);
        result.push(...rows);
        if (rows.length < 100) return result;
        cursor = rows.at(-1).$id;
    }
    throw new Error('Maintenance scan exceeded 50,000 records. No objects were deleted.');
}
const rows = async (tableId, queries = []) => collect(async query =>
    (await tables.listRows({ databaseId, tableId, queries: query, total: false })).rows, queries);

try {
    if (apply && (await functions.get({ functionId })).enabled)
        throw new Error('Disable the Workshop Function before pruning so references cannot change during the scan.');
    const [versions, profiles, media, files, counters] = await Promise.all([
        rows('versions'), rows('profiles'), rows('media'),
        collect(async queries => (await storage.listFiles({ bucketId, queries, total: false })).files),
        rows('usage', [Query.equal('kind', ['rate', 'visit']),
            Query.lessThan('$createdAt', new Date(cutoff).toISOString())])
    ]);
    const mediaRefs = new Set(profiles.map(profile => profile.avatar).filter(Boolean));
    const fileRefs = new Set();
    for (const release of versions) {
        fileRefs.add(release.asset);
        for (const id of JSON.parse(release.data).screenshots ?? []) mediaRefs.add(id);
    }
    const obsoleteMedia = media.filter(asset => !mediaRefs.has(asset.$id) && Date.parse(asset.$updatedAt) < cutoff);
    const obsoleteIds = new Set(obsoleteMedia.map(asset => asset.$id));
    for (const asset of media) {
        if (obsoleteIds.has(asset.$id)) continue;
        fileRefs.add(asset.asset);
        if (asset.thumb) fileRefs.add(asset.thumb);
    }
    const obsoleteFiles = files.filter(file => ['preset.json', 'shot.webp'].includes(file.name) &&
        !fileRefs.has(file.$id) && Date.parse(file.$createdAt) < cutoff);
    console.log((apply ? 'Pruning' : 'Dry run') + ' · ' + obsoleteMedia.length + ' abandoned image records · ' +
        obsoleteFiles.length + ' unreferenced objects · ' + counters.length + ' expired event rows');
    if (apply) {
        const remove = (tableId, rowId) => tables.deleteRow({ databaseId, tableId, rowId });
        for (const asset of obsoleteMedia) await remove('media', asset.$id);
        for (const file of obsoleteFiles) await storage.deleteFile({ bucketId, fileId: file.$id });
        for (const counter of counters) await remove('usage', counter.$id);
        const removedFiles = new Set(obsoleteFiles.map(file => file.$id));
        for (const [kind, name] of [['storage', 'preset.json'], ['storage-media', 'shot.webp']]) {
            const retained = files.filter(file => file.name === name && !removedFiles.has(file.$id));
            const { rowId } = await import('./policy.mjs');
            await tables.upsertRow({ databaseId, tableId: 'usage', rowId: rowId('usage', kind, 'all'), permissions: [],
                data: { kind, period: 'all', count: retained.length, bytes: retained.reduce((sum, file) => sum + file.sizeOriginal, 0) } });
        }
    }
} catch (error) {
    console.error(String(error.message).split(key).join('[credential]').slice(0, 240));
    process.exitCode = 1;
}
