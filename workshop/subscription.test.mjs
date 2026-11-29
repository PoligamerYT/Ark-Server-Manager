import assert from 'node:assert/strict';
import { test } from 'node:test';
import { Workshop } from './main.mjs';

test('subscriptions count distinct active accounts and preserve explicit opt-outs', async () => {
    const template = { status: 'published' };
    const rows = new Map();
    const workshop = Object.create(Workshop.prototype);
    workshop.atomic = async apply => apply('transaction');
    workshop.must = async () => template;
    workshop.get = async (_, id) => rows.get(id);
    workshop.put = async (_, id, data) => rows.set(id, data);
    workshop.set = async (_, id, data) => Object.assign(template, data);

    const first = { id: 'first' }, second = { id: 'second' };
    await workshop.subscription('official', first, true, true);
    await workshop.subscription('official', first, true);
    assert.equal(template.subscribers, 1);
    await workshop.subscription('official', second, true);
    assert.equal(template.subscribers, 2);
    await workshop.subscription('official', first, false);
    await workshop.subscription('official', first, false);
    await workshop.subscription('official', first, true, true);
    assert.equal(template.subscribers, 1);
    await workshop.subscription('official', first, true);
    assert.equal(template.subscribers, 2);
});

test('publication owners cannot unsubscribe and legacy opt-outs are restored', async () => {
    const template = { owner: 'author', status: 'pending', subscribers: 0 };
    let subscription = { state: 'inactive' };
    const workshop = Object.create(Workshop.prototype);
    workshop.atomic = async apply => apply('transaction');
    workshop.must = async () => template;
    workshop.get = async () => subscription;
    workshop.put = async (_, id, data) => { subscription = data; };
    workshop.set = async (_, id, data) => Object.assign(template, data);
    const author = { id: 'author' };

    await workshop.subscription('publication', author, true, true);
    assert.equal(template.subscribers, 1);
    assert.equal(subscription.state, 'active');
    await workshop.subscription('publication', author, true);
    await assert.rejects(workshop.subscription('publication', author, false), error => error.status === 403);
    assert.equal(template.subscribers, 1);
});
