import assert from 'node:assert/strict';
import test from 'node:test';
import sharp from 'sharp';
import { optimize } from './media.mjs';

test('image upload yields a bounded full WebP, a real thumbnail and a private-metadata-free avatar', async () => {
    const width = 1600, height = 1000, channels = 3;
    const raw = Buffer.alloc(width * height * channels);
    for (let y = 0; y < height; y++) {
        for (let x = 0; x < width; x++) {
            const i = (y * width + x) * channels;
            raw[i] = (x >> 3) + ((y >> 4) % 15);
            raw[i + 1] = (y >> 2);
            raw[i + 2] = (x >> 4) + (y >> 3);
        }
    }
    const source = () => sharp(raw, { raw: { width, height, channels } });
    const original = await source().jpeg({ quality: 96 }).withMetadata().toBuffer();
    const browser = await source().resize({ width: 1440, height: 900, fit: 'inside' }).webp({ quality: 90 }).toBuffer();
    const { main, thumbnail } = await optimize(browser, false);
    const { main: avatar } = await optimize(browser, true);
    const large = await sharp(main).metadata();
    const small = await sharp(thumbnail).metadata();
    const icon = await sharp(avatar).metadata();
    assert.deepEqual([large.width, large.height, small.width, small.height], [1440, 900, 400, 250]);
    assert.deepEqual([icon.width, icon.height], [128, 128]);
    assert.equal(large.exif, undefined);
    assert.equal(large.icc, undefined);
    assert.ok(main.length < original.length && thumbnail.length < main.length && avatar.length < 40_000);
    const sample = async image => (await sharp(image).resize(32, 20).removeAlpha().raw().toBuffer());
    const [reference, resized] = await Promise.all([sample(browser), sample(main)]);
    const meanError = reference.reduce((sum, L, i) => sum + Math.abs(L - resized[i]), 0) / reference.length;
    assert.ok(meanError < 3, 'Image color drift per channel ' + meanError);
    console.log('Fixture original / first WebP / full / thumbnail / avatar bytes: ' +
        [original.length, browser.length, main.length, thumbnail.length, avatar.length].join(' / '));
});

test('corrupt images and unsupported content are rejected', async () => {
    await assert.rejects(optimize(Buffer.from('not an image'), false), { status: 422 });
    await assert.rejects(optimize(Buffer.alloc(350_001), false), { status: 413 });
    const png = await sharp({ create: { width: 32, height: 32, channels: 3, background: 'white' } }).png().toBuffer();
    await assert.rejects(optimize(png, true), { status: 422 });
});
