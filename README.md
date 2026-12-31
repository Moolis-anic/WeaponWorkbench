# Weapon Workbench

English | [简体中文](README.zh_CN.md)

An SPT 5.0 web-based weapon preset workbench. Version `0.0.4-alpha`, by MiTarkov.

Generate valid weapon presets by weapon class in the browser, then save them directly to `userbuilds.weaponBuilds` in your SPT profile without manually importing a build code. WeaponBuildMaster build codes can still be exported as a backup sharing method.

See [CHANGELOG.md](CHANGELOG.md) for version history.

## Features

- Generate builds for 7 weapon classes: assault rifles/carbines, submachine guns, machine guns, pistols, bolt-action sniper rifles, designated marksman rifles, and shotguns.
- Optional slots are empty by default: magazine, optic, laser/tactical light, foregrip, and bipod. Slots required by the template are never cleared.
- The suppressor toggle is independent and off by default. When enabled, a suppressor is required. When disabled, no suppressor is required, but the optimizer may still choose one based on stats (ergonomics, recoil, and weight are included). When enabled, the optimizer recursively searches barrels, muzzles, and adapters for an installable suppressor path and filters out muzzle candidates that cannot accept a suppressor.
- All weapons use the **bare receiver** as the editing and generation baseline: no factory preset is loaded as the starting point. The page keeps both the "Restore bare receiver" (恢复裸枪) and "Apply factory preset" (套用原厂) buttons.
- All attachments, including required-slot attachments, can be removed. Missing required parts produce a warning and block saving.
- Recommendation ranking is computed from **factory preset data** (weapons without a factory preset fall back to the bare receiver). Saved user presets are scored on base stats and merged into the same ranking pool; they appear as differently colored cards on the left and can be loaded with one click.
- Class-weighted recommendations use five factors (ergonomics, MOA, recoil, weight, and muzzle velocity) plus RPM. Weights are fixed per class and cannot currently be edited on the page. RPM is scored only for full-auto/burst weapons; pistols, shotguns, and bolt-action sniper rifles are excluded.
- Stat scope (`0.0.4-alpha`): the catalog is built on the first request, after every mod's `OnLoad`, so it includes attachment value changes made by mods such as BetterAttachments. Ergonomics includes SkillsExtended proficiency bonuses. Proficiency recoil correction is off by default and can be enabled in the skill panel. Vanilla weapon skills are shown only as a combat estimate and are not included in the main stats.
- MOA validity rule: a bare-receiver baseline MOA below 0.38 is treated as invalid because the root COI is often an artifact; no red/green delta is shown. The optimizer uses the factory MOA as its reference, and `—` is displayed when there is no valid COI.
- Folded stock: primary stats are calculated in the unfolded state. Folded recoil is shown as a small reference note (stock recoil is excluded while ergonomics is still counted).
- Forced-suppressor slots use a tri-state structural check: VSS, AS VAL, and PP-91-01 Kedr-B are "suppressor required" (the toggle is forced on and disabled). Weapons whose required slots have no completable candidate are marked separately as "structurally unsolvable" and are not mislabeled as requiring a suppressor.
- Loudness (开火声音) is the sum of attachment `Loudness` values (more negative means quieter). It is informational only and is not used for suppressor identity detection or generation scoring.
- Once an optional slot (magazine, optic, tactical device, foregrip, or bipod) is enabled, a real attachment must be installed. A bipod adapter alone does not count as an installed bipod; the optimizer prefers a handguard with a bipod or an adapter-plus-bipod combination.
- Every preset stored in the profile is editable, including built-in SPT GunSmith presets; the source is a display label only. `weaponBuilds` is backed up automatically before writing, writes are locked per profile, failed saves roll back, and writing is blocked while in a raid.
- The saved preset list supports search, load, rename, overwrite, delete, and copying build codes.
- Gunsmith tasks (WeaponAssembly) parse saved quest data and solve for builds that satisfy ergonomics, total recoil (vertical + horizontal), weight, magazine capacity, inventory footprint (width/height), required items, and required item categories. The Gunsmith Tasks (枪匠任务) tab on the right can generate a passing build or open it in the weapon editor. The constraint checklist in the center panel shows pass/fail/delta for each requirement and refreshes live as you add or remove attachments manually. Custom constraints and manually selected required items are supported. Task validation uses base stats (skills excluded).

## Building

Requires the .NET 10 SDK. If you are using the SDK bundled with the workspace:

```bash
./tools/dotnet-sdk/dotnet.exe build WeaponWorkbench/WeaponWorkbench.csproj -c Release
```

By default, the build generates a clean, zip-ready staging directory inside the repository root:

```text
SPT_Runtime\user\mods\WeaponWorkbench\
```

The staged folder contains `WeaponWorkbench.dll`, `config.json`, `README.md`, `README.zh_CN.md`, `CHANGELOG.md`, and `wwwroot/`. The generated `SPT_Runtime` directory is ignored by Git and can be archived as-is. The default build does not write to the live game directory.

To additionally deploy the staged files to the live SPT runtime, enable `DeployLive` explicitly:

```bash
./tools/dotnet-sdk/dotnet.exe build WeaponWorkbench/WeaponWorkbench.csproj -c Release -p:DeployLive=true
```

Live deployment copies the DLL, `wwwroot`, and documentation without deleting the runtime's `state/` or `backups/` directories. An existing runtime `config.json` is preserved; the default config is copied only when the file is missing.

To create a distributable archive whose top-level directory is `SPT_Runtime`:

```powershell
Compress-Archive -Path .\WeaponWorkbench\SPT_Runtime -DestinationPath .\WeaponWorkbench-0.0.4-alpha.zip -Force
```

The project defaults `GameDir` to `F:\Games\EscapeFromTarkov`. For a different location, override it on the command line, for example:

```bash
./tools/dotnet-sdk/dotnet.exe build WeaponWorkbench/WeaponWorkbench.csproj -c Release -p:GameDir=D:\Games\EscapeFromTarkov -p:DeployLive=false
```

The staging root can also be changed with `-p:StageRoot=<path>`; the package layout below that root still starts with `SPT_Runtime\user\mods\WeaponWorkbench`.

## API

All endpoints are served under `https://127.0.0.1:6969/weapon-workbench/api`.

- `GET  /weapon-workbench/api/bootstrap`
- `GET  /weapon-workbench/api/weapons?profileId=` (returns `weapons` and `presets` in one merged ranking pool)
- `GET  /weapon-workbench/api/weapon/{tpl}?profileId=`
- `GET  /weapon-workbench/api/catalog/version`
- `POST /weapon-workbench/api/catalog/reload`
- `GET  /weapon-workbench/api/self-test?profileId=`
- `POST /weapon-workbench/api/evaluate`
- `POST /weapon-workbench/api/generate`
- `GET  /weapon-workbench/api/gunsmith/tasks`
- `POST /weapon-workbench/api/gunsmith/solve`
- `POST /weapon-workbench/api/gunsmith/check`
- `GET  /weapon-workbench/api/builds?profileId=`
- `POST /weapon-workbench/api/builds`
- `PATCH /weapon-workbench/api/builds/{id}`
- `DELETE /weapon-workbench/api/builds/{id}?profileId=`

Write endpoints require the `X-Workbench-Request: 1` request header and accept only local requests or sessions authenticated through the SPT web login.

## Notes

- After saving, reopen the weapon modding screen in game or log in again so the client refreshes its preset list.
- Stat definitions (`0.0.4-alpha`):
  - Data source: the `TemplateTable` after all mods have finished `OnLoad` (built lazily on the first request; rebuild with `/weapon-workbench/api/catalog/reload`).
  - Weight = Σ(weapon + attachments) weight; Ergonomics = min(100, base ergonomics × (1 + proficiency ergonomics % per level × level) + Σ attachment ergonomics).
  - Recoil = base recoil × (1 + Σ attachment recoil modifiers / 100) × (1 − proficiency recoil % per level × level). Proficiency recoil is excluded by default and takes effect after enabling its toggle.
  - Folded reference: when root `upd.Foldable.Folded=true`, ignore `mod_stock` recoil modifiers and keep ergonomics. Primary stats are still calculated in the unfolded state.
  - MOA = COI × 34.3775 × (1 − Σ accuracy modifiers / 100). When a barrel is installed, the barrel COI replaces the receiver COI. When there is no valid COI, `moaValid=false` and the value is displayed as `—`. A bare-receiver baseline MOA below 0.38 is treated as an invalid baseline and no delta is shown.
  - Muzzle velocity = default ammo InitialSpeed × (1 + Σ velocity modifiers / 100).
  - Loudness = Σ attachment `Loudness` (more negative means quieter); display only.
  - Vanilla weapon skills (-10% recoil and +0.2% ergonomics per level) are shown only in the combat estimate and are not included in the primary stats.
- Proficiency configuration comes from `NatoWeapons` / `EasternWeapons` in `user/mods/SkillsExtended/Resources/Configs/SkillsConfig.json`. If the file is missing, proficiency corrections are disabled automatically.
- Calibration data for 9 Gunsmith sets and PL-15 Balanced is stored in `tests/gunsmith-calibration.json`; `/weapon-workbench/api/self-test` returns the live deviation table (tolerances: ergonomics ±0.5, recoil ±2).
- Auto-generation skips mod attachments with clearly abnormal stats (weight < 0.001, |ergonomics| > 60, |recoil| > 50, |accuracy| > 25). Legitimate lightweight stocks are no longer filtered out, and the manual attachment list always shows every attachment.
- Gunsmith task solving uses base stats. Folded-footprint constraints try both the unfolded and folded states. When no feasible build exists, it returns the closest build with per-item deltas.
- This version does not cover equipment presets, magazine presets, flea market purchases, cloud AI, or visual class-weight settings.
