import assert from 'node:assert/strict';
import test from 'node:test';
import { gzipSync, brotliCompressSync } from 'node:zlib';
import { contract, requireModerator, requireOwner, validatePackage, tags, validId, workshopStaffRole } from './policy.mjs';

test('canonical baseline is as small as its contents allow', () => {
    const packageText = JSON.stringify({ v: 1, g: 'ase', s: { 0: 1, ...contract.baseline.values } });
    const source = Buffer.from('[ServerSettings]\r\nServerPVE=True\r\nDifficultyOffset=1.000000\r\nOverrideOfficialDifficulty=5.000000\r\nXPMultiplier=1.000000\r\nTamingSpeedMultiplier=1.000000\r\nHarvestAmountMultiplier=1.000000\r\n');
    assert.equal(validatePackage(packageText).bytes, Buffer.byteLength(packageText));
    assert.ok(source.length > Buffer.byteLength(packageText));
    assert.ok(gzipSync(packageText).length > Buffer.byteLength(packageText));
    console.log('Fixture INI / canonical / gzip / Brotli bytes: ' +
        [source.length, Buffer.byteLength(packageText), gzipSync(packageText).length, brotliCompressSync(packageText).length].join(' / '));
});

test('untrusted packages enforce exact keys, bounds, version and canonical JSON', () => {
    for (const raw of [
        '{"v":1,"g":"ase","s":{"0":1,"0":0}}', '{"v":1,"g":"ase","s":{"0":2}}',
        '{"v":1,"g":"asa","s":{"3":1}}', '{"v":1,"g":"ase","s":{"3":"1"}}',
        '{"v":1,"g":"ase","s":{"3":1.1234567}}', '{"v":1,"g":"ase","s":{"3":101}}',
        '{"v":1,"g":"ase","s":{"3":1},"password":"abc"}', '{"v":1,"g":"ase","s":{"99":1}}',
        '{"v":1,"g":"ase","s":{"0":1, "3":2}}'
    ]) assert.throws(() => validatePackage(raw), { status: 422 });
    assert.throws(() => validatePackage('x'.repeat(contract.maxBytes + 1)), { status: 413 });
    assert.deepEqual(tags('Taming, taming, fast breeding'), ['taming', 'fast breeding']);
});

test('the deployed v1 policy accepts the no-override transport payload', () => {
    const carrier = '{"v":1,"g":"ase","s":{"3":1}}';
    assert.equal(validatePackage(carrier).bytes, Buffer.byteLength(carrier));
});

test('built-in ID and normal account cannot enter privileged mutation paths', () => {
    assert.throws(() => validId(contract.baseline.id), { status: 422 });
    assert.throws(() => requireOwner({ owner: 'B' }, { id: 'A' }), { status: 403 });
    assert.throws(() => requireOwner({ owner: 'A' }, { id: 'A', suspended: true }), { status: 403 });
    assert.throws(() => requireModerator({ id: 'A' }), { status: 403 });
    assert.doesNotThrow(() => requireOwner({ owner: 'A' }, { id: 'A' }));
});

test('Workshop staff badges distinguish confirmed owners and moderators', () => {
    assert.equal(workshopStaffRole({ confirm: true, roles: ['moderator', 'owner'] }), 'owner');
    assert.equal(workshopStaffRole({ confirm: true, roles: ['moderator'] }), 'moderator');
    assert.equal(workshopStaffRole({ confirm: false, roles: ['owner'] }), null);
    assert.equal(workshopStaffRole({ confirm: true, roles: ['member'] }), null);
    assert.equal(workshopStaffRole(undefined), null);
});
