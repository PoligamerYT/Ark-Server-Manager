# Migrate from ASM

1. Stop the original server cleanly after saving the world. Keep a filesystem copy of its installation, original .profile and backups before opening the installation in a new manager.
2. Set `Manager:ServerRoots` to one or more parent directories of the installations to be managed. Each profile needs its own installation directory.
3. Run the manager under an account with access to the existing dedicated server files. Choose **Import server** and select either an ASM JSON .profile or the native installation directory. Enter a host-local directory if the path recorded by ASM differs. On Linux, install the native Linux server to that directory before attempting launch.
4. Review the map, ports, cluster ID and save-directory name in **Administration**. In **Configuration**, verify the active platform’s three INI files. To move Windows settings to Linux, copy the existing WindowsServer INIs to a separate staging directory, review them, and place the reviewed versions in LinuxServer before startup. Preserve the originals.
5. Check that the game can find the existing saves, characters, mod directories and cluster data. If several servers share a cluster, move its data into the configured cluster root for the corresponding cluster ID. Review Steam branch selection before updating a migrated installation.
6. Open **Scheduler** and choose **Import desktop ASM schedules**. Select the original profile, confirm the repeat intervals and original time zone, and review the jobs before importing. This carries over enabled backup and update schedules and both weekly shutdown slots. Back up the server while it is stopped, then start it and verify the expected world loaded.

Import maps basic fields from the legacy profile and uses existing game files directly. To migrate additional settings from the profile itself, open Configuration, select the target INI, and use **Import settings from an ASM profile**. The application merges supported values into a draft for review. Game.ini import includes legacy engrams, crafting costs, stack sizes, spawn and loot lists, transfer restrictions, excluded indices, level ramps, experience caps, stat multipliers, and procedural terrain. Each INI can also receive its custom sections. Compare the draft with the original INI before saving. Legacy manager preferences and other unsupported objects still require separate review. A profile removal leaves the installation intact. Keep the old manager closed while the new one modifies that installation.

When importing an ASM `.profile`, **Preview settings for all three INI files** opens the three INI drafts in Configuration. The file selector marks drafts with unsaved changes. Review and save each file before leaving Configuration. Imported Survival of the Fittest profiles use dedicated Steam app 445400. Existing installations are recognized from their Steam app manifests when available.


### Restore ASM world archives

Put an ASM world ZIP in the selected profile's manager backup directory. The directory is reported in **Manager settings** and contains one subdirectory per profile ID. In **Backups**, select **Restore world** to replace just the active map or **Restore all** to apply the legacy map, player and tribe files. Keep the original ASM archive. The operation retains the previous save data and requires a stopped server.

### Export legacy manager preferences

Run the manager executable with the following arguments on the host that has the legacy per-user configuration. On Windows, use ArkManager.Web.exe.

~~~text
ArkManager.Web migrate-asm-settings <legacy-user.config> <new-settings.json>
~~~

The command produces a new JSON file with a `Manager` section for supported roots, backup and cluster paths, language, the public IPv4 address, and the original scheduling and shutdown timing defaults. On Windows it detects SteamCMD at the legacy data path when present. Review and merge the values into the web host configuration. Translate any Windows paths when the destination host is Linux. Configure administrator credentials separately.

To show the original translated configuration labels and tooltips, keep `Globalization` alongside the configured desktop `GameData` folder or set `Manager:LegacyLocalizationPath` to that directory. The manager reads its text dictionaries on either platform and falls back to its own labels when a resource is missing.

The profile importer carries over supported map URL settings, server command switches, and automatic start and crash recovery preferences. Review the automation settings before restarting the manager. In **Players and tribes**, select an access list and import entries from a legacy profile. Save the resulting draft to apply the merged Steam account IDs.
