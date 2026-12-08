Save Tool Manager - local PS4/PS5 import worker (protocol v1)

Purpose
-------
Runs the save-image mount outside Unity, linked to libkernel_sys. Unity's
application libkernel lacks dependencies used by libSceFsInternalForVsh on
the tested console. This helper replaces that in-process import path.

Runtime
-------
Requires the console's ELF loader listening on 127.0.0.1:9021 and the existing
Legacy/system access. The Unity package contains the worker; it verifies its
SHA-256 and sends it to that local loader automatically for each import.
The worker listens ONLY on 127.0.0.1:9237, handles one authenticated job and
exits. No external service, download, HTTP server or remote interface.
The random local token correlates sessions; it is not a security boundary
against another process with root access on the same console.

Unity copies and hashes the source first. Only the private image under
/data/SaveToolManager/import-work/<32 lowercase hex>/save.img is accepted.
The active user is checked before and after modification. Only ACCOUNT_ID,
USER_ID and the user field of PARAMS may change in the SFO. Unity separately
checks the internal title and slot. The helper checks writes by reading back
and confirms unmount before reporting success. Disconnects and uncertain
unmounts prevent publication and preserve the private image. Do not delete
directories containing mount.pending until their mount state is resolved.
Restoring the prepared backup remains a separate user confirmation.

Build from the repository root (Linux/WSL)
---------------------------------------
PS5_PAYLOAD_SDK=/opt/ps5-payload-sdk bash Native/SaveToolImportWorker/build.sh
This creates out/SaveToolImportWorker.elf, updates the Unity .bytes resource
and regenerates its SHA-256 constant. Refresh Unity and build the PS5 player
before packaging; changing only the resource is not sufficient if the hash
constant changed. No proprietary SDK is required to build this helper.

Tests
-----
python3 Tools/Tests/worker_protocol_test.py
Unity: Save Tool Manager > Verify Console Readers and Languages
Unity: Save Tool Manager > Verify in Play Mode
The host tests compile production protocol/metadata code with a fake backend,
and production backend code with mocked PS5 APIs. They do not prove firmware
mount privileges, ELF-loader compatibility, PS5PARAM ioctls or game acceptance.

Physical validation
-------------------
Enable the local ELF loader, install the new PKG, use the activated destination
profile, select the foreign USB backup and confirm Import to my account.
After successful preparation, confirm Restore separately and check the game.
The source USB backup must remain unchanged. No console execution of this
worker was performed while preparing this build.

Diagnostics
-----------
/data/SaveToolManager/import-worker.log : native stages, return codes, errno
/data/SaveToolManager/import-error.txt  : managed exception and UTC time
Old import-native.log belongs to the replaced in-process mount path.
Codes: -12013 PS4 sealed-key decryption; -12002 private path; -12003 image/key; -12004 blob metadata;
-12005 SFO; -12006 mount; -12007 user; -12008 write/readback;
-12009 unmount; -12011 privileges; -12012 forbidden metadata patch.

License and references
----------------------
This helper is GPL-3.0-or-later; see LICENSE. It is provided without warranty.
PS5 API sequence references:
https://github.com/earthonion/garlic-worker
https://github.com/c0w-ar/ps5-sd-tool
Build toolchain/runtime reference:
https://github.com/ps5-payload-dev/sdk
The helper is a restricted local implementation, not the Garlic HTTP service.
Source and build scripts are distributed with the build as
SaveToolImportWorker-source.zip. The SDK is a separate build dependency;
its source, third-party notices and build instructions are available above.

PS4 support (2026-12-07)
-----------------------
PFS v1 uses a verified 96-byte key.bin in the same private job directory.
The helper reads the sealed key there, requires successful pfsmgr decryption
and mounts only the private image. It never calls PS5PARAM blob operations
for PS4 and never retries a failed PS4 decryption/mount using a zero key.
The SFO inside PFS is patched by indexed ACCOUNT_ID and USER_ID/PARAMS fields;
all other bytes (including game binding) remain unchanged. The sealed key is
retained byte-for-byte and published with the adapted image in a version 2
backup for the active user. No source or live destination save is mounted.
Native and managed tests use mocked console APIs. Physical PS4 cross-profile
import/restore/game acceptance remains untested; foreign-console encrypted
keys and PSID-bound saves are not guaranteed compatible.
Reference for separate PS4 key loading and mount ABI:
https://github.com/n0llptr/Playstation-5-Save-Mounter/blob/main/mounter_payload/main.c
Reference for indexed SFO account/user fields:
https://github.com/bucanero/apollo-ps4/blob/main/source/sfo.c

Apollo PS4 ZIP support: Unity validates/extracts game files into the private job's
apollo/ directory. On PATCH, backend apollo.h validates the trees, replaces only
non-sce_sys content in the private PS4 mount, verifies byte-for-byte readback and
preserves local SFO/keystone. Failures abort/detach, never publish a backup. The
same v1 protocol and separate confirmed restoration are retained. Tests exercise
the real backend on a mocked host mount; Apollo console validation is pending.

Apollo permissions correction (2026-12-07)
Existing game files are truncated in place, preserving their local inode, uid,
gid and permission bits. New entries inherit local parent ownership/mode rather
than remaining root-only. Obsolete game files are pruned after copy, excluding
sce_sys. Native mock tests verify preserved inode/permissions, full truncation,
readback, deletion of obsolete content and preservation of the local keystone.
The previous package passed copy verification but the physical game refused
loading with CE-100013-5; user also reported an in-app exit KP. Permissions are
a concrete defect and a suspected load-error cause, not a proven KP diagnosis.
A known-good locally created slot is required to retest this correction.


Fresh Apollo PS4 slot creation (2026-12-07)
-----------------------------------------
The previous existing-slot requirement applies only to the older build above.
A private create-ps4.bin request now permits creating a missing PS4 container.
create_ps4.h verifies the fixed request and own-account staged SFO, generates
a sealed key through pfsmgr, allocates with sceFsUfsAllocateSaveData and formats
with sceFsCreatePfsSaveDataImage. Exact 32768-byte block geometry is checked.
No zero-key or sparse-file fallback. Existing image/key is never overwritten.
Unity prepares the SFO with current user/account and console PSID HMAC before
mounting. PATCH still permits only the original restricted user/account edits.
Allowlisted metadata and game payload are copied to the private mount, then
read back and unmounted before publication. Only the separately confirmed
restore installs/registers the live slot. An uncertain unmount retains the
private files and lease. Game acceptance and firmware APIs require PS5 testing.
Codes: -12016 invalid creation request; -12017 key/allocation/format/geometry;
-12018 metadata seeding. Log stages: create-key-generate, create-key-decrypt,
create-allocate, create-format, create-image-ready, create-metadata-ready.
API/algorithm references:
https://github.com/earthonion/garlic-worker/blob/main/src/ps5/savedata.c
https://github.com/bucanero/apollo-ps4/blob/main/source/sfo.c

Fresh-slot identity read correction (2026-12-07)
----------------------------------------------
Console evidence BatchDiagnostics/20261208T000313Z stopped with
import_console_identity_unavailable before private image creation. The prior
Unity plugin lookup could not provide OpenPSID; logs do not distinguish symbol
resolution from API failure. No mount/restore was reached in this attempt.
The payload now reads sceKernelGetOpenPsId directly in its libkernel_sys runtime,
matching the API/buffer convention in the local ApolloSave-PS5 source/app/main.c.
Opcode 9 is an authenticated read-only HELLO with the same token/job/user/account
layout; opcode 10 returns exactly 16 nonzero bytes. User identity is checked
before/after the API. Error -12019 rejects API failure/empty ID/user change.
No mount, key creation or file publication occurs in this operation. The helper
closes its listener before the response connection; Unity waits for EOF before
launching the separate creation/import job. OpenPSID is not logged and temporary
buffers are wiped. The bundled payload hash is regenerated with this protocol.
Host protocol/backend tests and managed fragmented-response/error tests cover
the new branch. Actual identity retrieval and fresh-slot creation still need
the next PS5 test; existing-slot batch success does not validate this branch.

Physical follow-up (2026-12-07): CUSA41097 GameSave0/GameSave1/Global were
absent on Ativar before testing. All three were created from Apollo ZIPs,
published with createdContainer=true, restored and registered. Twelve backup
and destination files matched manifest hashes; no PS4 restore journal remained.
User confirmed game progress loaded, resaved and application exited without KP.
Evidence: Artifacts/ConsoleIntegration/BatchDiagnostics/20261208T001807Z.
This validates the tested title/runtime, not all games or firmware versions.
