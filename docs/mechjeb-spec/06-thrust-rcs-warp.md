# Thrust / RCS / Warp Exposure Spec (MechJeb2 via reflection)

Phase-0 deliverable for the MQTT -> KSPBridge -> reflect-into-MechJeb control route.
Covers three modules: **`MechJebModuleThrustController`** (throttle limiters), the
**RCS pair** (`MechJebModuleRCSController` + `MechJebModuleRCSBalancer`), and the
**warp pair** (`MechJebModuleWarpController` + `MechJebModuleWarpHelper`).

Every member below was confirmed present as a string in the **installed** binary at
`C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\GameData\MechJeb2\Plugins\MechJeb2.dll`
(Apr 2026 build, MechJebLib-era) via `grep -aqF`, and cross-checked against MechJeb2 `dev`
source. The shared reflection access path (ActiveVessel -> MechJebCore -> `GetComputerModule<T>`,
cache all `Type`/`FieldInfo`/`MethodInfo` once at scene load, no-op if null) is defined in
`00-smartass.md` section 1 and is **not** repeated here - reuse it verbatim.

## 0. Verification status (against your DLL)

| Member | Owner | Type | In your DLL |
|---|---|---|---|
| `MechJebModuleThrustController` | - | ComputerModule | yes |
| `MechJebModuleRCSController` | - | ComputerModule | yes |
| `MechJebModuleRCSBalancer` | - | ComputerModule | yes |
| `MechJebModuleWarpController` | - | ComputerModule | yes |
| `MechJebModuleWarpHelper` | - | DisplayModule | yes |
| **Thrust** | | | |
| `LimitToTerminalVelocity` | Thrust | bool | yes |
| `LimitToPreventOverheats` | Thrust | bool | yes |
| `LimitToPreventFlameout` | Thrust | bool | yes |
| `FlameoutSafetyPct` | Thrust | `EditableDouble` (%) | yes |
| `LimitAcceleration` | Thrust | bool | yes |
| `MaxAcceleration` | Thrust | `EditableDouble` (m/s2) | yes |
| `LimitThrottle` | Thrust | bool | yes |
| `MaxThrottle` | Thrust | `EditableDoubleMult` (x0.01) | yes |
| `LimiterMinThrottle` | Thrust | bool | yes |
| `MinThrottle` | Thrust | `EditableDoubleMult` (x0.01) | yes |
| `LimitToPreventOverheats`/`MaxDynamicPressure` (dyn-press limiter) | Thrust | bool / `EditableDouble` | yes |
| `DifferentialThrottle` | Thrust | bool | yes |
| `SmoothThrottle` | Thrust | bool | yes |
| `ThrottleSmoothingTime` | Thrust | double | yes |
| `ElectricThrottle` | Thrust | bool | yes |
| `ElectricThrottleLo` / `ElectricThrottleHi` | Thrust | `EditableDoubleMult` | yes |
| `TargetThrottle` | Thrust | float (read-back) | yes |
| `RequestActiveThrottle(float,bool,bool)` | Thrust | method | yes |
| `ThrustForDV(double,double)` | Thrust | method | yes |
| `ThrustOff()` | Thrust | method | yes |
| `ThrottleLimit` / `ThrottleFixedLimit` | Thrust | float (read-back) | yes |
| **RCS** | | | |
| `rcsThrottle` | RCSController | bool | yes |
| `rcsForRotation` | RCSController | bool | yes |
| `rcsManualPID` | RCSController | bool | yes |
| `Tf` | RCSController | `EditableDouble` (PID time const) | yes |
| `rcsDeactivate()` | RCSController | method | yes |
| `setPIDParameters()` | RCSController | method | yes |
| `SetTargetWorldVelocity` / `SetTargetRelative` | RCSController | method | yes |
| `smartTranslation` | RCSBalancer | bool | yes |
| `overdrive` | RCSBalancer | `EditableDoubleMult` | yes |
| `overdriveScale` | RCSBalancer | `EditableDouble` | yes |
| `tuningParamFactorTorque` / `...Translate` / `...Waste` | RCSBalancer | `EditableDouble` | yes |
| `UpdateTuningParameters()` | RCSBalancer | method | yes |
| `ResetThrusterForces()` | RCSBalancer | method | yes |
| `GetThrottles(...)` | RCSBalancer | method | yes |
| **Warp** | | | |
| `WarpToUT(double UT, double maxRate=-1)` | WarpController | method | yes |
| `WarpRegularAtRate(float,bool,bool)` | WarpController | method | yes |
| `WarpPhysicsAtRate(float,bool,bool)` | WarpController | method | yes |
| `MinimumWarp(bool instant=false)` | WarpController | method (cancel) | yes |
| `warpToUT` | WarpController | double get-only (read-back) | yes |
| `WarpPaused` | WarpController | bool get-only | yes |
| `activateSASOnWarp` | WarpController | bool | yes |
| `useQuickWarp` | WarpController | bool | yes |
| `WarpTarget` (nested enum) | WarpHelper | enum | yes |
| `warpTarget` | WarpHelper | `WarpTarget` field | yes |
| `leadTime` | WarpHelper | `EditableTime` | yes |
| `phaseAngle` | WarpHelper | `EditableDouble` | yes |
| `warping` | WarpHelper | bool (read-back) | yes |
| `Core.Warp` accessor (`get_Warp`) | MechJebCore | property | yes |
| `EditableDouble` / `EditableDoubleMult` / `EditableTime` + `val` | - | value holders | yes |
| `Users` / `enabled` (module on/off) | ComputerModule | - | yes |
| `trans_kill_h` (legacy kill-on-shutoff field) | Thrust | - | **NO - absent, do not use** |

## 1. Reflection access path

Same as `00-smartass.md` section 1. Resolve once and cache:

```
core  -> MechJebCore on ActiveVessel  (part scan or VesselExtensions.GetMasterMechJeb)
thrust-> core.GetComputerModule<MechJebModuleThrustController>()
rcs   -> core.GetComputerModule<MechJebModuleRCSController>()
rcsBal-> core.GetComputerModule<MechJebModuleRCSBalancer>()
warp  -> core.GetComputerModule<MechJebModuleWarpController>()   (also reachable as core.Warp)
warpH -> core.GetComputerModule<MechJebModuleWarpHelper>()
```

`Core.Warp` (DLL `get_Warp`) is a direct convenience accessor for the warp controller - either reach
works; `GetComputerModule<T>` keeps all four modules on one code path.

## 2. The command contract

These modules differ from SmartASS - **there is no single `Engage()`**. The contract per family:

- **Thrust** - the controller is always running (it `Users.Add(this)` at start and drives
  `s.mainThrottle` every `Drive`). You do **not** enable/disable it; you flip the limiter bool
  fields and set their `EditableDouble`/`EditableDoubleMult` `.val`. The effect is immediate on the
  next physics tick - no apply call. `ThrustOff()` / `RequestActiveThrottle()` / `ThrustForDV()` are
  imperative one-shots.
- **RCS** - a ComputerModule with the standard `Users`/`enabled` lifecycle. To turn the
  balancer/controller on, add a user (or set `enabled = true`); `rcsDeactivate()` -> `Users.Clear()`
  releases it. The tuning bools (`rcsThrottle`, `rcsForRotation`, `smartTranslation`) take effect
  live while enabled. After changing PID inputs (`Tf`/`rcsManualPID`) call `setPIDParameters()`;
  after changing balancer tuning factors call `UpdateTuningParameters()`.
- **Warp** - purely imperative. Call `WarpToUT(UT)` (the workhorse), `WarpRegularAtRate` /
  `WarpPhysicsAtRate` for a fixed rate, and `MinimumWarp()` to cancel. No enable step. The
  `WarpHelper` is the GUI convenience layer that computes a target UT (peri/apo/node/SoI/time) and
  forwards to `Core.Warp.WarpToUT` - for the bridge, compute the UT yourself and call
  `WarpToUT` directly (see warp section).

## 3. MQTT command schema

Three topics. `op`/`mode` switch + params.

### 3a. `ksp/cmd/mj/thrust`

```
topic: ksp/cmd/mj/thrust

{"limit_acceleration": true, "max_acceleration": 20}
{"limit_throttle": true, "max_throttle": 0.85}
{"limiter_min_throttle": true, "min_throttle": 0.05}
{"limit_to_terminal_velocity": true}
{"limit_dynamic_pressure": true, "max_dynamic_pressure": 20000}
{"limit_overheats": true}
{"limit_flameout": true, "flameout_safety_pct": 5}
{"smooth_throttle": true, "smoothing_time": 1.0}
{"differential_throttle": true}
{"electric_throttle": true, "electric_lo": 0.05, "electric_hi": 0.15}
{"op": "set_throttle", "throttle": 0.5}        // -> RequestActiveThrottle(0.5f)
{"op": "thrust_for_dv", "dv": 100, "time_constant": 5}
{"op": "off"}                                   // -> ThrustOff()
```

Any subset of bool/value keys can appear in one message; each maps to one field. Boolean keys flip
the limiter; the paired value key sets the limiter's threshold. Omit a value key to leave the
threshold unchanged.

### 3b. `ksp/cmd/mj/rcs`

```
topic: ksp/cmd/mj/rcs

{"enabled": true}                               // add user / enable controller
{"enabled": false}                              // rcsDeactivate() -> Users.Clear()
{"rcs_throttle": true}                          // use RCS to augment throttle
{"rcs_for_rotation": true}                      // use RCS for rotation
{"manual_pid": true, "tf": 1.0}                 // then setPIDParameters()
{"smart_translation": true, "overdrive": 1.0}   // balancer; then UpdateTuningParameters()
{"op": "reset_forces"}                          // ResetThrusterForces()
```

### 3c. `ksp/cmd/mj/warp`

```
topic: ksp/cmd/mj/warp

{"op": "warp_to_ut", "ut": 1234567.0}
{"op": "warp_to_ut", "ut": 1234567.0, "max_rate": 1000}
{"op": "regular", "rate": 1000}                 // WarpRegularAtRate
{"op": "physics", "rate": 2}                    // WarpPhysicsAtRate (cap 2x in WarpToUT path)
{"op": "to_node"}                               // compute node UT, then WarpToUT
{"op": "to_periapsis", "lead": 0}
{"op": "to_apoapsis", "lead": 0}
{"op": "to_soi", "lead": 0}
{"op": "to_time", "ut": 1234567.0, "lead": 60}  // warp to (ut - lead)
{"op": "cancel"}                                // MinimumWarp(true)
{"quick_warp": true, "sas_on_warp": true}       // sticky toggles
```

The `to_*` ops are conveniences the bridge computes (the WarpHelper does the same math in-game). All
ultimately call `WarpToUT`. See param table for the source of each target UT.

## 4. Parameter -> field table

### Thrust (`MechJebModuleThrustController`)

| JSON key | MechJeb member | Type / units | Notes |
|---|---|---|---|
| `limit_to_terminal_velocity` | `LimitToTerminalVelocity` | bool | no paired value (terminal vel is computed) |
| `limit_overheats` | `LimitToPreventOverheats` | bool | - |
| `limit_flameout` | `LimitToPreventFlameout` | bool | - |
| `flameout_safety_pct` | `FlameoutSafetyPct` | `EditableDouble` (%) | `.val` |
| `limit_acceleration` | `LimitAcceleration` | bool | - |
| `max_acceleration` | `MaxAcceleration` | `EditableDouble` (m/s2) | `.val` |
| `limit_throttle` | `LimitThrottle` | bool | - |
| `max_throttle` | `MaxThrottle` | `EditableDoubleMult` (0..1, mult 0.01) | `.val`; pass fraction, see gotcha #2 |
| `limiter_min_throttle` | `LimiterMinThrottle` | bool | - |
| `min_throttle` | `MinThrottle` | `EditableDoubleMult` (0..1) | `.val` |
| `limit_dynamic_pressure` | `LimitToPreventOverheats`(dyn) -> see note | bool | dyn-press limiter is `LimitMode.DYNAMIC_PRESSURE`; the bool name in source is the overheat/dynpress group - **VERIFY exact toggle field** |
| `max_dynamic_pressure` | `MaxDynamicPressure` | `EditableDouble` (Pa) | `.val`, default 20000 |
| `differential_throttle` | `DifferentialThrottle` | bool | balances thrust across engines |
| `smooth_throttle` | `SmoothThrottle` | bool | - |
| `smoothing_time` | `ThrottleSmoothingTime` | double (plain) | direct set, not Editable |
| `electric_throttle` | `ElectricThrottle` | bool | - |
| `electric_lo` | `ElectricThrottleLo` | `EditableDoubleMult` (0..1) | `.val` |
| `electric_hi` | `ElectricThrottleHi` | `EditableDoubleMult` (0..1) | `.val` |

Imperative ops: `RequestActiveThrottle(float target, bool enforceMinimum=true, bool allowZero=false)`,
`ThrustForDV(double dV, double timeConstant)`, `ThrustOff()`. Read-back floats: `TargetThrottle`,
`ThrottleLimit`, `ThrottleFixedLimit`.

### RCS (`MechJebModuleRCSController` + `MechJebModuleRCSBalancer`)

| JSON key | MechJeb member | Owner | Type | Notes |
|---|---|---|---|---|
| `enabled` | `enabled` / `Users` | RCSController | bool / user-list | true = add user; false = `rcsDeactivate()` (`Users.Clear()`) |
| `rcs_throttle` | `rcsThrottle` | RCSController | bool (default true) | RCS augments main throttle |
| `rcs_for_rotation` | `rcsForRotation` | RCSController | bool (default true) | RCS used for rotation |
| `manual_pid` | `rcsManualPID` | RCSController | bool | enables manual PID inputs |
| `tf` | `Tf` | RCSController | `EditableDouble` | PID time constant; call `setPIDParameters()` after |
| `smart_translation` | `smartTranslation` | RCSBalancer | bool | turns on the balancer solver in `Drive` |
| `overdrive` | `overdrive` | RCSBalancer | `EditableDoubleMult` (0..1) | `.val` |
| `overdrive_scale` | `overdriveScale` | RCSBalancer | `EditableDouble` | `.val` |
| `tune_torque` | `tuningParamFactorTorque` | RCSBalancer | `EditableDouble` | `.val`; call `UpdateTuningParameters()` after |
| `tune_translate` | `tuningParamFactorTranslate` | RCSBalancer | `EditableDouble` | `.val`; `UpdateTuningParameters()` |
| `tune_waste` | `tuningParamFactorWaste` | RCSBalancer | `EditableDouble` | `.val`; `UpdateTuningParameters()` |

> There is **no `tolerance` field** on either RCS module in this build. The balancer's tuning
> surface is `overdrive` + the three `tuningParamFactor*` `EditableDouble`s, applied via
> `UpdateTuningParameters()`. If a "tolerance" knob is wanted, map it onto `overdrive` or
> `tuningParamFactorTranslate` and note the substitution. Imperative ops:
> `ResetThrusterForces()`, `GetThrottles(Vector3 dir, out double[], out List<...>)`,
> `SetTargetWorldVelocity(Vector3d)`, `SetTargetRelative(Vector3d)`.

### Warp (`MechJebModuleWarpController` + `MechJebModuleWarpHelper`)

| JSON `op` / key | MechJeb member | Type | Notes |
|---|---|---|---|
| `warp_to_ut` | `WarpToUT(double UT, double maxRate=-1)` | method | the workhorse; `max_rate` -> 2nd arg |
| `regular` | `WarpRegularAtRate(float maxRate, bool incInst=false, bool decInst=true)` | method | on-rails rate cap |
| `physics` | `WarpPhysicsAtRate(float maxRate, bool incInst=false, bool decInst=true)` | method | physics warp (game caps 4x; WarpToUT caps physics to 2x) |
| `cancel` | `MinimumWarp(bool instant=false)` | method | drops to 1x; also returns bool. Sets `warpToUT=0` |
| `to_node` | compute node UT -> `WarpToUT` | bridge math | next maneuver node's UT (`vessel.patchedConicSolver.maneuverNodes[0].UT`) |
| `to_periapsis` | compute `orbit.timeToPe`+now -> `WarpToUT` | bridge math | `WarpTarget.Periapsis` equivalent |
| `to_apoapsis` | `orbit.timeToAp`+now -> `WarpToUT` | bridge math | `WarpTarget.Apoapsis` |
| `to_soi` | `orbit.EndUT` (SoI transition) -> `WarpToUT` | bridge math | `WarpTarget.SoI` |
| `to_time` | `WarpToUT(ut - lead)` | method | `WarpTarget.Time` + `leadTime` |
| `lead` | `leadTime` | `EditableTime` | seconds subtracted from target UT |
| `quick_warp` | `useQuickWarp` | bool | instant rate steps |
| `sas_on_warp` | `activateSASOnWarp` | bool (default true) | re-enable SAS when warp ends |
| `warpToUT` (read) | `warpToUT` | double get-only | active warp target, 0 if none |
| `warping` (read) | `warping` | bool | WarpHelper active flag |
| `WarpPaused` (read) | `WarpPaused` | bool get-only | - |

`WarpToUT` internally decides regular-vs-physics and rate, so for "warp to X" the only thing the
bridge must supply is the absolute UT. The `WarpHelper.WarpTarget` enum
(`Periapsis, Apoapsis, Node, SoI, Time, PhaseAngleT, HoverslamBurn, AtmosphericEntry`) documents the
full set of in-game targets; the bridge reimplements the common ones as `to_*` ops above and forwards
to `WarpToUT`. You can also drive the helper directly by setting `warpTarget` + `leadTime` and
enabling the module, but computing the UT yourself is simpler and avoids the GUI lifecycle.

## 5. Reflection mechanics (the gotchas)

1. **No `Engage` here.** Unlike SmartASS, thrust limiters apply on the next `Drive` with no apply
   call - just set the bool + value field. RCS toggles apply live while the module is enabled. Warp
   is fully imperative (invoke the method).

2. **`EditableDoubleMult` carries a multiplier.** `MaxThrottle`/`MinThrottle`/`ElectricThrottle*`/
   `overdrive` are `EditableDoubleMult` constructed as `new EditableDoubleMult(1, 0.01)` etc. The
   stored `.val` is the **raw** value the GUI shows divided/multiplied by the mult (the GUI shows a
   percent, `.val` holds the fraction 0..1). Setting `.val = 0.85` => 85% throttle cap. Confirm by
   reading back `(double)field` after a known GUI value. Plain `EditableDouble` (`MaxAcceleration`,
   `FlameoutSafetyPct`, `MaxDynamicPressure`, `Tf`, the `tuningParamFactor*`) has no mult - set `.val`
   to the literal value. `ThrottleSmoothingTime` is a **plain `double`** (set directly, no `.val`).

3. **`val` is a public field, not a property** (same as `00-smartass.md`): get the Editable instance
   from the module field, then set its `val` field. Helper `SetEditable(module, field, v)` from the
   SmartASS spec works for all three Editable variants here.

4. **Module enable for RCS** uses the `Users`/`enabled` ComputerModule lifecycle, not a method call
   to "start". To enable: reflect `enabled` setter to true (or call the protected user-add path via a
   sentinel). To disable cleanly: invoke `rcsDeactivate()` which does `Users.Clear()`. The thrust
   controller is **always enabled** (it adds itself as a user at `OnStart`) - never disable it; use
   `ThrustOff()` to zero throttle instead.

5. **After PID/tuning changes, call the recompute method.** RCS PID inputs (`Tf`, `rcsManualPID`)
   need `setPIDParameters()`; balancer factors (`tuningParamFactor*`, `overdrive`) need
   `UpdateTuningParameters()`. Setting the field without the recompute leaves the live solver on stale
   coefficients.

6. **Warp reach.** `Core.Warp` (DLL `get_Warp`) is the property accessor; equivalent to
   `GetComputerModule<MechJebModuleWarpController>()`. `MinimumWarp` is the cancel verb (it sets
   `warpToUT = 0` and steps the game warp to minimum). `WarpToUT`'s second arg `maxRate` defaults to
   -1 (uncapped/auto).

## 6. Read-back (optional telemetry)

On the main-thread tick publish to `ksp/telemetry/mj/{thrust,rcs,warp}`:
- thrust: `TargetThrottle`, `ThrottleLimit`, active limiter (the `Limiter` `LimitMode` enum name),
  and the limiter bools.
- rcs: `enabled`, `smartTranslation`, `rcsForRotation`, `rcsThrottle`.
- warp: `warpToUT` (0 = idle), `WarpPaused`, helper `warping`.

## 7. Remaining VERIFY (resolve during build)

- **Dynamic-pressure limiter toggle field name.** Source exposes `MaxDynamicPressure`
  (`EditableDouble`) + the `LimitMode.DYNAMIC_PRESSURE` enum, but the paired *bool* in this build is
  grouped under the overheat/dyn-press limiter UI. Confirm the exact bool field that arms the dynamic
  pressure cap (dump the controller's public bool fields at runtime). `LimitToPreventOverheats`,
  `LimitToPreventFlameout`, `LimitAcceleration`, `LimitThrottle`, `LimiterMinThrottle`,
  `LimitToTerminalVelocity` are all confirmed present.
- **`EditableDoubleMult` value convention** - verify whether `.val` for `MaxThrottle` holds the
  fraction (0..1) or the GUI percent (0..100); set a known cap in-game and read back.
- **RCS enable via reflection** - confirm the cleanest way to flip the module on
  (`enabled` property setter vs. an Add-user sentinel) without the GUI; `rcsDeactivate()` is the
  confirmed off path.
- **No `tolerance` field exists** on the RCS modules in this build (confirmed absent in source) -
  decide which tuning field the bridge's "tolerance" knob maps onto (`overdrive` /
  `tuningParamFactorTranslate`) if that control is wanted.
- **`trans_kill_h`** (a legacy kill-throttle-on-engine-shutoff field) is **absent in your DLL** - do
  not reference it.
- Whether to reach the warp controller via `Core.Warp` or `GetComputerModule<T>` (both present;
  pick one and cache).
