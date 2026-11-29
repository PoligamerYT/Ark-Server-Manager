# Workshop package sizes and storage

The first package format is UTF-8 JSON. The schema version is v, the game edition is g, and s is a map from stable decimal setting IDs to bounded numbers. Boolean IDs use 0 or 1. The mapping, file, section, constraints, and embedded baseline live in workshop/contract.json. A missing ID leaves the destination's existing setting in place. Add new IDs at the end of the array. Use a new schema version for incompatible changes.

Both the panel and Function re-encode the parsed package and require it to match the original bytes. The checksum is SHA-256 of those bytes. A version stores the checksum, byte count, and a reference to the immutable private object. Identical bytes within a publication share an object. Publications have separate object IDs so one owner's deletion or takedown cannot change another owner's content. Version records contain description, tags, compatibility, and changelog separately from the JSON package. No archive processing, expansion, extracted paths, installer data, logs, passwords, world saves, or executable content are involved.

| Baseline PvE fixture | Bytes |
| --- | ---: |
| Representative INI with six explicit fields and CRLF lines | 187 |
| Canonical workshop JSON | 59 |
| Canonical JSON wrapped in gzip | 66 |
| Canonical JSON wrapped in Brotli | 57 |

The two-byte Brotli saving does not justify a second format and expansion boundary for this preset. The package cap is 4,096 bytes in the Function and panel. The project has a single private bucket with a 350,000-byte physical cap that accommodates both allowed formats. Text is stored uncompressed. The test suite measures this fixture and checks canonical round trips and rejection of invalid or oversized data. Small packages are held in bounded memory so applying them needs no temporary files. The panel caches validated version packages for 30 seconds for repeated previews. Downloads still cross the Function so it can enforce current publication state and record usage.

The service retains up to 20 versions per publication, including versions awaiting review. Removing a publication immediately hides its versions and prevents new downloads. Retained files and version rows support administrative review and recovery. Before deleting an immutable package, export a backup of its metadata, confirm it has no live reference in Versions, and check that a removed publication has aged past the retention period set by the operator. The current panel preserves local configuration snapshots until the host operator archives them. They contain previous settings, including existing private values, and inherit the manager data directory's protections.

Moderators can view unique package bytes, average and maximum package sizes, retained version count, and deduplicated download bytes for the current UTC month. This download figure counts at most one download per public client address or authenticated account, release, and hour. It is an application metric, and installations behind a shared IP can be grouped. Appwrite Console usage is the source of truth for project-wide bandwidth, function executions, and storage. Check the console's current plan and alerts before expanding access. [Appwrite pricing and usage limits](https://appwrite.io/pricing)



## Screenshots and avatars

The browser converts a limited number of local PNG, JPEG, AVIF or WebP inputs into bounded WebP images before upload. Binary requests travel to the Function over its own HTTPS endpoint. The Function decodes and validates each WebP with a 3 megapixel processing cap and re-encodes it without source metadata. It stores up to three images per version. Full-size screenshots are capped at 1,440 by 900 pixels and 350,000 bytes. Dedicated thumbnails are capped at 400 by 260 pixels and 75,000 bytes. Avatars are capped at 128 by 128 pixels and 40,000 bytes. Browsing requests only lazy-loaded thumbnails. Private review previews use uncached panel responses. No community theme bundles are supported in this format.

| Synthetic 1,600 × 1,000 image fixture | Bytes |
| --- | ---: |
| Source JPEG with metadata | 59,361 |
| First WebP encoding at browser dimensions | 14,276 |
| Final screenshot | 14,050 |
| Dedicated thumbnail | 1,136 |
| Avatar | 438 |

The media test confirms dimensions, metadata removal, corruption rejection and low mean pixel drift on this fixture. Sizes vary with image detail. Media objects are deduplicated by checksum within one owner. The release association is validated by the Function on each request. The moderator page shows retained media bytes separately. Project-wide bandwidth includes images, API calls, and other workloads and is measured by the Appwrite Console. The app has configurable warning thresholds for retained storage and its measured package downloads.
