# Game version

The game build SpireParty is developed and tested against. Re-check `release_info.json`, `sts2.runtimeconfig.json` and `sts2.dll` before every release.

| Field | Value |
| --- | --- |
| Checked on | 2026-12-06 with `tools/check-update.ps1` (steps 1-4: 0 fail, 2 review, all 18 adapters applied, 19 with 0.2.0's RunHistory; `sts2.dll` SHA-256 starts ddceb87905b6096d) |
| Steam branch (beta key) | `public-beta` |
| Steam build ID | 26909018 |
| `release_info.json` version | v0.114.0 |
| `release_info.json` commit | a7b9a9c0 |
| `release_info.json` date | 2026-11-25T01:08:25+00:00 |
| `release_info.json` branch | v0.114.0 |
| `release_info.json` main_assembly_hash | -1918903744 |
| .NET runtime (`sts2.runtimeconfig.json`) | Microsoft.NETCore.App 9.0.7, tfm net9.0 |
| Engine | MegaDot v4.5.1.m.14.mono.custom_build |
| `sts2.dll` size (Windows) | 10,700,288 bytes |
| Save versions (log) | PrefsSave v2; ProfileSave v2; SerializableProgress v25; RunHistory v12; SerializableRun v22; SettingsSave v8 |
| ModelIdSerializationCache hash (vanilla, log) | 3397020519 |

**v0.115.0 (5b7e59a8, 2026-12-10) is installed but not yet fully checked** (2026-12-11): SpireParty needed two fixes for it (see findings.md, "Game v0.115.0 changes"); run `tools/check-update.ps1` and update this table.

Previous build: v0.113.1 (d09d48e5), Steam 26660232, checked 2026-11-16 to 2026-11-19.

## Machines

| Machine | OS | Build verified | SpireParty loads |
| --- | --- | --- | --- |
| Windows VM | Windows 11 Pro 10.0.26200 | v0.114.0 / Steam 26909018 | Yes (0.1.0, played by the user on v0.114.0 before 2026-12-06; 0.2.0 Debug, 2026-12-06: check-update launch, all 8 scenarios, Run History screenshots for 5 and 8 players) |
| Linux laptop | Fedora 44 (kernel 7.2.13) | v0.114.0, `public-beta` (user report: 0.1.0 played across Windows and Linux on this build) | Yes (0.1.0, user report before 2026-12-06; 0.2.1 test build, 2026-12-06: game starts, Run History checked by the user) |
