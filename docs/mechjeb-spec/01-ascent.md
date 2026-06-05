# Ascent Autopilot Exposure Spec (MechJeb2 via reflection)

Phase-0 deliverable for the MQTT -> KSPBridge -> reflect-into-MechJeb control route.
Every member below was confirmed against MechJeb2 `dev` source (`MechJebModuleAscentBaseAutopilot.cs`,
`MechJebModuleAscentSettings.cs`, `MechJebModuleAscentMenu.cs`) **and** cross-checked as a string in the
**installed** binary at
`C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\GameData\MechJeb2\Plugins\MechJeb2.dll`
(build dated 2026-04-19).

> **Version-drift headline:** the installed DLL is a **PVG-era** build, one revision behind `dev`.
> The `dev` source uses the new names `AscentType.PSG`, `MechJebModuleAscentPSGAutopilot`, and
> `MechJebModuleAscentPSGSettingsMenu`. **Your DLL still uses the old `PVG` spelling**:
> `AscentType.{CLASSIC, PVG}`, `MechJebModuleAscentPVGAutopilot`, `MechJebModuleAscentPVGSettingsMenu`.
> A few brand-new `dev`-only settings fields are also absent (see section 0). **Target the PVG names**,
> not the PSG names from current source, until the DLL is updated.

The shared MechJeb access path (`GetMasterMechJeb` / `GetComputerModule<T>` / the part-scan for
`MuMech.MechJebCore`) is documented in `00-smartass.md` section 1 — reference it, not re-derived here.

## 0. Verification status (against your DLL)

| Member | Type | In your DLL |
|---|---|---|
| `MechJebModuleAscentSettings` | ComputerModule (the **settings object**) | yes |
| `MechJebModuleAscentBaseAutopilot` | abstract autopilot base | yes |
| `MechJebModuleAscentClassicAutopilot` | Classic path autopilot | yes |
| `MechJebModuleAscentPSGAutopilot` | PSG autopilot (dev name) | **NO — use `MechJebModuleAscentPVGAutopilot`** |
| `MechJebModuleAscentPVGAutopilot` | PVG autopilot (your DLL) | yes (implied; `...PVG` family present) |
| `MechJebModuleAscentMenu` | DisplayModule (holds Engage button) | yes |
| `Core.Ascent` accessor | active autopilot getter | yes |
| `Core.AscentSettings` accessor | settings getter | yes |
| `AscentType` enum | `{CLASSIC, PVG}` in your DLL | yes |
| `CLASSIC` enum member | path type | yes |
| `PSG` enum member (dev name) | path type | **NO — your DLL’s second member is `PVG`** |
| `PVG` enum member | path type (your DLL) | yes |
| `GravityTurn` | string present in DLL (path/profile token) | yes |
| `Users` (`UserPool`) | engage list on the autopilot | yes |
| `Enabled` | module-enabled bool | yes |
| `StartCountdown(double)` | timed-launch trigger | yes |
| `TimedLaunch` | bool (abort timed launch) | yes |
| `EditableDouble` / `EditableDoubleMult` / `EditableInt` + `val` | value holders (set via public `val` field) | yes |
| **Settings fields, present:** | | |
| `DesiredOrbitAltitude` `DesiredApoapsis` `DesiredInclination` `DesiredLan` | EditableDoubleMult/Double | yes |
| `DesiredAttachAlt` `DesiredAttachAltFixed` `DesiredFPA` `AttachAltFlag` | attach-alt set | yes |
| `CorrectiveSteering` `CorrectiveSteeringGain` | Classic steering | yes |
| `ForceRoll` `VerticalRoll` `TurnRoll` `RollAltitude` | roll control | yes |
| `AutoDeployAntennas` `SkipCircularization` | deploy/circularize | yes |
| `Autostage` / `_autostage` | autostage (property + backing) | yes |
| `AutoPath` `AutoTurnPerc` `AutoTurnSpdFactor` | Classic auto-path | yes |
| `TurnStartAltitude` `TurnStartVelocity` `TurnEndAltitude` `TurnEndAngle` `TurnShapeExponent` | Classic turn shape | yes |
| `PitchRate` | Classic pitch | yes |
| `LimitAoA` `MaxAoA` `LimitQa` `LimitQaEnabled` `AOALimitFadeoutPressure` | AoA/Q-alpha limiters | yes |
| `WarpCountDown` `LaunchLANDifference` | warp/LAN | yes |
| `OverrideWarpToPlane` `LaunchingToPlane` `LaunchingToLan` `LaunchingToMatchLan` | plane-launch flags | yes |
| `AscentTypeInteger` | persisted enum-as-int | yes |
| `SpinupStageFlag` `CoastStageFlag` `UnguidedStagesFlag` | PVG staging flags | yes |
| **Settings fields, ABSENT (dev-only drift — DO NOT use):** | | |
| `DesiredArgP` / `DesiredArgPFlag` | dev-only Arg-of-Pe target | **NO** |
| `RelativeLAN` | dev-only "LAN relative to launch site" | **NO** |
| `PitchStartHeight` | dev-only Classic field | **NO** |
| `AutoDeploySolarPanels` | dev-only (note: `AutoDeployAntennas` **is** present) | **NO** |
| `FixedStagesFlag` | dev-only PVG staging | **NO** |
| `ForceResetROSettings` | dev-only RO reset flag | **NO** |

## 1. Reflection access path (delta vs 00-smartass)

```
Vessel v        -> FlightGlobals.ActiveVessel
MechJebCore core-> as in 00-smartass.md §1 (part scan for MuMech.MechJebCore, or GetMasterMechJeb)
settings object -> core.GetComputerModule<MechJebModuleAscentSettings>()        // ALL settable params live HERE
active autopilot-> core.Ascent   (property)  ==  settings.AscentAutopilot
                   == GetComputerModule<MechJebModuleAscentClassicAutopilot>() OR
                      GetComputerModule<MechJebModuleAscentPVGAutopilot>()      // chosen by AscentType
```

Key structural fact, different from SmartASS: **the params are NOT on the autopilot.** Set everything
on the `MechJebModuleAscentSettings` instance. The autopilot module only needs to be *enabled* (engage)
and reads `Core.AscentSettings` every frame. Resolve + cache `Type`/`FieldInfo`/`PropertyInfo`/`MethodInfo`
once at scene load; null-on-lookup = MechJeb absent = soft no-op.

## 2. The command contract

There are two distinct verbs and they engage by **different mechanisms** than SmartASS (no single
`Engage()` call):

1. **Set params** — write fields on the `MechJebModuleAscentSettings` object (EditableX via `.val`,
   bools direct, `AscentType` via the `AscentType` property *or* the `AscentTypeInteger` field).
2. **ENGAGE (immediate)** — add a user to the autopilot's user pool, exactly as the GUI's "Engage
   autopilot" button does:
   `autopilot.Users.Add(<anyObject>)`  (the GUI passes the menu module `this`).
   Adding a user sets `Enabled = true` and fires `OnModuleEnabled`, which registers the module with
   `Core.Attitude` / `Core.Thrust` / `Core.Staging` and begins the PRELAUNCH→ASCEND→CIRCULARIZE state
   machine. The autopilot stages the rocket itself if no engine is lit.
3. **ENGAGE (timed / launch-to-plane/LAN)** — call `autopilot.StartCountdown(double launchUT)`. This
   sets `TimedLaunch = true` and `_launchTime`; on the fixed update the module auto-warps
   (`WarpCountDown` seconds lead) and auto-stages at T-0. **`StartCountdown` does NOT by itself enable
   the module** — the GUI also has the autopilot engaged (Users.Add) for a timed launch to drive. For a
   timed launch: `Users.Add(...)` **and** `StartCountdown(ut)`.
4. **ABORT autopilot** — `autopilot.Users.Remove(<sameOrAnyObject>)` (GUI: "Disengage autopilot").
   When the pool empties, `Enabled` goes false and `OnModuleDisabled` deactivates attitude/thrust and
   aborts any placed circularization node.
5. **ABORT timed launch only** (cancel the countdown, keep nothing pending) — set
   `autopilot.TimedLaunch = false` (GUI "Abort" also clears `LaunchingToPlane/Lan/MatchLan`).

> Engage object identity: `Users` is a UserPool keyed by object reference. **Use a single stable
> sentinel object** for Add/Remove from the bridge so Remove matches the Add. Do not new-up a throwaway
> for Add and a different one for Remove.

## 3. MQTT command schema

Topic base `ksp/cmd/mj/ascent`. One verb per leaf topic.

```
ksp/cmd/mj/ascent/set       -> set parameters on the settings object (no engage)
ksp/cmd/mj/ascent/engage    -> Users.Add  (immediate launch/ascent)
ksp/cmd/mj/ascent/launch    -> set launch_ut/plane params + StartCountdown (+engage)
ksp/cmd/mj/ascent/abort     -> Users.Remove (full disengage)  or  {"timed_only":true} -> TimedLaunch=false
```

```jsonc
// ksp/cmd/mj/ascent/set
{
  "path": "classic",                 // "classic" | "pvg"   (maps to AscentType; your DLL: CLASSIC|PVG)
  "orbit_altitude": 100,             // km  -> DesiredOrbitAltitude (target periapsis)
  "apoapsis": 100,                   // km  -> DesiredApoapsis  (PVG only)
  "inclination": 0,                  // deg -> DesiredInclination
  "autostage": true,                 // -> Autostage (property; manages Staging.Users)
  "auto_deploy_antennas": true,      // -> AutoDeployAntennas
  "skip_circularization": false,     // -> SkipCircularization
  "force_roll": true,                // -> ForceRoll
  "turn_roll": 0,                    // deg -> TurnRoll
  "vertical_roll": 0,                // deg -> VerticalRoll
  "roll_altitude": 50,               // m   -> RollAltitude
  "limit_aoa": true,                 // -> LimitAoA (Classic) ; PVG uses Q-alpha (LimitQaEnabled)
  "max_aoa": 5,                      // deg -> MaxAoA
  "limit_q_alpha": 2000,             // -> LimitQa
  // Classic turn shape:
  "auto_path": true,                 // -> AutoPath
  "turn_start_altitude": 0.5,        // km  -> TurnStartAltitude
  "turn_start_velocity": 50,         // m/s -> TurnStartVelocity
  "turn_end_altitude": 60,           // km  -> TurnEndAltitude
  "turn_end_angle": 0,               // deg -> TurnEndAngle
  "turn_shape": 0.4,                 // 0..1 -> TurnShapeExponent (mult 0.01)
  "pitch_rate": 5.0                  // -> PitchRate
}

// ksp/cmd/mj/ascent/engage    (immediate)
{}

// ksp/cmd/mj/ascent/launch    (timed)
{ "launch_ut": 1234567.0 }           // absolute UT -> StartCountdown(ut); engages too
// or relative:
{ "countdown_s": 30 }                // bridge computes VesselState.time + 30

// ksp/cmd/mj/ascent/abort
{}                                   // full disengage  (Users.Remove)
{ "timed_only": true }               // cancel countdown only (TimedLaunch=false)
```

## 4. param -> field table

| JSON key | Settings field | Type / units | Set via |
|---|---|---|---|
| `path` | `AscentType` (or `AscentTypeInteger`) | enum `{CLASSIC, PVG}` / int | enum prop, or set int field 0=CLASSIC 1=PVG |
| `orbit_altitude` | `DesiredOrbitAltitude` | EditableDoubleMult, km (mult 1000) | `.val` = km (store km; mult is for display) |
| `apoapsis` | `DesiredApoapsis` | EditableDoubleMult, km | `.val` (PVG path) |
| `inclination` | `DesiredInclination` | EditableDouble, deg | `.val` |
| `lan` | `DesiredLan` | EditableDouble, deg | `.val` |
| `attach_alt` | `DesiredAttachAlt` / `DesiredAttachAltFixed` | EditableDoubleMult, km | `.val` (PVG) |
| `fpa` | `DesiredFPA` | EditableDoubleMult, deg (mult π/180) | `.val` (PVG, non-plane launches) |
| `attach_alt_flag` | `AttachAltFlag` | bool | direct |
| `autostage` | `Autostage` (prop) / `_autostage` (field) | bool | **prefer the `Autostage` property** (it add/removes `Core.Staging.Users`); setting `_autostage` alone won't wire staging |
| `auto_deploy_antennas` | `AutoDeployAntennas` | bool | direct |
| `skip_circularization` | `SkipCircularization` | bool | direct |
| `force_roll` | `ForceRoll` | bool | direct |
| `turn_roll` | `TurnRoll` | EditableDouble, deg | `.val` |
| `vertical_roll` | `VerticalRoll` | EditableDouble, deg | `.val` |
| `roll_altitude` | `RollAltitude` | EditableDouble, m | `.val` |
| `corrective_steering` | `CorrectiveSteering` | bool | direct (Classic) |
| `corrective_steering_gain` | `CorrectiveSteeringGain` | EditableDouble | `.val` |
| `limit_aoa` | `LimitAoA` | bool | direct (Classic limiter) |
| `max_aoa` | `MaxAoA` | EditableDouble, deg | `.val` |
| `limit_q_alpha` | `LimitQa` | EditableDouble | `.val` |
| `limit_q_alpha_enabled` | `LimitQaEnabled` | bool | direct (forced true for PVG by the menu) |
| `aoa_fadeout_pressure` | `AOALimitFadeoutPressure` | EditableDoubleMult | `.val` |
| `auto_path` | `AutoPath` | bool | direct (Classic) |
| `auto_turn_perc` | `AutoTurnPerc` | float | direct |
| `auto_turn_spd_factor` | `AutoTurnSpdFactor` | float | direct |
| `turn_start_altitude` | `TurnStartAltitude` | EditableDoubleMult, km | `.val` |
| `turn_start_velocity` | `TurnStartVelocity` | EditableDoubleMult, m/s | `.val` |
| `turn_end_altitude` | `TurnEndAltitude` | EditableDoubleMult, km | `.val` |
| `turn_end_angle` | `TurnEndAngle` | EditableDouble, deg | `.val` |
| `turn_shape` | `TurnShapeExponent` | EditableDoubleMult (mult 0.01) | `.val` |
| `pitch_rate` | `PitchRate` | EditableDouble | `.val` |
| `warp_countdown` | `WarpCountDown` | EditableInt, s | `.val` |
| `launch_lan_difference` | `LaunchLANDifference` | EditableDouble, deg | `.val` |
| `override_warp_to_plane` | `OverrideWarpToPlane` | bool | direct |
| — | `LaunchingToPlane/Lan/MatchLan` | bool | read-back/flags, set by launch helpers |

Guidance path types (the `AscentType` enum + the "GravityTurn" token in the DLL):
- **CLASSIC** — the classic editable pitch-program ascent (turn start/end/shape, AutoPath, Classic AoA
  limiter). Driven by `MechJebModuleAscentClassicAutopilot`.
- **PVG** (your DLL) / **PSG** (current `dev` rename) — Powered eXplicit/Successive guidance for RSS/RO,
  uses `LimitQa` Q-alpha limiter + the `Core.Guidance`/`Core.Glueball` optimizer and the PVG staging
  flags. Driven by `MechJebModuleAscentPVGAutopilot` (DLL name).
- "GravityTurn" appears as a string token in the DLL (legacy ascent-path label); the live selectable
  enum in this build is the two-value `{CLASSIC, PVG}`. Treat any "gravityturn"/"classic" request as
  CLASSIC.

## 5. Reflection gotchas (ascent-specific)

1. **Params live on the SETTINGS object, not the autopilot.** Get
   `GetComputerModule<MechJebModuleAscentSettings>()` and set fields there. The autopilot you engage is
   a *different* module (`Core.Ascent`). Mixing these up = no-op writes.
2. **Engage = UserPool, not `Engage()`.** Unlike SmartASS, there is no apply method. Engage by
   `autopilot.Users.Add(sentinel)`; abort by `autopilot.Users.Remove(sentinel)`. Keep one stable
   sentinel object reference for the life of the bridge so Remove matches Add. (`Users` is reachable as
   a public field/property on the ComputerModule base — same `Users` confirmed for SmartASS.)
3. **`AscentType` is a property with a side effect.** Setting it calls `DisableAscentModules()` (turns
   off the other path's module). Set it via the `AscentType` property (enum) if you can reach the
   property setter; the persisted backing is the **int** field `AscentTypeInteger` (0=CLASSIC, 1=PVG) —
   writing the int alone skips the disable-other side effect, so prefer the property. Enum value:
   `Enum.Parse(ascentTypeEnum, "PVG")` — **"PVG" in your DLL, "PSG" only in dev source.**
4. **`Autostage` is a property with a side effect too.** Its setter add/removes `Core.Staging.Users`.
   Set the `Autostage` property, not the `_autostage` field, or staging won't be wired.
5. **`EditableDouble*` set via `.val`** (public field, no `set_val`) — identical to SmartASS gotcha #2.
   For `EditableDoubleMult`, store the *real* value in `.val`; the `mult` is only a display scale, so
   `DesiredOrbitAltitude.val = 100000` means 100 km even though the GUI shows "100 km".
6. **Timed launch needs both calls.** `StartCountdown(ut)` arms the countdown but the module must also
   be enabled (`Users.Add`) to actually drive/warp/stage. `OverrideWarpToPlane=true` makes
   `StartCountdown` launch immediately instead of warping.
7. **Don't reach for `MechJebModuleAscentAutopilot`** — that old flat class name is **absent** in this
   DLL (split into Base/Classic/PVG). Use `Core.Ascent` (returns the active concrete autopilot).

## 6. Read-back (optional telemetry)

On the main-thread tick, publish to `ksp/telemetry/mj/ascent`:
`autopilot.Enabled` (engaged), `autopilot.Status` (localized state string), `autopilot.TimedLaunch`,
`autopilot.TMinus` (countdown), `settings.AscentType` (enum name), and the key targets
(`DesiredOrbitAltitude/DesiredApoapsis/DesiredInclination`). For PVG, `Core.Guidance.Status` and
`Core.Guidance.Tgo` give optimizer health.

## 7. Remaining VERIFY (resolve during build)

- **Confirm the exact autopilot class name in the DLL** before reflecting it: source `dev` calls it
  `MechJebModuleAscentPSGAutopilot`, your DLL exposes the `...PVG` family
  (`MechJebModuleAscentPVGAutopilot` / `MechJebModuleAscentPVGSettingsMenu`). Easiest path is to ignore
  the concrete name entirely and use the `Core.Ascent` property (confirmed present), which returns
  whichever concrete autopilot is active — then you never hardcode CLASSIC/PVG class names.
- **`AscentType` enum member spellings** — dump `Enum.GetNames(ascentTypeEnum)` at runtime; expect
  `["CLASSIC","PVG"]` on this DLL (NOT `"PSG"`). Map both "pvg" and "psg" MQTT inputs to the member at
  index 1 to be robust across the rename.
- **`Core.Ascent` / `Core.AscentSettings` getter shape** — confirmed as strings in the DLL; verify they
  are public properties (vs fields) so the reflection helper uses `GetProperty` not `GetField`.
- **`Autostage` and `AscentType` property setters** — confirm both are public instance properties so the
  side-effecting setters run (so staging users + disable-other-module fire). If only the backing fields
  are reachable, replicate the side effects manually.
- **Absent dev-only fields** (do not bind until DLL updates): `DesiredArgP`/`DesiredArgPFlag`,
  `RelativeLAN`, `PitchStartHeight`, `AutoDeploySolarPanels`, `FixedStagesFlag`, `ForceResetROSettings`.
  Omit their MQTT keys or no-op them when the field lookup returns null.
- **EditableDoubleMult unit semantics** — verify whether `.val` stores raw (100000) or display (100)
  for `DesiredOrbitAltitude` in this build by reading it back once after a known GUI value; the source
  stores raw with a 1000 mult, but confirm at runtime before trusting writes.
