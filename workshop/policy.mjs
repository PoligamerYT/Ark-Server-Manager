import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';

export const contract = JSON.parse(readFileSync(new URL('./contract.json', import.meta.url)));
export class WorkshopError extends Error {
    constructor(status) { super('Workshop request failed'); this.status = status; }
}
export const reject = (status = 422) => { throw new WorkshopError(status); };
export const hash = (value) => createHash('sha256').update(value).digest('hex');
export const rowId = (...parts) => hash(JSON.stringify(parts)).slice(0, 32);
export const isId = (value) => typeof value === 'string' && /^[0-9a-f]{32}$/.test(value);
export const validId = (value) => isId(value) ? value : reject();

export function workshopStaffRole(membership) {
    if (!membership?.confirm) return null;
    if (membership.roles.includes('owner')) return 'owner';
    return membership.roles.includes('moderator') ? 'moderator' : null;
}
export const requireOwner = (row, actor) => {
    if (!actor) reject(401);
    if (actor.id !== row.owner || actor.suspended) reject(403);
};
export const requireModerator = (actor) => {
    if (!actor) reject(401);
    if (!actor.moderator || actor.suspended) reject(403);
};
export function plain(value, max, minimum = 0) {
    if (typeof value !== 'string') return reject();
    const text = value.trim().replace(/\r\n?/g, '\n');
    if (text.length < minimum || text.length > max || /[\u0000-\u0008\u000b-\u001f\u007f]/.test(text))
        return reject();
    return text;
}
export function tags(value) {
    const result = [...new Set(plain(value, 124).split(',').map(tag => tag.trim().toLowerCase()).filter(Boolean))];
    if (result.length > 5 || result.some(tag => !/^[a-z0-9][a-z0-9 -]{0,23}$/.test(tag))) reject();
    return result;
}
export function validatePackage(raw) {
    if (typeof raw !== 'string') reject();
    const bytes = Buffer.byteLength(raw);
    if (bytes > contract.maxBytes) reject(413);
    let input;
    try { input = JSON.parse(raw); } catch { reject(); }
    if (input?.v !== contract.v || input.g !== contract.edition || !input.s || Array.isArray(input.s) ||
        typeof input.s !== 'object' || Object.keys(input.s).length === 0) reject();
    for (const [key, value] of Object.entries(input.s)) {
        if (!/^(0|[1-9][0-9]*)$/.test(key)) reject();
        const field = contract.settings[Number(key)];
        if (!field || typeof value !== 'number' || !Number.isFinite(value) ||
            value < field[4] || value > field[5] || Number(value.toFixed(6)) !== value ||
            (field[3] === 'bool' && value !== 0 && value !== 1)) reject();
    }
    if (JSON.stringify({ v: contract.v, g: contract.edition, s: input.s }) !== raw) reject();
    return { bytes, hash: hash(raw) };
}
