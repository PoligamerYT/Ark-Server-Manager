# Original ASM audit

The local reference is ASM 1.1.447.1 in `latest`. The audit compares its recovered `ServerProfile` bindings, `ServerSettingsControl`, original automation, Workshop and backup handlers, and application settings against the web catalog, profile store, process engine and tests. The [feature matrix](FEATURE_MATRIX.md) is the workflow inventory. The [configuration comparison](CONFIGURATION_PARITY.md) records implementation at the binding level.

The earlier manager supported configuration copying and import/export. This revision adds direct profile duplication into a separate installation root, with automatic startup disabled and known password settings omitted from the copied GameUserSettings file. It also adds removal of installed Workshop files after a stopped-server check. Removed files move to the profile's `manager-removed-mods` recovery directory and the matching item is removed from the saved load order. Existing worlds and unrelated mods stay in place.

The prior updater staged verification through an operator-configured HTTPS manifest and a separate manual PowerShell command. This revision adds discovery from the configured project's GitHub release repository and supervised activation for native releases. Cookie keys and revoked-session state now use the persistent application data directory. Existing manually installed panels may need a fresh sign-in when first switching to these stored keys.

The desktop sync, mod inspection, Open RCON, player profile and tribe profile dialogs have web workflows. Sync copies explicit configured gameplay values and profile automation settings, with preview, stopped-target checks and stale-file detection. The mod scan shows whether both parts of a Workshop installation are present. The remote console uses host-defined endpoints. Player and tribe details provide browser downloads in place of opening Explorer on the server. [Web equivalents](UI_REFERENCE.md)

TEK launcher metadata and native layout diagnostics are complete. Binary installation and replacement remain deliberately unsupported because the upstream binary's primary behavior is Steam ownership-check bypass. See the [TEKWrapper integration boundary](TEKWRAPPER_INTEGRATION.md).

The Windows plug-in adapter covers the documented IPlugin and IAlertPlugin interfaces. Third-party behavior depends on the plug-in. Host deployment settings are configured on the host. Specialized structured import edge cases and live gameplay outcomes need evidence from representative servers and saved profiles. [Validation evidence](VALIDATION.md)
