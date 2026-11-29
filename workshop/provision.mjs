import { randomBytes } from 'node:crypto';
import { mkdtemp, mkdir, copyFile, readFile, rm } from 'node:fs/promises';
import { join, dirname } from 'node:path';
import { tmpdir } from 'node:os';
import { fileURLToPath } from 'node:url';
import { create as createTar } from 'tar';
import { setTimeout as wait } from 'node:timers/promises';
import { Client, Functions, Proxy, Storage, TablesDB, Teams, Query, ExecutionMethod } from 'node-appwrite';
import { InputFile } from 'node-appwrite/file';
import { Workshop } from './main.mjs';
import { contract, workshopStaffRole } from './policy.mjs';
import { endpoint, project, databaseId, functionId, bucketId, mediaDomain, moderatorsId, tables } from './schema.mjs';

const root = dirname(fileURLToPath(import.meta.url));
const apiEndpoint = process.env.WORKSHOP_APPWRITE_ENDPOINT ?? endpoint;
const projectId = process.env.WORKSHOP_APPWRITE_PROJECT ?? project;
const args = new Set(process.argv.slice(2));
const legacyScopes = ['rows.read', 'rows.write', 'files.read', 'files.write'];
const scopes = [...legacyScopes, 'teams.read'];
const scopeSignature = values => [...values].sort().join(',');
const step = { name: 'authenticate' };
const id = { databaseId };
let key;
try {
    if (args.has('--key-stdin')) {
        const chunks = [];
        for await (const chunk of process.stdin) chunks.push(chunk);
        key = Buffer.concat(chunks).toString('utf8').trim();
    } else key = process.env.WORKSHOP_APPWRITE_PROVISIONING_KEY;
    if (!key) throw new Error('Supply a temporary provisioning credential in the process environment or through --key-stdin.');
    const client = new Client().setEndpoint(apiEndpoint).setProject(projectId).setKey(key);
    const tablesDb = new TablesDB(client);
    const storage = new Storage(client);
    const teams = new Teams(client);
    const proxy = new Proxy(client);
    const functions = new Functions(client);
    const functionSpec = { functionId, name: 'ARK Community Workshop', runtime: 'node-22', execute: ['any'],
        events: [], schedule: '', enabled: true, logging: false, timeout: 25, entrypoint: 'main.mjs', commands: 'npm ci --omit=dev', scopes };
    const createOrGet = async (name, read, create) => {
        step.name = name;
        try { return await read(); }
        catch (error) {
            if (Number(error.code) !== 404) throw error;
            try {
                const result = await create();
                console.log('Created ' + name);
                return result;
            } catch (conflict) {
                if (Number(conflict.code) !== 409) throw conflict;
                return await read();
            }
        }
    };

    await createOrGet('database', () => tablesDb.get(id), () => tablesDb.create({ ...id, name: 'ARK Community Workshop' }));
    const ensureTable = async ([tableId, schema]) => {
        const location = { ...id, tableId };
        const table = await createOrGet('table ' + tableId, () => tablesDb.getTable(location),
            () => tablesDb.createTable({ ...location, name: tableId, permissions: [], rowSecurity: true }));
        if (!table.rowSecurity || table.$permissions.length !== 0) throw new Error('Workshop table has unexpected permissions.');
        const columns = async () => {
            const result = await tablesDb.listColumns({ ...location, queries: [Query.limit(100)] });
            return new Map(result.columns.map(column => [column.key, column]));
        };
        const existing = await columns();
        for (const [key, definition] of Object.entries(schema.columns)) {
            step.name = 'column ' + tableId + '.' + key;
            const current = existing.get(key);
            if (current) continue;
            const spec = { ...location, key, required: true };
            if (definition === 'text') await tablesDb.createTextColumn(spec);
            else if (definition === 'int') await tablesDb.createIntegerColumn(spec);
            else if (definition === 'float') await tablesDb.createFloatColumn(spec);
            else await tablesDb.createVarcharColumn({ ...spec, size: Array.isArray(definition) ? definition[0] : definition,
                array: Array.isArray(definition) });
        }
        await available(async () => [...(await columns()).values()], Object.keys(schema.columns));
        const indexes = async () => (await tablesDb.listIndexes({ ...location, queries: [Query.limit(100)] })).indexes;
        const currentIndexes = new Set((await indexes()).map(index => index.key));
        for (const [key, declaration] of Object.entries(schema.indexes ?? {})) {
            step.name = 'index ' + tableId + '.' + key;
            if (currentIndexes.has(key)) continue;
            const [first, ...rest] = declaration;
            await tablesDb.createIndex({ ...location, key, type: first === 'fulltext' ? 'fulltext' : 'key',
                columns: first === 'fulltext' ? rest : declaration });
        }
        if (schema.indexes) await available(indexes, Object.keys(schema.indexes));
        console.log('Ready table ' + tableId);
    };
    for (const entry of Object.entries(tables)) await ensureTable(entry);

    const bucketSpec = { bucketId, name: 'ARK Workshop Assets', maximumFileSize: 350000, fileSecurity: true,
        permissions: [], allowedFileExtensions: ['json', 'webp'], compression: 'none', stripMetadata: true,
        encryption: true, antivirus: false, transformations: false };
    let bucket = await createOrGet('private asset bucket', () => storage.getBucket({ bucketId }),
        () => storage.createBucket(bucketSpec));
    if (!bucket.fileSecurity || bucket.$permissions.length)
        throw new Error('Workshop asset bucket has unexpected permissions.');
    if (bucket.maximumFileSize !== 350000 || [...bucket.allowedFileExtensions].sort().join(',') !== 'json,webp') {
        step.name = 'update private asset bucket for images';
        bucket = await storage.updateBucket(bucketSpec);
    }
    await createOrGet('moderators team', () => teams.get({ teamId: moderatorsId }),
        () => teams.create({ teamId: moderatorsId, name: 'ARK Workshop Moderators' }));
    let fn = await createOrGet('Workshop Function', () => functions.get({ functionId }), () => functions.create(functionSpec));
    const legacyFunction = scopeSignature(fn.scopes) === scopeSignature(legacyScopes);
    if (fn.runtime !== functionSpec.runtime || fn.execute.join(',') !== 'any' ||
        (!legacyFunction && scopeSignature(fn.scopes) !== scopeSignature(scopes)))
        throw new Error('Workshop Function has unexpected runtime, permissions or scopes.');
    if (fn.logging || legacyFunction) {
        step.name = 'configure Workshop Function scopes';
        fn = await functions.update({ functionId, name: fn.name, logging: false, scopes });
        if (fn.logging || scopeSignature(fn.scopes) !== scopeSignature(scopes))
            throw new Error('Workshop Function scopes could not be verified.');
    }
    step.name = 'configure binary media domain';
    const domain = process.env.WORKSHOP_APPWRITE_MEDIA_DOMAIN ?? (projectId === project ? mediaDomain : '');
    if (domain) {
        const rules = await proxy.listRules({ queries: [Query.equal('domain', [domain])] });
        if (!rules.rules.length) await proxy.createFunctionRule({ domain, functionId });
        else if (!rules.rules.some(rule => rule.deploymentResourceId === functionId))
            throw new Error('Media domain is assigned to a different resource.');
    }
    step.name = 'configure Workshop counter salt';
    const variables = await functions.listVariables({ functionId });
    if (!variables.variables.some(variable => variable.key === 'WORKSHOP_COUNTER_SALT'))
        await functions.createVariable({ functionId, variableId: 'counter-salt', key: 'WORKSHOP_COUNTER_SALT', value: randomBytes(32).toString('hex'), secret: true });
    if (!args.has('--schema-only')) {
        if (projectId === project) {
            step.name = 'create official Workshop listing';
            await new Workshop(client).seedOfficial();
        }
        step.name = 'package Function';
        const temp = await mkdtemp(join(tmpdir(), 'ark-workshop-build-'));
        try {
            const payload = join(temp, 'payload');
            await mkdir(payload);
            for (const name of ['contract.json', 'schema.mjs', 'package.json', 'package-lock.json', 'main.mjs', 'policy.mjs', 'media.mjs'])
                await copyFile(join(root, name), join(payload, name));
            const tar = join(temp, 'code.tar.gz');
            await createTar({ cwd: payload, file: tar, gzip: true, portable: true }, ['.']);
            step.name = 'upload Function deployment';
            const deployment = await functions.createDeployment({ functionId,
                code: InputFile.fromBuffer(await readFile(tar), 'code.tar.gz'), activate: true,
                entrypoint: functionSpec.entrypoint, commands: functionSpec.commands });
            console.log('Uploaded deployment ' + deployment.$id);
            for (let n = 0; n < 120; n++) {
                step.name = 'wait for Function build';
                const build = await functions.getDeployment({ functionId, deploymentId: deployment.$id });
                if (build.status === 'ready') break;
                if (['failed', 'canceled'].includes(build.status) || n === 119) {
                    console.error((build.buildLogs ?? '').slice(-1500));
                    throw new Error('Function deployment did not become ready.');
                }
                await wait(3000);
            }
            step.name = 'verify anonymous execution';
            const anonymous = new Functions(new Client().setEndpoint(apiEndpoint).setProject(projectId));
            const reply = await anonymous.createExecution({ functionId, body: JSON.stringify({ action: 'health' }),
                method: ExecutionMethod.POST, headers: { 'content-type': 'application/json' } });
            if (reply.responseStatusCode !== 200 || JSON.parse(reply.responseBody).contract !== 1)
                throw new Error('The Function did not return the expected public health result.');
            if (projectId === project) {
                step.name = 'verify official Workshop ownership';
                const listing = contract.baseline.listing;
                const row = await tablesDb.getRow({ databaseId, tableId: 'templates', rowId: listing.id });
                if (row.owner !== listing.owner) throw new Error('The official listing has the wrong owner.');
                if (row.status === 'published') {
                    const detail = await anonymous.createExecution({ functionId, body: JSON.stringify({ action: 'detail', data: { id: listing.id } }),
                        method: ExecutionMethod.POST, headers: { 'content-type': 'application/json' } });
                    if (detail.responseStatusCode !== 200) throw new Error('The Function did not expose the published official listing.');
                    const listingDetail = JSON.parse(detail.responseBody);
                    if (listingDetail.item.ownerId !== listing.owner)
                        throw new Error('The Function did not expose the published official listing.');
                    step.name = 'verify public staff badge';
                    const [{ memberships }, creator] = await Promise.all([
                        teams.listMemberships({ teamId: moderatorsId, queries: [Query.equal('userId', [listing.owner]), Query.limit(1)] }),
                        tablesDb.getRow({ databaseId, tableId: 'profiles', rowId: listing.owner }).catch(error => {
                            if (Number(error.code) !== 404) throw error;
                            return null;
                        })
                    ]);
                    const expectedRole = creator?.suspended ? null : workshopStaffRole(memberships.find(member => member.userId === listing.owner));
                    if (listingDetail.creatorRole !== expectedRole || listingDetail.creatorModerator !== (expectedRole !== null))
                        throw new Error('The public staff badge did not match the official creator’s confirmed team role.');
                }
            }
            console.log('Verified anonymous Function execution.');
        } finally { await rm(temp, { recursive: true, force: true }); }
    }
    console.log('Workshop provisioning checks complete.');
} catch (error) {
    console.error(step.name + ': ' + String(error.message).split(key || '\0').join('[credential]').slice(0, 450) +
        (error.code ? ' (' + error.code + ' ' + (error.type ?? '') + ')' : ''));
    process.exitCode = 1;
}

async function available(list, expected) {
    for (let attempt = 0; attempt < 60; attempt++) {
        const entries = new Map((await list()).map(entry => [entry.key, entry.status]));
        if (expected.every(key => entries.get(key) === 'available')) return;
        if (expected.some(key => ['failed', 'stuck'].includes(entries.get(key))))
            throw new Error('Appwrite failed to prepare a schema resource.');
        await wait(1000);
    }
    throw new Error('Timed out waiting for Appwrite to prepare the schema.');
}
