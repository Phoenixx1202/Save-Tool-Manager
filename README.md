# Save Tool Manager

A homebrew application for PlayStation 5 to browse installed applications, view PS5 trophies, and manage PS4 and PS5 saves using console storage or USB.

Back up your progress, restore an earlier copy, import saves into your current account, and bring supported Apollo PS4 exports to your PS5—all through a controller-friendly interface.

## Features

- Browse installed PS5 games and homebrew with cover art, installation details, storage usage, and available playtime information.
- View PS5 trophy progress, trophy grades, earned and pending trophies, and hidden trophy descriptions.
- Back up PS5 trophies to Console or USB as a single ZIP and restore them to the current account, including another account or another PS5.
- Browse PS4 and PS5 save containers and inspect their size, date, profile, and available descriptions.
- Back up selected saves to the console or a connected USB drive.
- Restore backups with a review screen and a separate confirmation.
- Import supported saves from another user into the current account while preserving the source.
- Import decrypted PS4 ZIP exports from Apollo Save Tool, including automatic creation and registration of missing slots.
- Select multiple slots or backups for sequential backup, import, or restoration.
- Check the current user's offline activation status and activate an inactive user from **Options**.

PS4 support covers save management in **Saves**. **Installed** and **Trophies** currently focus on PS5 applications. Applications without trophies are excluded from **Trophies**; games without saves or available backup/import sources are excluded from **Saves**.

## Getting started

1. Use a PS5 with a compatible homebrew environment and Legacy/system access enabled.
2. Install the Save Tool Manager PKG using your usual package installer.
3. Sign in to the local profile that should own the saves or trophies, then launch the application.
4. Connect your USB drive before opening the application if you plan to use USB backups or imports.

The application creates its working directory at `/data/SaveToolManager/` after obtaining the required access.

**Close the game before backing up, importing, or restoring its saves.** Keep the USB connected and let the operation finish before closing the application. Keep an independent copy of saves you want to preserve.

Use a USB filesystem that can hold the complete save image. Files are not split to work around FAT32's file-size limit.

## Installed applications and trophies

Open **Installed**, select a game or homebrew, and press **X** to view its details. The panel shows installation information and available trophy/save summaries. Use the white launch button below the name to start the selected application.

Open **Trophies** to view installed PS5 applications with trophy data. Select a game, then use **L1 / R1** to switch between all, earned, and pending trophies. **Square** reveals hidden descriptions; it does not unlock trophies or change progress.

## Back up a save

1. Open **Saves** and select a game.
2. Select the slot to copy. To copy several slots, mark each one with **Square**.
3. Choose **Backup** with **L1 / R1**, then press **X**.
4. Choose **Console** or **USB**, and select the destination device if more than one is listed.
5. Check the selected slots and available space, then press **X** to start.
6. Wait for the completion notification.

Each backup is saved in a new folder and checked before it is listed as complete. The original save remains unchanged. Completed backups appear in **Restore save**, showing their Console or USB location, and remain available after reopening the application.

A slot in Save Tool Manager is a save container exposed by the console. A game may store several in-game save slots inside one container; those internal slots are not listed separately.

## Restore a backup

1. Close the game and open **Saves**.
2. Select the game and slot, then choose **Restore save** with **L1 / R1**.
3. Choose **All**, **Console**, or **USB** to find the backup.
4. Select the backup, or mark several compatible backups with **Square**.
5. Press **X** and review which backup will be used and which destination slot will be replaced or created.
6. Confirm the restoration and wait for completion.
7. Open the game to check the restored progress.

Before replacing an existing slot, the application creates a safety backup on the console. Restoring a deleted slot requires sufficient registration metadata in the backup. The matching game must be installed before restoration.

Games with available backups or import sources can still appear in **Saves** after their local saves have been deleted. An uninstalled game may be shown by its title ID until installation information becomes available.

## Import a save into your account

Use this flow for supported saves from another local user, another user's Save Tool Manager backups, or external files in the import folders described below.

1. Switch to the **destination user** on the PS5.
2. Open **Options → User Status** and check that the user is **Active**.
3. Place external files in the correct folder, or connect the USB containing the complete original backup folders.
4. Open **Saves**, select the game/slot, and enter **Restore save**.
5. Select the external source and choose **Import to my account**. Multiple external sources can be marked with **Square**.
6. Review and confirm the import.
7. The application prepares an account-adapted backup on **Console** and selects the newly imported copy or copies for you.
8. Review the new/ready-to-restore entries, then confirm **Restore** separately.

**Import prepares a backup for your account. Restore applies that backup to the game's slot.** Importing alone does not replace the live save. The original source is preserved.

Other local users' supported saves are discovered automatically. Do not move files out of the system's user folders or rename an original backup's user folder to your own ID.

### Multiple selection

- **Square** marks or unmarks an entry. If nothing is marked, **X** operates on the focused entry.
- Select only one backup per destination slot in a batch.
- Import external sources and restore your own backups in separate batches.
- Operations run one at a time. If an entry fails or the batch is cancelled, later entries are not processed; earlier completed operations remain completed.
- Review the result before retrying a partially completed batch.

## Folder structure

`USB:/` means the root of your USB drive, such as `E:/` on a computer. The console sees connected drives as `/mnt/usb0/`, `/mnt/usb1/`, and so on.

| Purpose | USB | Console |
| --- | --- | --- |
| Save backups | `USB:/SaveToolManager/backups/` | `/data/SaveToolManager/backups/` |
| PS5 trophy backups | `USB:/SaveToolManager/trophies/backups/<PPSA>/` | `/data/SaveToolManager/trophies/backups/<PPSA>/` |
| External PS5 saves | `USB:/SaveToolManager/imports/PS5/<PPSA>/` | `/data/SaveToolManager/imports/PS5/<PPSA>/` |
| External PS4 saves and Apollo ZIPs | `USB:/SaveToolManager/imports/PS4/<CUSA>/` | `/data/SaveToolManager/imports/PS4/<CUSA>/` |

Use the actual title ID in place of `<PPSA>` or `<CUSA>`, such as `PPSA12345` or `CUSA12345`. Preserve capitalization and filenames. Renaming a title folder does not convert a save to another game or region.

### Save Tool Manager backups

These folders are generated automatically:

```text
SaveToolManager/
└── backups/
    └── <original-user-id>/
        └── <title-id>/
            └── <backup-folder>/
                ├── backup.json
                ├── save.img
                ├── key.bin       # PS4 only; required
                ├── param.sfo     # When available
                └── icon0.png     # When available
```

`backup.json` describes the backup and its file hashes. `save.img` contains the encrypted save image. PS4 backups also require their matching `key.bin`.

Copy the **entire folder hierarchy**, starting with `SaveToolManager/backups/`, when transferring backups to USB. Keep the original user ID and backup folder names. Do not edit the manifest, mix files from different backups, or move `save.img` into `imports`.

Backups belonging to another user are offered for import into your account. They must keep their original folder structure.

### External PS5 save images

```text
SaveToolManager/
└── imports/
    └── PS5/
        └── PPSA12345/
            ├── sdimg_GameSave0
            ├── sdimg_GameSave1
            └── sdimg_Global
```

Place supported `sdimg_*` images directly inside the title folder, preserving their original names. These are examples: each game uses its own slot names.

### External PS4 image and key pairs

```text
SaveToolManager/
└── imports/
    └── PS4/
        └── CUSA12345/
            ├── sdimg_save00
            ├── save00.bin
            ├── sdimg_sce_sdmemory
            └── sce_sdmemory.bin
```

Every `sdimg_<slot>` image needs its matching `<slot>.bin` key in the same folder. The key is 96 bytes. Keep each original pair together; a key from a different save cannot replace a missing key.

Encrypted pairs from another console are not guaranteed to be usable. For a save exported from a PS4 through Apollo, use the decrypted ZIP format below.

## Import an Apollo PS4 export

1. On the PS4, use **Apollo Save Tool** to export the desired save as a decrypted ZIP.
2. Copy the complete ZIP directly into `SaveToolManager/imports/PS4/<CUSA>/` on your USB.
3. Keep the archive closed. Do not extract it or wrap it in another ZIP.
4. On the PS5, use the activated destination account and keep the game closed.
5. Open **Saves → Restore save**, select the Apollo source, and confirm **Import to my account**.
6. Select the prepared Console backup and confirm **Restore**.

Example for Afterimage:

```text
SaveToolManager/
└── imports/
    └── PS4/
        └── CUSA41097/
            ├── CUSA41097-GameSave0_2026-12-07_170650.zip
            ├── CUSA41097-GameSave1_2026-12-07_170641.zip
            └── CUSA41097-Global_2026-12-07_170620.zip
```

Each ZIP represents one save container and contains one top-level slot folder:

```text
GameSave0/
├── sce_sys/
│   ├── param.sfo
│   ├── keystone
│   └── icon0.png       # When included in the export
└── <decrypted game files and folders>
```

The application checks the game and slot against the internal metadata. **You do not need to launch the game first to create the slot.** If the slot is absent, the application prepares a new PS4 container for this console and account; confirming restoration installs and registers it. Existing slots use a private copy during import.

This transfers a PS4 save for use by the **PS4 version of the game running on PS5**. It does not convert it into a native PS5-version save.

### Do I need to restore every ZIP?

Each ZIP is independent, but its purpose depends on the game. `GameSave0` and `GameSave1` may represent different playthroughs, while `Global` may contain shared settings or progression. Save Tool Manager does not interpret those game-specific relationships.

To reproduce a complete exported state, import and restore the related containers from the same export set. To replace only one playthrough, restore its container only when you know the game does not also need shared data. Keep the game closed until all selected containers are restored.

### Supported format limits

| Input | Requirements |
| --- | --- |
| Save Tool Manager PS5 backup | Complete backup folder and valid manifest/files. |
| Save Tool Manager PS4 backup | Complete backup folder, image, matching key, and valid manifest/files. |
| External PS5 image | Supported `sdimg_*` image under the matching `imports/PS5/<PPSA>/` folder. |
| External PS4 pair | Matching image and 96-byte key under `imports/PS4/<CUSA>/`. |
| Apollo PS4 ZIP | One decrypted slot per ZIP, valid `sce_sys/param.sfo`, and the required game metadata/files. |

Apollo ZIPs are limited to **512 MiB per archive**, **512 MiB of uncompressed contents**, and **4,096 entries**. Their contents must also fit the save container. Newly created containers use the size declared by the save metadata, up to **1 GiB**; existing containers are not resized.

Nested archive collections, multi-slot ZIPs, loose decrypted folders, and incomplete image/key pairs are not supported. Importing does not convert regions, game versions, or game-specific save formats.

## Back up PS5 trophies

Trophy backups are separate from save backups. Backup is available when the current profile has verified earned trophies for the game.

1. Close the game and open **Trophies**.
2. Select the game and choose **Back up trophies**, or press **Triangle**.
3. Use **L1 / R1** to choose **Console** or **USB**.
4. Select the destination device, review the available space, and press **X**.
5. Keep the device connected and wait for the completion notification. **Circle** cancels an operation in progress.

The application creates one ZIP for the game's associated trophy sets, preserving earned and locked states and achievement dates. It verifies the backup before marking it complete. Backing up does not change the original trophy progress.

| Destination | Folder |
| --- | --- |
| Console | `/data/SaveToolManager/trophies/backups/<PPSA>/` |
| USB | `USB:/SaveToolManager/trophies/backups/<PPSA>/` |

### Share a trophy backup

Send the **original ZIP created by Save Tool Manager**. Do not extract it, edit its contents, or wrap it in another ZIP. No save files or account folder need to be sent with it.

On the receiving USB, place the ZIP directly inside the matching game's title folder:

```text
SaveToolManager/
└── trophies/
    └── backups/
        └── PPSA12345/
            └── <trophy-backup>.zip
```

Replace `PPSA12345` with the actual game's title ID and keep the generated ZIP filename. To transfer a Console backup, copy its complete ZIP from the Console folder above into this USB structure. Trophy ZIPs belong in `trophies/backups/`, separate from save backups and import folders.

## Restore PS5 trophies between accounts and consoles

Backups from all source accounts are listed together. Restoration uses the **currently selected destination account**, regardless of which account created the backup. The same flow works on the original PS5 or another PS5.

1. On the destination PS5, install the matching game and switch to the account that should receive the trophies.
2. **Open the game once in that account** to register its trophy list, then close the game completely. No earned trophies are required on the destination account.
3. Connect the USB containing the trophy ZIP, or use a backup already stored on Console.
4. Open **Trophies**, select the game, and choose **Restore trophies**.
5. Use **L1 / R1** to select **All**, **Console**, or **USB**, then choose the backup with the directional pad.
6. Press **X** and review the source backup, destination account, and current and restored trophy counts.
7. Confirm the restoration and wait for completion. **Circle** leaves the confirmation without changing progress.
8. Exit Save Tool Manager, restart the PS5, and check the trophies and game in the destination account.

**Restoration replaces that game's trophy progress; it does not merge achievements.** The backup is adapted to the destination account while preserving the backed-up earned/locked states and dates. A safety copy of the previous destination progress is retained on Console. The original ZIP remains unchanged; restoring to a different account does not change the source account.

The game's registered trophy sets and catalog must match the backup. Missing registrations, incompatible trophy data, or an incomplete archive stop the operation. Renaming the title folder does not convert a trophy backup to another game or region.

Restoration has been tested between accounts on the same PS5 and via USB to another PS5. In the cross-console test, the trophies remained after restarting the destination PS5 and opening the game again. Compatibility with every game or firmware is not implied by these tests. PSN synchronization and trophy-level recalculation have not been validated. PS4 trophy backup and restoration are not included.

If restoration reports a recovery problem, keep the original ZIP and the application's local data, and retain `/data/SaveToolManager/trophies.log` for troubleshooting before opening the game.

## User status and activation

Press **Options** in the main library to open **User Status**.

**Active** and **Inactive** describe the local account's offline activation state, not an online connection or PSN sign-in. If the user is inactive, select **Activate user** and review the confirmation. Follow the restart message after successful activation, then reopen the application in the destination account before importing.

The application's version is shown in the lower-right corner of this panel.

## Troubleshooting

| Problem | What to check |
| --- | --- |
| A USB save does not appear | Check the exact folder structure, title ID, filename, and required key or manifest. Connect the drive before reopening the app. |
| A trophy backup does not appear | Keep the original ZIP directly in `SaveToolManager/trophies/backups/<PPSA>/` and select the matching game. |
| Trophy restoration asks for registration | Open the game once in the destination account, then close it completely and retry. No earned trophies are required. |
| A newly imported save is not applied in the game | Import prepares a Console backup. Complete the separate Restore confirmation. |
| A deleted slot cannot be restored | Its backup may lack the metadata required to register it. A supported complete Apollo PS4 export can create a missing slot automatically. |
| Import says the local loader is unavailable | Enable the local ELF loader on port 9021, then retry. |
| Available space is unknown | The app could not read the destination's free space; this does not mean the drive is empty. Check the device and its available storage. |
| A batch stops partway through | Check the result and retry only the remaining entries after resolving the reported problem. |
| The game rejects a restored save | Check title/region, game version, and whether related containers are missing. Keep the original export and your safety backup. |

For an import issue, include the application version, title ID, source format, operation, and error message when reporting it. Diagnostic files are stored under `/data/SaveToolManager/`, including `import-error.txt`, `import-worker.log`, `startup.txt`, and `exit.log`. Check timestamps: an old error file can remain after a later successful operation.

## Credits and acknowledgements

Save Tool Manager benefits from the work and shared research of these developers and projects:

| Developer / project | Contribution or reference |
| --- | --- |
| **earthonion** — [Garlic Save Manager](https://github.com/earthonion/garlic-savemgr) and [garlic-worker](https://github.com/earthonion/garlic-worker) | PS4/PS5 save-management references, save mounting, container creation, and account adaptation workflows. |
| **c0w-ar** — [ps5-sd-tool](https://github.com/c0w-ar/ps5-sd-tool) | PS5 save-data handling and metadata/API references. |
| **bucanero and Apollo contributors** — [Apollo Save Tool for PS4](https://github.com/bucanero/apollo-ps4) | Decrypted PS4 exports, save metadata research, and account-related SFO handling. |
| **n0llptr** — [PlayStation 5 Save Mounter](https://github.com/n0llptr/Playstation-5-Save-Mounter) | PS4 image/key handling and mounting references on PS5. |
| **John Törnblom and ps5-payload-dev contributors** — [OffAct](https://github.com/ps5-payload-dev/offact) and [ps5-payload-dev](https://github.com/ps5-payload-dev) | Offline account activation and the PS5 payload/runtime ecosystem. |
| **idlesauce** — [ps5-remoteplay-get-pin](https://github.com/idlesauce/ps5-remoteplay-get-pin) | Reference for mapping local users to account registry entries. |
| **kiikeep** — [KIK-Trophy](https://github.com/kiikeep/KIK-Trophy) | PS5 trophy backup, account adaptation, and trophy data preservation research. |
| **phantomptr** — [ps5upload](https://github.com/phantomptr/ps5upload) | Trophy file handling and replacement references. |
| **heydemoura** — [ps5-trophy-share](https://github.com/heydemoura/ps5-trophy-share) | Trophy backup format and portability research. |
| **SQLite authors** — [SQLite](https://www.sqlite.org/) | Database engine used for save registration. |
| **Rasmus Andersson and the Inter Project Authors** — [Inter](https://github.com/rsms/inter) | Typography used in the interface prototype. |


Upstream projects retain their respective authorship and licenses. The included save import helper is distributed under [GPL-3.0-or-later](Native/SaveToolImportWorker/LICENSE); this notice does not assign that license to unrelated components.



<img width="1918" height="1079" alt="image" src="https://github.com/user-attachments/assets/dd47c314-1ddc-41e2-b99f-559bcedd9de9" />

<img width="1918" height="1079" alt="image" src="https://github.com/user-attachments/assets/db7d8581-cf81-4d90-adc6-07832c754b21" />

<img width="1918" height="1079" alt="image" src="https://github.com/user-attachments/assets/812039d0-dde8-44c5-a3a0-91c54b48ed28" />

<img width="1918" height="1079" alt="image" src="https://github.com/user-attachments/assets/4ee91b99-32b5-4412-9a7e-39269971e0e8" />
