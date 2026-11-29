export const endpoint = 'https://nyc.cloud.appwrite.io/v1';
export const project = '6b0ac5a30030d8f8bf9b';
export const databaseId = 'ark-workshop-v1';
export const functionId = 'ark-community-v1';
export const bucketId = 'ark-workshop-presets-v1';
export const mediaDomain = 'ark-community-workshop-6b0ac5a3.nyc.appwrite.run';
export const moderatorsId = 'ark-workshop-moderators';
export const categories = ['PvE', 'PvP', 'Breeding', 'Taming', 'Difficulty', 'Clustering', 'Other'];

export const tables = {
    templates: {
        columns: { owner: 36, status: 16, category: 24, title: 100, tags: [24], updated: 30,
            downloads: 'int', trending: 'int', trendPeriod: 8, rating: 'float', ratings: 'int', latest: 'int', pending: 'int', detail: 'text' },
        indexes: { status: ['status'], owner: ['owner'], category: ['category'],
            title_search: ['fulltext', 'title'], recent: ['updated'], popular: ['downloads'], trending: ['trendPeriod', 'trending'], rated: ['rating'], pending: ['pending'] }
    },
    versions: {
        columns: { template: 32, number: 'int', status: 16, asset: 32, hash: 64, bytes: 'int', data: 'text' },
        indexes: { template: ['template'], status: ['status'], asset: ['asset'], bytes: ['bytes'] }
    },
    profiles: { columns: { name: 40, bio: 'text', suspended: 'int', avatar: 32 } },
    interactions: {
        columns: { kind: 16, owner: 36, template: 32, text: 'text', score: 'int', state: 16 },
        indexes: { for_template: ['kind', 'template'], for_owner: ['kind', 'owner'], moderation: ['kind', 'state'] }
    },
    media: { columns: { owner: 36, asset: 32, thumb: 32, kind: 16, bytes: 'int' },
        indexes: { owner: ['owner'], asset: ['asset'], thumb: ['thumb'] } },
    usage: { columns: { kind: 16, period: 12, count: 'int', bytes: 'int' }, indexes: { kind: ['kind'], period: ['period'] } }
};
