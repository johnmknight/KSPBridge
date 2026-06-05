# SmartASS Exposure Spec (MechJeb2 via reflection)

Phase-0 deliverable for the MQTT -> KSPBridge -> reflect-into-MechJeb control route.
Every member below was confirmed present as a string in the **installed** binary at
`C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\GameData\MechJeb2\Plugins\MechJeb2.dll`
(Apr 2026 build, MechJebLib-era). Member names also cross-checked against MechJeb2 `dev` source
(`MechJeb2/MechJebModuleSmartASS.cs`) and KRPC.MechJeb's public API.

## 0. Verification status (against your DLL)

| Member | Type | In your DLL |
|---|---|---|
| `MechJebModuleSmartASS` | ComputerModule | yes |
| `MechJebCore` / `GetComputerModule` / `GetMasterMechJeb` | core + accessors | yes |
| `target` | nested enum `Target` | yes |
| `Engage(bool resetPID = true)` | method (the "apply" call) | yes |
| `srfHdg` `srfPit` `srfRol` | `EditableDouble` (deg) | yes |
| `srfVelYaw` `srfVelPit` `srfVelRol` | `EditableDouble` (deg) | yes |
| `rol` | readonly `EditableDouble` (deg) | yes |
| `advReference` | `AttitudeReference` enum | yes |
| `advDirection` | `Vector6.Direction` enum | yes |
| `forcePitch` `forceYaw` `forceRol` | bool | yes |
| `autoDisableSmartASS` | bool | yes |
| `EditableDouble` + `val` | value holder (field; no `set_val`) | yes |
| `smoothControl` | bool | **NO - absent in your build, do not use** |

## 1. Reflection access path

```
Vessel v        -> FlightGlobals.ActiveVessel
MechJebCore core-> walk v.parts -> PartModule whose type FullName == "MuMech.MechJebCore"
                   (or reflect the VesselExtensions.GetMasterMechJeb(v) static method)
SmartASS sass   -> core.GetComputerModule<MechJebModuleSmartASS>()   (generic, via reflection)
nested types    -> Target (MechJebModuleSmartASS+Target),
                   AttitudeReference, Vector6+Direction  (all reached via reflection)
```

Resolve and **cache** all of `Type`/`FieldInfo`/`MethodInfo`/enum types once at scene load. If any
lookup returns null (MechJeb absent), the whole feature no-ops = soft dependency.

## 2. The command contract

For every command: set `target` (+ the params that mode needs, + force flags), then call
**`Engage(true)`**. `Engage` reads `target` and applies it through `Core.Attitude`. `OFF` releases;
`KILLROT` holds current attitude. Target-relative modes silently do nothing without a selected
target; `NODE` needs a maneuver node.

## 3. MQTT command schema

One topic, `mode` switch + optional params. Mode strings map 1:1 to the `Target` enum (uppercase).

```
topic: ksp/cmd/mj/smartass

{"mode":"prograde"}
{"mode":"surface","heading":90,"pitch":80,"roll":0}
{"mode":"surface","heading":90,"pitch":80,"force_roll":false}
{"mode":"advanced","reference":"ORBIT","direction":"FORWARD"}
{"mode":"off"}
```

### Mode table (22 `Target` enum values)

| MQTT `mode` | `Target` enum | GUI | Params consumed | Prereq |
|---|---|---|---|---|
| `off` | OFF | OFF | - | - |
| `kill_rot` | KILLROT | KILL ROT | - | - |
| `node` | NODE | NODE | - | maneuver node exists |
| `prograde` | PROGRADE | PRO GRAD | `roll`* | - |
| `retrograde` | RETROGRADE | RETR GRAD | `roll`* | - |
| `normal_plus` | NORMAL_PLUS | NML+ | `roll`* | - |
| `normal_minus` | NORMAL_MINUS | NML- | `roll`* | - |
| `radial_plus` | RADIAL_PLUS | RAD+ | `roll`* | - |
| `radial_minus` | RADIAL_MINUS | RAD- | `roll`* | - |
| `target_plus` | TARGET_PLUS | TGT+ | `roll`* | target selected |
| `target_minus` | TARGET_MINUS | TGT- | `roll`* | target selected |
| `relative_plus` | RELATIVE_PLUS | RVEL+ | `roll`* | target selected |
| `relative_minus` | RELATIVE_MINUS | RVEL- | `roll`* | target selected |
| `parallel_plus` | PARALLEL_PLUS | PAR+ | `roll`* | target selected |
| `parallel_minus` | PARALLEL_MINUS | PAR- | `roll`* | target selected |
| `surface` | SURFACE | SURF | `heading`,`pitch`,`roll` + force flags | - |
| `surface_prograde` | SURFACE_PROGRADE | SVEL+ | `vel_yaw`,`vel_pitch`,`vel_roll` | - |
| `surface_retrograde` | SURFACE_RETROGRADE | SVEL- | `vel_yaw`,`vel_pitch`,`vel_roll` | - |
| `horizontal_plus` | HORIZONTAL_PLUS | HVEL+ | `vel_*` | - |
| `horizontal_minus` | HORIZONTAL_MINUS | HVEL- | `vel_*` | - |
| `advanced` | ADVANCED | ADV | `reference`,`direction` | - |
| `automatic` | AUTO | AUTO | - | - |

\* `roll` only takes effect when `force_roll:true` (sets the `rol` field). The GUI "UP" button is not
a separate mode - it is `surface` with `pitch=90`.

### Parameter reference

| JSON key | MechJeb field | Type / units | Applies to |
|---|---|---|---|
| `heading` | `srfHdg` | deg, 0=N 90=E | surface |
| `pitch` | `srfPit` | deg, 0=horizon 90=up (neg ok) | surface |
| `roll` | `srfRol` (surface) / `rol` (other modes) | deg, 0=top up | surface; others when force_roll |
| `vel_yaw` | `srfVelYaw` | deg | surface-velocity modes |
| `vel_pitch` | `srfVelPit` | deg | surface-velocity modes |
| `vel_roll` | `srfVelRol` | deg | surface-velocity modes |
| `reference` | `advReference` | `AttitudeReference` enum | advanced |
| `direction` | `advDirection` | `Vector6.Direction` enum | advanced |
| `force_pitch` | `forcePitch` | bool (default true) | all |
| `force_yaw` | `forceYaw` | bool (default true) | all |
| `force_roll` | `forceRol` | bool (default false) | all |

`AttitudeReference` values (confirm exact set against your DLL in build): INERTIAL, ORBIT,
ORBIT_HORIZONTAL, SURFACE_NORTH, SURFACE_VELOCITY, TARGET, RELATIVE_VELOCITY, TARGET_ORIENTATION,
MANEUVER_NODE, SUN (field default = SUN).
`Vector6.Direction` values: FORWARD, BACK, UP, DOWN, LEFT, RIGHT (field default = DOWN).

## 4. Reflection mechanics (the three gotchas)

1. **Enum set** - `target` is the nested `Target` enum; build the value from the MQTT string:
   `targetField.SetValue(sass, Enum.Parse(targetEnumType, mode.ToUpper()));`
   Same pattern for `advReference` / `advDirection`.
2. **`EditableDouble`** - `srfHdg` etc. are `EditableDouble`, not `double`. There's no `set_val`
   accessor, so `val` is a public field on the EditableDouble instance: get the EditableDouble
   object from the field, then set its `val` field to the `double`.
3. **Apply** - after setting fields, invoke `Engage` (resetPID true):
   `engageMethod.Invoke(sass, new object[] { true });`

### C# sketch (cached lookups omitted for brevity)

```csharp
// resolved + cached once at scene load:
//   _coreType, _sassType, _targetEnum, _attRefEnum, _dirEnum,
//   _fTarget,_fHdg,_fPit,_fRol,_fRol2,_fVelY,_fVelP,_fVelR,
//   _fAdvRef,_fAdvDir,_fForceP,_fForceY,_fForceR, _mEngage, _edValField

void ApplySmartAss(object sass, JObject cmd)
{
    string mode = cmd["mode"].ToString().ToUpperInvariant();          // "PROGRADE", "SURFACE"...
    _fTarget.SetValue(sass, Enum.Parse(_targetEnum, mode));           // gotcha #1

    if (mode == "SURFACE") {
        if (cmd["heading"] != null) SetEditable(sass, _fHdg, (double)cmd["heading"]);  // gotcha #2
        if (cmd["pitch"]   != null) SetEditable(sass, _fPit, (double)cmd["pitch"]);
        if (cmd["roll"]    != null) SetEditable(sass, _fRol, (double)cmd["roll"]);
    } else if (mode.StartsWith("SURFACE_") || mode.StartsWith("HORIZONTAL_")) {
        if (cmd["vel_yaw"]   != null) SetEditable(sass, _fVelY, (double)cmd["vel_yaw"]);
        if (cmd["vel_pitch"] != null) SetEditable(sass, _fVelP, (double)cmd["vel_pitch"]);
        if (cmd["vel_roll"]  != null) SetEditable(sass, _fVelR, (double)cmd["vel_roll"]);
    } else if (mode == "ADVANCED") {
        if (cmd["reference"] != null) _fAdvRef.SetValue(sass, Enum.Parse(_attRefEnum, cmd["reference"].ToString().ToUpper()));
        if (cmd["direction"] != null) _fAdvDir.SetValue(sass, Enum.Parse(_dirEnum,    cmd["direction"].ToString().ToUpper()));
    } else if (cmd["roll"] != null) {
        SetEditable(sass, _fRol2, (double)cmd["roll"]);              // 'rol' for non-surface modes
    }

    if (cmd["force_pitch"] != null) _fForceP.SetValue(sass, (bool)cmd["force_pitch"]);
    if (cmd["force_yaw"]   != null) _fForceY.SetValue(sass, (bool)cmd["force_yaw"]);
    if (cmd["force_roll"]  != null) _fForceR.SetValue(sass, (bool)cmd["force_roll"]);

    _mEngage.Invoke(sass, new object[] { true });                    // gotcha #3
}

void SetEditable(object module, FieldInfo edField, double v)
{
    object ed = edField.GetValue(module);                            // the EditableDouble instance
    _edValField.SetValue(ed, v);                                     // its public 'val' double field
}
```

## 5. Read-back (optional telemetry)

On the main-thread tick, read `sass.target` (enum -> name) and publish to
`ksp/telemetry/mj/smartass` so dashboards confirm the active mode. Add `force_*` flags and the
surface setpoints if useful.

## 6. Remaining VERIFY (resolve during build)

- Exact `AttitudeReference` and `Vector6.Direction` enum member spellings against your DLL (dump
  `Enum.GetNames` at runtime, or decompile - both confirm in seconds).
- Whether to reach `MechJebCore` via the part scan (simplest, no extension-method reflection) or via
  `VesselExtensions.GetMasterMechJeb`.
- `EditableDouble.val` is a field in your build (no `set_val` accessor seen) - if a future MechJeb
  makes it a property, the `SetEditable` helper should try property-then-field.
