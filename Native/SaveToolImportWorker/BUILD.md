# Reproducible worker runtime

The firmware compatibility build uses **ps5-payload-dev/sdk v0.43**, the version
referenced by Phoenixx1202/LegacyJB. Its runtime tables include 11.60 through
13.60. This is build-time coverage, not evidence of hardware validation.

- Release: https://github.com/ps5-payload-dev/sdk/releases/tag/v0.43
- Archive: `ps5-payload-sdk.zip`
- Archive SHA-256: `a9cc9929f21b2b2c5d5b309f3bab4997067c45281c0622cf4838b1aecba66fcb`
- `target/lib/crt1.o` SHA-256: `e13ce68fcd8525df4b480a37b6239827e30998284781f4dd0cf37ec06717371a`

Verify the archive hash and extract with `unzip` on Linux into a path without
spaces, preserving symlinks and executable permissions. Set `PS5_PAYLOAD_SDK`
to the extracted `ps5-payload-sdk` directory, then run `bash
Native/SaveToolImportWorker/build.sh` from the project. The build refuses an
unverified runtime; it never falls back to the global installation.

The script updates the embedded ELF and its managed SHA-256 together. Run
`STM_TEST_TMP=/tmp python3 Tools/Tests/worker_protocol_test.py` and the editor
integration checks before packaging. Firmware migration still requires console
tests of mounting, import, restore, saving again in-game, and normal exit.

References: [LegacyJB](https://github.com/Phoenixx1202/LegacyJB),
[ProsperoMgr](https://github.com/notmaj0r/ProsperoMgr), and
[PS5 Payload SDK by John Törnblom and contributors](https://github.com/ps5-payload-dev/sdk).
No kernel offsets or exploit implementation are copied into the application PRX.
