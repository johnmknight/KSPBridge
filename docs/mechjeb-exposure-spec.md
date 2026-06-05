# MechJeb2 Exposure Spec - master index & shared conventions

Full controllable + readable surface of MechJeb2 (KSP 1.12.5) for the MQTT -> KSPBridge ->
reflection control route. Every member in the per-module sections was confirmed present as a string
in the **installed** binary at
`C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\GameData\MechJeb2\Plugins\MechJeb2.dll`
- target build **MechJeb2 2.15.2.0** (installed 2026-06-05; **PVG** ascent, **spaceplane present**) - and
cross-checked against MechJeb2 source. **When source and the DLL disagree, the DLL wins** (see "dev vs installed"
below) - so pin this install.

> **Re-verified against 2.15.2.0 (2026-06-05):** all 336 real MechJeb identifiers referenced across the eight
> sections were re-grepped against the installed 2.15.2.0 binary. Every absence is expected - either a dev-only
> member this PVG build correctly lacks (PSG ascent classes, `DesiredArgP`/`RelativeLAN`/`PitchStartHeight`/
> `FixedStagesFlag`, `MatchOrbit`/`OperationStationaryOrbit`, `FuelStats.ControllableMass`) or a documented
> correction (`TranslatronMode`->`TMode`, `OperationTransfer`->`OperationGeneric`, no `MechJebModuleSuicideBurn`,
> roll-hold coupled to heading-hold). **No spec changes required.**

## Sections

| # | File | Module(s) | Command topic(s) |
|---|---|---|---|
| 00 | `mechjeb-spec/00-smartass.md` | SmartASS (attitude) | `ksp/cmd/mj/smartass` |
| 01 | `mechjeb-spec/01-ascent.md` | Ascent autopilot | `ksp/cmd/mj/ascent` |
| 02 | `mechjeb-spec/02-maneuver-node.md` | Maneuver planner + node executor | `ksp/cmd/mj/node/create`, `.../execute` |
| 03 | `mechjeb-spec/03-landing-translatron.md` | Landing autopilot + Translatron | `ksp/cmd/mj/land`, `.../translatron` |
| 04 | `mechjeb-spec/04-docking.md` | Docking autopilot | `ksp/cmd/mj/dock` |
| 05 | `mechjeb-spec/05-rover-spaceplane.md` | Rover + Spaceplane/Aircraft | `ksp/cmd/mj/rover`, `.../spaceplane` |
| 06 | `mechjeb-spec/06-thrust-rcs-warp.md` | Thrust + RCS + Warp | `ksp/cmd/mj/thrust`, `.../rcs`, `.../warp` |
| 07 | `mechjeb-spec/07-readback.md` | VesselState + StageStats + landing prediction (PUBLISH) | `ksp/telemetry/mj/*` |
| 08a | `mechjeb-spec/08a-launch-to-plane.md` | Launch into target plane / rendezvous (compound, on 2.15.2.0) | `ksp/cmd/mj/ascent/launch_to_plane` |
| 08b | `mechjeb-spec/08b-match-orbit.md` | Match orbit via Rendezvous Autopilot (on 2.15.2.0) | `ksp/cmd/mj/rendezvous` |
| 08c | `mechjeb-spec/08c-stationary-orbit.md` | One-click synchronous/stationary orbit (on 2.15.2.0) | `ksp/cmd/mj/stationary_orbit` |
| 09 | `mechjeb-spec/09-stock-control.md` | **Stock** fly-by-wire + switches (NOT MechJeb; direct API) | `ksp/cmd/ctrl/*` |
| 10 | `mechjeb-spec/10-sim-mission-control.md` | **Mission-control sim** commands + the `ksp/event/*` tree (abort/FTS, countdown, switch-vessel, warp-to, scrub) | `ksp/cmd/sim/*`, `ksp/event/*` |
| — | `mechjeb-spec/_mission-control-sim-spike.md` | Background spike feeding section 10 | (read) |
| — | `mechjeb-spec/_telemetry-audit.md` | Audit of KSPBridge's existing telemetry vs glass-cockpit needs | (read) |

> **Section 08 (target capabilities)** delivers three things whose *dev-only member names* (`RelativeLAN`, `MatchOrbit`,
> `OperationStationaryOrbit`) don't exist in 2.15.2.0 - rebuilt as **bridge-side orchestration over members that DO
> exist in your binary**. All three are member-verified against the installed 2.15.2.0 DLL.

## Shared access path (use everywhere; cache at scene load)

```
Vessel v   -> FlightGlobals.ActiveVessel
core       -> walk v.parts -> PartModule type "MuMech.MechJebCore"  (or GetMasterMechJeb(v))
module     -> core.GetComputerModule<T>()  (generic via reflection)
             OR the typed Core.<X> accessors confirmed present: Core.Ascent, Core.AscentSettings,
             Core.Thrust, Core.Target, Core.Warp, Core.RCS, Core.Attitude, ...
```
Resolve+cache all Type/FieldInfo/MethodInfo/enum types once; any null => MechJeb absent => no-op (soft dependency).

## The THREE enable/apply patterns (this is the key cross-cutting finding)

Modules do **not** share one "engage" call. Handle all three:

- **(A) SmartASS only** - set `target` (+ params + force flags), then call **`Engage(true)`**. See 00.
- **(B) Users pool** - *most* autopilots (Ascent, Landing, Docking, Node Executor, Spaceplane/Aircraft,
  Rover, Thrust [always-on], RCS). Enable = `module.Users.Add(token)`, disable = `module.Users.Remove(token)`;
  `Enabled` is true iff the pool is non-empty. **Use ONE stable sentinel token per module** (the pool is
  identity-keyed). Many modules expose wrapper methods that take the token and manage the pool for you -
  **prefer those**: `LandAtPositionTarget(ctrl)` / `StopLanding()`, `ExecuteOneNode(ctrl)` / `ExecuteAllNodes(ctrl)` / `Abort()`,
  `Autoland(token)` / `AutopilotOff()`, ascent engage = `Core.Ascent.Users.Add(token)`.
- **(C) Property/mode** - Translatron is a shell over `Core.Thrust.Tmode` (enum `TMode`
  {OFF, KEEP_ORBITAL, KEEP_SURFACE, KEEP_VERTICAL, DIRECT}) + `TransSpdAct` (float) + `TransKillH` (bool).

## Reflection accessor conventions (corrected from the section research)

- **Editable numeric fields** (`EditableDouble` / `EditableDoubleMult` / `EditableInt` / `EditableAngle`):
  set the **`Val` property (capital V - `set_Val` confirmed in your DLL)**; fall back to the lowercase
  **`val` field** (also present). `EditableDoubleMult` applies a display multiplier (e.g. km<->m) - VERIFY
  raw-vs-display at runtime. For lat/lon (`EditableAngle`) prefer the method (`Core.Target.SetPositionTarget(mainBody, lat, lon)`)
  over poking the field.
- **Reading `MovingAverage`** (VesselState speeds etc.): read the **`Value` property (capital V - `get_Value`)**,
  NOT a `.value` field (lowercase doesn't exist). *(This refines 00's EditableDouble note and the read-back section.)*
- **Enums set by name**: `Enum.Parse(enumType, MQTT_STRING.ToUpperInvariant())`. **Trap:** the maneuver
  planner's `_currentTimeRef` is an **index into each operation's own allowed-array**, not the global
  `TimeReference` enum value - see 02.

## dev vs installed (why we grep the DLL)

Your Apr-2026 binary is a specific build, and it does NOT equal current `dev`:
- **Ascent** is split Base/Classic/**PVG** (no flat `MechJebModuleAscentAutopilot`; your build uses `PVG`, not dev's `PSG`).
- **Spaceplane/Aircraft** autopilots were **removed from `dev`** but are **present in your DLL** (sourced from `master`).
- Several dev-only fields are absent (listed per section). `smoothControl` (SmartASS) absent.
Rule: trust the DLL; pin the install; resolve remaining names at runtime.

## Consolidated VERIFY (resolve once at build via a runtime dump)

Write a throwaway debug addon that, in flight, logs:
- `Enum.GetNames` for: SmartASS `AttitudeReference` + `Vector6.Direction`; ascent `AscentType` (expect CLASSIC, PVG);
  thrust `TMode`; spaceplane `AutolandApproachState`; and each maneuver operation's allowed `TimeReference` array.
- A member dump of `MechJebModuleSmartASS`, `MechJebModuleAscentSettings`, `MechJebModuleThrustController`,
  `MechJebModuleLandingAutopilot`, `MechJebModuleDockingAutopilot`, the rover/spaceplane modules, and `VesselState`
  to lock exact field/method spellings against THIS binary.
Then delete it. Also confirm: `Core.<X>` accessors are properties with side-effecting setters; the UserPool
token type; StageStats async settle (read a tick after `RequestUpdate()`); TWR/accel computed bridge-side
(`StartTWR`/`MaxTWR` are methods taking `geeASL`).

## Status

Spec coverage = **complete** across SmartASS + 7 module groups + read-back. This is the full Phase-0
exposure surface; the build (command spine + per-module handlers) draws directly from these sections.
