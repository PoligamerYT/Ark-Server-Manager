# Original ASM audit

The local reference is ASM 1.1.447.1 in `latest`. The audit compares its recovered `ServerProfile` bindings, `ServerSettingsControl`, original automation, Workshop and backup handlers, and application settings against the web catalog, profile store, process engine and tests. The [feature matrix](FEATURE_MATRIX.md) is the workflow inventory. The [configuration comparison](CONFIGURATION_PARITY.md) records implementation at the binding level.

The earlier manager supported configuration copying and import/export. This revision adds direct profile duplication into a separate installation root, with automatic startup disabled and known password settings omitted from the copied GameUserSettings file. It also adds removal of installed Workshop files after a stopped-server check. Removed files move to the profile's `manager-removed-mods` recovery directory and the matching item is removed from the saved load order. Existing worlds and unrelated mods stay in place.

The prior updater staged verification through an operator-configured HTTPS manifest and a separate manual PowerShell command. This revision adds discovery from the configured project's GitHub release repository and supervised activation for native releases. Cookie keys and revoked-session state now use the persistent application data directory. Existing manually installed panels may need a fresh sign-in when first switching to these stored keys.

Desktop-only dialogs, native third-party plug-ins, platform-specific host preferences, niche structured import behavior, and live gameplay outcomes are tracked separately from scalar binding coverage. Evidence from fixtures verifies only the covered sample. It does not establish full runtime parity. [Validation evidence](VALIDATION.md)
