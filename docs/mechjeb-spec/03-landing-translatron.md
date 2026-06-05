# Landing Autopilot + Translatron Exposure Spec (MechJeb2 via reflection)

Phase-0 deliverable for the MQTT -> KSPBridge -> reflect-into-MechJeb control route.
Every member below was confirmed present as a string in the **installed** binary at
`C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\GameData\MechJeb2\Plugins\MechJeb2.dll`
(Apr 2026 build, MechJebLib-era) and cross-checked against MechJeb2 `dev` source
(`MechJeb2/MechJebModuleLandingAutopilot.cs`, `MechJebModuleLandingGuidance.cs`,
`MechJebModuleTranslatron.cs`, `MechJebModuleThrustController.cs`).

> **Headline gotcha:** there is **no `TranslatronMode` enum**. The Translatron GUI is a thin
> front-end over the **thrust controller**: it sets `Core.Thrust.Tmode`
> (type `MechJebModuleThrustController.TMode`) and `Core.Thrust.TransSpdAct`. Drive your bridge
> against `MechJebModuleThrustController`, not against `MechJebModuleTranslatron` (which only owns
> the `trans_spd` editable, the abort/PANIC state machine, and the GUI).

## 0. Verification status (against your DLL)

| Member | Type | In your DLL |
|---|---|---|
| `MechJebModuleLandingAutopilot` | ComputerModule (`AutopilotModule`) | yes |
| `MechJebModuleLandingGuidance` | `DisplayModule` (GUI / target-setting) | yes |
| `MechJebModuleTranslatron` | `DisplayModule` (GUI shell) | yes |
| `MechJebModuleThrustController` | ComputerModule (owns Translatron modes) | yes |
| `MechJebModuleTargetController` | ComputerModule (`Core.Target`) | yes |
| **Landing — methods** | | |
| `LandAtPositionTarget(object controller)` | method (start, targeted) | yes |
| `LandUntargeted(object controller)` | method (start, untargeted) | yes |
| `StopLanding()` | method (stop) | yes |
| `SetTargetKSC(MechJebCore controller)` | method (target LandingSites[0]) | yes |
| `LandAtTarget` | bool (targeted-vs-not flag) | yes |
| `Enabled` | bool (module active; from base) | yes |
| `Status` / `CurrentStep` | readback (string / step obj) | yes |
| **Landing — options (all `[Persistent]`)** | | |
| `TouchdownSpeed` | `readonly EditableDouble` (default 0.5 m/s) | yes |
| `DeployGears` | bool (default true) | yes |
| `LimitGearsStage` | `readonly EditableInt` (default 0) | yes |
| `DeployChutes` | bool (default true) | yes |
| `LimitChutesStage` | `readonly EditableInt` (default 0) | yes |
| `RCSAdjustment` | bool (default true) | yes |
| **Target setting (via `Core.Target`)** | | |
| `SetPositionTarget(CelestialBody, lat, lon)` | method | yes |
| `PickPositionTargetOnMap()` | method (opens map picker) | yes |
| `PositionTargetExists` | bool | yes |
| `targetLatitude` / `targetLongitude` | `EditableAngle` | yes |
| **Translatron / Thrust** | | |
| `TMode` | nested enum on `MechJebModuleThrustController` | yes |
| `TMode.OFF` `KEEP_ORBITAL` `KEEP_SURFACE` `KEEP_VERTICAL` `DIRECT` | enum members | yes |
| `Tmode` | `TMode` property (`get_Tmode`/`set_Tmode` present) | yes |
| `TransSpdAct` | `float` (active target speed, m/s) | yes |
| `TransKillH` | bool (kill horizontal velocity) | yes |
| `trans_spd` | `EditableDouble` (GUI entry, on Translatron) | yes |
| `SetMode(TMode)` | method on Translatron (wraps Tmode set) | yes |
| `PanicSwitch()` / `AbortStage` | abort state machine (on Translatron) | yes |
| `ThrustOff()` / `attitudeDeactivate()` | thrust/attitude release | yes |
| `EditableDouble.Val` (prop) + `val` (field) | value holder | yes (both) |
| `KEEP_OBT` (as an enum member) | — | **NO — only a localization-key fragment; the real value is `KEEP_ORBITAL`** |

## 1. Reflection access path

Reuse the shared path from `00-smartass.md` §1. In addition:

```
MechJebCore core    -> (as in 00-smartass.md: part scan for "MuMech.MechJebCore",
                        or VesselExtensions.GetMasterMechJeb(v))
land  -> core.GetComputerModule<MechJebModuleLandingAutopilot>()
guide -> core.GetComputerModule<MechJebModuleLandingGuidance>()   (only if you want SetAndLandTargetKSC)
thrust-> core.GetComputerModule<MechJebModuleThrustController>()  (Translatron MODE lives here)
tgt   -> core.GetComputerModule<MechJebModuleTargetController>()  (== core.Target; lat/lon + SetPositionTarget)
nested-> TMode (MechJebModuleThrustController+TMode)              (reached via reflection)
```

The instance accessors `Core.Target`, `Core.Landing`, `Core.Thrust` are public properties on
`MechJebCore` (all confirmed in DLL). From a bridge you can either call those property getters or do
the `GetComputerModule<T>()` lookups directly — both resolve to the same singletons. Resolve and
**cache** all `Type`/`FieldInfo`/`MethodInfo`/`PropertyInfo`/enum types once at scene load; null on
any lookup => MechJeb absent => feature no-ops (soft dependency).

## 2. The command contract

### Landing

A landing module is "started" by calling **one of two methods**, each taking a `controller` object
(any reference — MechJeb uses it as a key in the module's `Users` set; pass your bridge instance or
the core). Options (`TouchdownSpeed`, `DeployGears`, ...) should be set **before** the start call.

- **Targeted:** set the position target (`Core.Target.SetPositionTarget(body, lat, lon)`), then
  `LandAtPositionTarget(controller)`. The GUI gates this on `PositionTargetExists && !LandedOrSplashed`.
- **Untargeted:** `LandUntargeted(controller)` — deorbits and lands "somewhere" beneath the craft.
- **Stop:** `StopLanding()` — clears `Users`, kills thrust, drops RCS, sets step to null. (The
  GUI's "Land somewhere" calls `StopLanding()` then `LandUntargeted()` — see `LandSomewhere()`.)

There is **no single bool toggle** to start landing; you must invoke the method. To detect running
state, read `land.Enabled`.

### Translatron

Translatron has no start/stop verb. You **set a mode** and a **target speed** on the thrust
controller and MechJeb's `Drive` loop applies it every physics tick:

1. Set `Core.Thrust.Tmode = TMode.<MODE>` (or call `Translatron.SetMode(mode)`, which also
   manages the `Thrust.Users` add/remove and re-stamps `TransSpdAct` from `trans_spd`).
2. Set the target speed: `Core.Thrust.TransSpdAct = <float m/s>` (the GUI copies this from the
   `trans_spd` EditableDouble when you press the "EXECUTE" button or hit +/-/0).
3. Optionally set `Core.Thrust.TransKillH = true` to also kill horizontal velocity.
4. To turn it off: `Tmode = TMode.OFF` (this is the disengage; it also removes the Translatron from
   `Thrust.Users` when set via `SetMode`).

`KEEP_VERTICAL` + `TransKillH` is the classic "hover and hold position" combo. `DIRECT` interprets
`TransSpdAct` as a **throttle percent** (0–100), not a speed.

## 3. MQTT command schema

Two topics. Modes map 1:1 to the enums (uppercase). Params are optional unless marked prereq.

### 3a. `ksp/cmd/mj/land`

```
topic: ksp/cmd/mj/land

{"action":"land_at_target","lat":-0.0972,"lon":-74.5577,"touchdown_speed":1.0}
{"action":"land_at_target","lat":-0.0972,"lon":-74.5577,
 "deploy_gears":true,"deploy_chutes":true,"rcs_adjust":true,"limit_gears_stage":0,"limit_chutes_stage":0}
{"action":"land_untargeted","touchdown_speed":0.5}
{"action":"stop"}
{"action":"pick_on_map"}        // opens MechJeb's map target picker (needs map view)
```

| `action` | Method called | Params consumed | Prereq |
|---|---|---|---|
| `land_at_target` | `SetPositionTarget` then `LandAtPositionTarget(ctl)` | `lat`,`lon` (+ all options below) | not landed/splashed |
| `land_untargeted` | `LandUntargeted(ctl)` | options below | not landed/splashed |
| `stop` | `StopLanding()` | — | — |
| `pick_on_map` | `Core.Target.PickPositionTargetOnMap()` | — | map view open |
| `set_ksc` | `MechJebModuleLandingGuidance.SetAndLandTargetKSC()` | — | KSC site in list |

Landing options (set on `MechJebModuleLandingAutopilot` before the start call):

| JSON key | MechJeb member | Type / units |
|---|---|---|
| `touchdown_speed` | `TouchdownSpeed` | EditableDouble, m/s (default 0.5) |
| `deploy_gears` | `DeployGears` | bool |
| `limit_gears_stage` | `LimitGearsStage` | EditableInt |
| `deploy_chutes` | `DeployChutes` | bool |
| `limit_chutes_stage` | `LimitChutesStage` | EditableInt |
| `rcs_adjust` | `RCSAdjustment` | bool |

`lat`/`lon` set `Core.Target.targetLatitude`/`targetLongitude` (both `EditableAngle`) via
`SetPositionTarget(MainBody, lat, lon)` — prefer the method call over poking the angles directly, as
it also flips `PositionTargetExists`.

### 3b. `ksp/cmd/mj/translatron`

```
topic: ksp/cmd/mj/translatron

{"mode":"keep_vertical","speed":0,"kill_h":true}     // hover & hold position
{"mode":"keep_surface","speed":50}                   // hold 50 m/s surface velocity
{"mode":"keep_orbital","speed":2200}                 // hold 2200 m/s orbital
{"mode":"direct","throttle":75}                      // DIRECT: speed field == throttle %
{"mode":"off"}
```

| MQTT `mode` | `TMode` enum | GUI label | Params consumed |
|---|---|---|---|
| `off` | `OFF` | OFF | — |
| `keep_orbital` | `KEEP_ORBITAL` | KEEP OBT | `speed` (m/s) |
| `keep_surface` | `KEEP_SURFACE` | KEEP SURF | `speed` (m/s) |
| `keep_vertical` | `KEEP_VERTICAL` | KEEP VERT | `speed` (m/s), `kill_h` |
| `direct` | `DIRECT` | (internal) | `throttle`/`speed` = 0–100 % |

`kill_h` maps to `Core.Thrust.TransKillH`. `speed`/`throttle` map to `Core.Thrust.TransSpdAct`
(`float`). The GUI only exposes OFF/KEEP_OBT/KEEP_SURF/KEEP_VERT as buttons; `DIRECT` is used
internally (PANIC burn-up) but the enum value and throttle semantics are usable from a bridge.

> The GUI `trans_texts` order is `{OFF, KEEP_OBT, KEEP_SURF, KEEP_VERT}` and the SelectionGrid casts
> the button index straight to `(TMode)` — so the **enum ordinals matter**: `OFF=0, KEEP_ORBITAL=1,
> KEEP_SURFACE=2, KEEP_VERTICAL=3, DIRECT=4`. Set by **name** (`Enum.Parse`), not by ordinal, to be
> safe across builds.

## 4. Reflection mechanics (gotchas)

1. **Translatron mode is on the thrust controller, not the Translatron.** Resolve
   `MechJebModuleThrustController` and its nested `TMode`. Set the `Tmode` **property**
   (`set_Tmode` exists) — do not write a backing field. Pattern:
   ```csharp
   _pTmode.SetValue(thrust, Enum.Parse(_tmodeEnum, mode.ToUpper()));   // e.g. "KEEP_VERTICAL"
   _fTransSpdAct.SetValue(thrust, (float)speed);                        // TransSpdAct is float
   _fTransKillH.SetValue(thrust, killH);                                // bool
   ```
   Setting `Tmode` via the property is enough for `Drive` to act; you do **not** have to call
   `SetMode`. If you prefer the Translatron's `SetMode(TMode)` method (it manages `Thrust.Users`
   bookkeeping and re-stamps `TransSpdAct` from `trans_spd`), invoke it on the Translatron instance
   — but then set `trans_spd.val` first, since `SetMode` reads `trans_spd`, not `TransSpdAct`.

2. **`EditableDouble` / `EditableInt`** — same as `00-smartass.md` §4.2. In this build the value
   holder exposes **both** a `Val` property and a public `val` field (both present in the DLL); set
   the `val` field for parity with the SmartASS spec, or use the `Val` property setter. Applies to
   `TouchdownSpeed`, `trans_spd`, `LimitGearsStage`, `LimitChutesStage`.
   ```csharp
   object ed = _fTouchdownSpeed.GetValue(land);
   _edValField.SetValue(ed, 1.0);          // EditableDouble.val
   ```
   Note `TouchdownSpeed`, `LimitGearsStage`, `LimitChutesStage` are declared `readonly` in source —
   that only forbids reassigning the *reference*; mutating `.val` on the existing instance is fine
   (that is exactly how the GUI edits them).

3. **`targetLatitude` / `targetLongitude` are `EditableAngle`, not `EditableDouble`.** Don't poke
   them; call `SetPositionTarget(body, double lat, double lon)` which accepts plain doubles and sets
   `PositionTargetExists`. `body` should be `Core.vessel.mainBody` / `MainBody`.

4. **Start methods need a `controller` arg.** `LandAtPositionTarget`/`LandUntargeted` take one
   `object`; pass any stable reference (your bridge module or the core). It is stored in the
   autopilot's `Users` set and used for enable/disable refcounting — reuse the *same* object for
   start and you won't leak users.

5. **Apply timing / thread.** All of these mutate live flight state — do them on the main thread
   (Unity tick), same constraint as SmartASS. The landing/translatron loops apply continuously in
   `Drive`, so you set fields once and MechJeb keeps acting until you stop/OFF.

### C# sketch (Translatron)

```csharp
void ApplyTranslatron(object thrust, JObject cmd)
{
    string mode = cmd["mode"].ToString().ToUpperInvariant();         // "KEEP_VERTICAL", "OFF"...
    _pTmode.SetValue(thrust, Enum.Parse(_tmodeEnum, mode));          // gotcha #1 (property)

    if (cmd["speed"]    != null) _fTransSpdAct.SetValue(thrust, (float)(double)cmd["speed"]);
    if (cmd["throttle"] != null) _fTransSpdAct.SetValue(thrust, (float)(double)cmd["throttle"]); // DIRECT
    if (cmd["kill_h"]   != null) _fTransKillH.SetValue(thrust, (bool)cmd["kill_h"]);
}
```

### C# sketch (Landing)

```csharp
void ApplyLand(object land, object tgt, MechJebCore core, JObject cmd)
{
    string action = cmd["action"].ToString();

    if (cmd["touchdown_speed"]    != null) SetEditable(land, _fTouchdownSpeed, (double)cmd["touchdown_speed"]);
    if (cmd["deploy_gears"]       != null) _fDeployGears.SetValue(land, (bool)cmd["deploy_gears"]);
    if (cmd["deploy_chutes"]      != null) _fDeployChutes.SetValue(land, (bool)cmd["deploy_chutes"]);
    if (cmd["rcs_adjust"]         != null) _fRCSAdjustment.SetValue(land, (bool)cmd["rcs_adjust"]);
    if (cmd["limit_gears_stage"]  != null) SetEditable(land, _fLimitGearsStage, (double)cmd["limit_gears_stage"]);
    if (cmd["limit_chutes_stage"] != null) SetEditable(land, _fLimitChutesStage,(double)cmd["limit_chutes_stage"]);

    switch (action)
    {
        case "land_at_target":
            object body = _pMainBody.GetValue(core);                  // core.vessel.mainBody / MainBody
            _mSetPositionTarget.Invoke(tgt, new[] { body, (object)(double)cmd["lat"], (object)(double)cmd["lon"] });
            _mLandAtPositionTarget.Invoke(land, new[] { (object)core });   // controller = core (stable)
            break;
        case "land_untargeted":
            _mLandUntargeted.Invoke(land, new[] { (object)core });
            break;
        case "pick_on_map":
            _mPickPositionTargetOnMap.Invoke(tgt, null);
            break;
        case "stop":
            _mStopLanding.Invoke(land, null);
            break;
    }
}
```

## 5. Read-back (optional telemetry)

On the main-thread tick publish:

- `ksp/telemetry/mj/land` — `land.Enabled` (bool), `land.Status` (string), current step name
  (`land.CurrentStep?.GetType().Name`), `Core.Target.PositionTargetExists`, `targetLatitude.Val` /
  `targetLongitude.Val`, and the option flags.
- `ksp/telemetry/mj/translatron` — `Core.Thrust.Tmode` (enum -> name), `Core.Thrust.TransSpdAct`,
  `Core.Thrust.TransKillH`. (Optionally the Translatron's `abort` `AbortStage` if you expose PANIC.)

## 6. Remaining VERIFY (resolve during build)

- **`Tmode` setter side-effects:** confirm at runtime that writing the `Tmode` property alone (not
  via `Translatron.SetMode`) is sufficient for `Drive` to engage. Source says yes (`Drive` reads
  `Tmode` each tick), but `SetMode` additionally manages `Thrust.Users` add/remove — if your bridge
  never adds itself to `Thrust.Users`, verify the controller still drives. If not, call `SetMode`
  on the Translatron instance instead (and set `trans_spd.val` first).
- **`controller` identity:** confirm reusing one cached `object` for start + `StopLanding` cleanly
  refcounts `Users` (no leaked user keeping the module enabled). `StopLanding()` does `Users.Clear()`
  so a hard stop is safe regardless.
- **`EditableDouble` value member:** both `Val` (property) and `val` (field) are present in this DLL.
  Pick one and keep the `SetEditable` helper property-then-field tolerant for future builds (same
  note as `00-smartass.md` §6).
- **`MainBody` accessor:** confirm the exact property used to get the `CelestialBody` for
  `SetPositionTarget` (module base exposes `MainBody`; `Core.vessel.mainBody` also works). Dump the
  property name at runtime if the reflection lookup is null.
- **PANIC / abort exposure:** `PanicSwitch()` + the `AbortStage` state machine are present but not
  yet mapped to MQTT; decide whether the bridge should expose the emergency auto-land sequence.
