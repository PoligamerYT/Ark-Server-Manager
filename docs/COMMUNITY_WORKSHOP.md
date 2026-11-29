# Community Workshop deployment

ARK Server Manager Web hosts the Workshop at /community-workshop. Its navigation is available from the sign-in page and the server manager. Anonymous visitors can browse released templates and download approved versions. Official Server Settings appears in Discover and is subscribed by default. Its PvE and PvP variants remain available when cloud access is disabled or unavailable. Local manager administration still uses its own sign-in.

## Appwrite setup

The default Appwrite project is 6b0ac5a30030d8f8bf9b in NYC. The project ID, Function ID, and media domain are public. The manager works with no administrative credential. It connects directly to Appwrite over HTTPS from the server side. Email OTP uses Appwrite's account API. Workshop actions authenticate with the resulting user-scoped session. The Function independently checks the Appwrite JWT and user identifier for each authenticated execution. The platform supplies a short-lived Function credential for rows, files, and read-only team access.

For a deployment operator on Node.js 22 or later:

1. Use appwrite login and appwrite whoami to check CLI access. The provisioning script uses the official Node SDK for end-to-end schema verification and the archive deployment.
2. In the repository's workshop directory, run npm ci.
3. Set WORKSHOP_APPWRITE_PROVISIONING_KEY in the current deployment process using a secret manager. Alternatively, pipe it privately to node provision.mjs --key-stdin. Scope it to management and deployment of the Workshop schema, Functions, variables, routing, buckets, and teams. The temporary key is required by this SDK script even when the CLI is signed in.
4. Run npm run provision, or node provision.mjs --key-stdin when using stdin. Pass --schema-only to validate or create infrastructure without replacing the active deployment. The full run packages the Function, waits for the deployment, and verifies anonymous execution.
5. Add an intended community account to ark-workshop-moderators in Appwrite with the moderator or owner role. The membership must be confirmed. Initial submissions and updated versions require approval. Moderators can inspect pending versions, approve or hide them, resolve reports, and suspend the offending creator's ability to write.

In the primary Workshop project, the full run also creates the published Official Server Settings listing and verifies its owner against `contract.json`. The listing can receive ratings and comments and has a normal version history. The manager continues to ship the original PvE and PvP variants for offline use.

Use protected deployment secrets for unattended deployments. Rotate the one-time provisioning credential after bootstrap. This credential is separate from the Function's automatic dynamic key and separate from the per-project server-only analytics salt.

| Variable | Purpose |
| --- | --- |
| CommunityWorkshop__Enabled | Defaults to true. Set false to run with the built-in baseline and local installation history only. |
| CommunityWorkshop__Endpoint | Default https://nyc.cloud.appwrite.io/v1 |
| CommunityWorkshop__Project | Default 6b0ac5a30030d8f8bf9b |
| CommunityWorkshop__Function | Default ark-community-v1 |
| CommunityWorkshop__MediaDomain | Default https://ark-community-workshop-6b0ac5a3.nyc.appwrite.run for the configured NYC project. Set the matching HTTPS origin for an alternate project. |
| CommunityWorkshop__StorageWarningBytes | Moderator warning threshold. Defaults to 1,000,000,000 measured retained bytes. |
| WORKSHOP_APPWRITE_ENDPOINT | Provisioning and integration-test override for the HTTPS API endpoint. |
| WORKSHOP_APPWRITE_PROJECT | Provisioning and integration-test override for the project ID. |
| WORKSHOP_APPWRITE_MEDIA_DOMAIN | Optional hostname override used when provisioning a Function domain for binary media. |

Workshop sign-in is available on addresses allowed by the manager’s network settings, including LAN HTTP. HTTPS encrypts traffic between the browser and the manager. Community cookies are protected using the same ASP.NET Core Data Protection key store as the panel and have their own context, path, and lifetime. Account traffic uses the Appwrite API over TLS. Self-hosted browsers talk only to their manager origin and need no per-installation Appwrite callback or front-end API credential.

## Access and moderation

The TablesDB schema has row security enabled and empty table permissions. The Storage bucket has file security enabled and empty bucket permissions. All created rows and uploaded objects have empty direct permissions. The Workshop Function queries and changes them after checking account, ownership, publication state, or confirmed moderator team membership. Storage receives bounded JSON or WebP assets. Appwrite's one-bucket project limit is accommodated with a shared private bucket and smaller per-format caps in the Function. Public images and packages are served through the Function after checking publication and version state.

The Workshop Function uses the read-only `teams.read` scope to verify Workshop staff. Confirmed owners and moderators can open the **Moderation** tab from the Workshop navigation. If a member has both roles, the Owner badge appears on template details, comments, and public profiles.

A community account cannot access local server configuration. Only the panel administrator can export local safe settings, preview local changes, apply a template, or restore a snapshot. The canonical format has an allowlist of typed settings. Missing settings leave existing config untouched. Local backups remain in the manager data directory under workshop/config-backups. Installed-version history is in workshop/installed.json. Back up this directory and the manager's panel-keys directory through the host's protected backup process.

## Verification

Run dotnet test ARK-Server-Manager-Web.sln -c Release for the .NET package and apply tests. In the workshop directory, run npm test for the Node Function policy and media tests. For offline browser checks, run a disposable manager with CommunityWorkshop__Enabled=false and run node tests/ArkManager.WebTests/workshop.mjs with ARK_TEST_URL and ARK_TEST_PASSWORD set.

With authorization for disposable fixtures, run node verify-cloud.mjs with a temporary provisioning credential on stdin. The integration test uses ordinary user sessions for permission checks. The setup key creates and cleans up the isolated fixtures. Use a separate controlled inbox to verify real email delivery on a release candidate. An accepted OTP creation request and a successful synthetic token exchange test the API separately from delivery.

## Migration and backups

The v1 provisioner uses stable resource IDs, checks existing permissions, and creates missing schema. Export Appwrite data and configure backups before changing a production schema. Use an additive migration for compatible fields, a new Function or schema version for a breaking change, and test with a separate project before activating it. In Appwrite Console, keep the previous ready deployment available to roll back the Function. The baseline ships independently in the manager binary.


Use node maintenance.mjs for a read-only maintenance report. It finds abandoned images and unreferenced Workshop files older than 48 hours. During a maintenance window, disable the Workshop Function and rerun with --prune to reclaim those objects, expire short-lived rate and download events, and recount retained bytes. The script refuses to prune while the Function is enabled. It retains files referenced by any version or active profile and preserves monthly counters. Re-enable the Function after checking the result.

## Verified deployment

On November 28, 2026, Appwrite Cloud accepted deployment 6b0af5c5489fc848b11e in NYC. Disposable fixtures verified anonymous browsing, search and tag filtering, pending and published visibility, version history, downloads, ratings, favorites, comments, reports and confirmed moderator approval. Two distinct regular accounts tried unauthorized changes against the Function, TablesDB and Storage. The test verified that the intended owner and objects were unchanged. It also verified binary WebP upload, review visibility and separate thumbnail delivery.

Edge verified an Appwrite email-token request and verification, session persistence and logout, resuming the selected PvP preset after sign-in, screenshot publishing, and separation from local administrator APIs. The test retrieved the valid code through an authorized fixture request. End-to-end inbox delivery still needs a controlled mailbox. Separate offline Edge and Ubuntu checks verified that the built-in baseline remains available without Appwrite. The Windows Edge test also verified local admin selection, preview, application, and rollback.
## Use a template when creating a profile

Choose **Subscribe** on a published template to add its current version to the new-profile picker. **Unsubscribe** is available on the template page and in **Installed templates**. The picker includes both Official Server Settings variants by default.

Save as template on an existing server opens the private template form. It saves the complete profile, all three INIs, and schedules in the manager's protected data directory. Private templates can carry credentials and machine-specific settings. Set the installation directory, executable override, listen address, ports, CPU affinity and alternate save directory on each new server profile. Templates leave these values with the destination profile and omit the source’s shared TEK metadata profile ID. The template’s TEKWrapper tab can opt into one-time installation after the ARK server files are ready. A planned installation can be cancelled from the new server’s TEKWrapper tab. In Installed templates, open a private template to edit it with the same Administration and Configuration controls as a server profile, plus Mods and Scheduler sections. You can remove a template from that editor. Deleting a private template leaves existing profiles and submitted releases intact. Publish Template lists your private templates and includes their shareable settings automatically. A local administrator session is required to use a private template, and a Workshop account is required to submit it for review.

Published releases can optionally share the private template’s ordered ActiveMods IDs. The mod list travels with release notes for compatibility with the deployed Workshop API and shares its 700-character limit. Installed templates retain the shared load order, and the settings preview lets administrators choose whether to replace an existing server’s mod list. The manager uses Steam Workshop to download any selected mods through the normal server workflow.

Open **Installed templates** to manage the manager's subscriptions and private templates. In a server profile, open **Configuration → Apply a template** to compare current and new values and select individual changes. Workshop subscriptions cache the selected release for the manager. The public subscriber count represents signed-in Workshop accounts. Local administrators can manage subscriptions on their own installation while signed out of the Workshop.

Private templates with no shareable overrides can publish as defaults-only releases, with optional shared mods. The deployed v1 function requires a numeric entry in storage, so these releases pair a compatible payload with a reserved release-note marker. Current managers verify the release checksum and marker before treating it as an empty settings package. Update recipient managers before installing these releases to avoid seeing the compatibility XP setting in older clients.

Published template pages show the settings and mod load order for the selected version. Authors are automatically subscribed to each of their publications, including existing ones. Use **Edit template** on the publication or under **Installed templates → Subscriptions** to edit the listing and its shared settings. Edits are submitted as a new version for moderation. The approved version stays public during review.
