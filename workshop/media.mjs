import sharp from 'sharp';
import { InputFile } from 'node-appwrite/file';
import { bucketId } from './schema.mjs';
import { hash, reject, rowId, validId } from './policy.mjs';

const maximumUpload = 350_000;
const imageHeaders = { 'content-type': 'image/webp', 'cache-control': 'private, max-age=60', 'x-content-type-options': 'nosniff' };

export async function optimize(raw, avatar) {
    if (!raw.length || raw.length > maximumUpload) reject(413);
    const options = { limitInputPixels: 3_000_000, failOn: 'warning' };
    try {
        const input = sharp(raw, options);
        const image = await input.metadata();
        if (image.format !== 'webp' || !image.width || !image.height || (image.pages ?? 1) !== 1)
            reject();
        const size = avatar ? 128 : 1440;
        const output = input.rotate().resize({ width: size, height: avatar ? 128 : 900, fit: avatar ? 'cover' : 'inside',
            withoutEnlargement: true });
        const main = await output.webp({ quality: avatar ? 82 : 86 }).toBuffer();
        if (main.length > (avatar ? 40_000 : maximumUpload)) reject(413);
        const thumbnail = avatar ? null : await sharp(main, options).resize({ width: 400, height: 260, fit: 'inside',
            withoutEnlargement: true }).webp({ quality: 76 }).toBuffer();
        if (thumbnail?.length > 75_000) reject(413);
        return { main, thumbnail };
    } catch (error) {
        if (error.status) throw error;
        return reject();
    }
}

export async function handleMedia(backend, req, res, user) {
    if (req.method === 'POST') {
        if (!user) reject(401);
        if (user.suspended) reject(403);
        await backend.rateLimit('media-upload', user.id, 24, 86400);
        const kind = req.path.endsWith('/avatar') ? 'avatar' : req.path.endsWith('/screenshot') ? 'screenshot' : reject(404);
        if (req.headers['content-type'] !== 'image/webp') reject(415);
        const { main, thumbnail } = await optimize(Buffer.from(req.bodyBinary ?? []), kind === 'avatar');
        const add = async (image) => {
            const id = rowId('image', user.id, hash(image));
            try {
                await backend.files.createFile({ bucketId, fileId: id,
                    file: InputFile.fromBuffer(image, 'shot.webp'), permissions: [] });
                await backend.bump('storage-media', 'all', 1, image.length);
            } catch (error) {
                if (Number(error.code) !== 409) throw error;
            }
            return id;
        };
        const asset = await add(main);
        const thumb = thumbnail ? await add(thumbnail) : null;
        const id = rowId('media', user.id, kind, asset);
        await backend.put('media', id, { owner: user.id, asset, thumb: thumb ?? '', kind, bytes: main.length + (thumbnail?.length ?? 0) });
        return res.json({ id });
    }
    if (req.method !== 'GET') reject(405);
    const ref = validId(req.query.id);
    const media = await backend.must('media', ref);
    if (media.kind === 'avatar') {
        const profile = await backend.must('profiles', media.owner);
        if (profile.avatar !== ref || profile.suspended) reject(404);
    } else {
        const template = await backend.must('templates', validId(req.query.template));
        const number = Number(req.query.version);
        if (!Number.isInteger(number) || number < 1 || number > 99999) reject();
        const release = await backend.must('versions', rowId('version', template.$id, number));
        const data = JSON.parse(release.data);
        if (!(data.screenshots ?? []).includes(ref) || media.owner !== template.owner ||
            (template.status !== 'published' || release.status !== 'published') && !(user?.id === template.owner || user?.moderator))
            reject(404);
    }
    const id = req.query.thumbnail === '1' && media.thumb ? media.thumb : media.asset;
    const image = await backend.readAsset(id, maximumUpload);
    return res.binary(Buffer.from(image), 200, imageHeaders);
}

export async function requireMedia(backend, actor, id, kind) {
    const resource = await backend.must('media', validId(id));
    if (resource.owner !== actor.id || resource.kind !== kind) reject(403);
    return resource;
}
