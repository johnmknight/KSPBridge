# Docking Autopilot Exposure Spec (MechJeb2 via reflection)

Phase-0 deliverable for the MQTT -> KSPBridge -> reflect-into-MechJeb control route.
Module: **`MechJebModuleDockingAutopilot`** (RCS-driven port-to-port docking).
Every member below was confirmed present as a string in the **installed** binary at
`C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\GameData\MechJeb2\Plugins\MechJeb2.dll`
(Apr 2026 build, MechJebLib-era). Member names also cross-checked against MechJeb2 `dev` source
(`MechJeb2/MechJebModuleDockingAutopilot.cs`, `MechJebModuleDockingGuidance.cs`).

The shared reflection access path (Vessel -> MechJebCore -> `GetComputerModule<T>()`, nested-type and
`EditableDouble.val` handling, cache-once-at-scene-load rule) is defined in
[`00-smartass.md` sections 1 & 4](./00-smartass.md) and is **not** repeated here. This module reuses
it verbatim; only the differences (engage mechanism, options, target selection) are documented below.

## 0. Verification status (against your DLL)

| Member | Type | In your DLL |
|---|---|---|
| `MechJebModuleDockingAutopilot` | ComputerModule | yes |
| `MechJebModuleDockingGuidance` | ComputerModule (GUI; holds the engage toggle) | yes |
| `Enabled` | bool property (ComputerModule base; the real on/off state) | yes |
| `Users` | `UserPool` (the `Add`/`Remove`/`Clear` engage mechanism) | yes |
| `OnModuleEnabled` / `OnModuleDisabled` | engage/disengage hooks | yes |
| `speedLimit` | `EditableDouble` (m/s, default 1) | yes |
| `rol` | readonly `EditableDouble` (deg, default 0) | yes |
| `forceRol` | bool (default false) | yes |
| `overrideSafeDistance` | bool (default false) | yes |
| `overridenSafeDistance` | `EditableDouble` (m, default 5) | yes |
| `overrideTargetSize` | bool (default false) | yes |
| `overridenTargetSize` | `EditableDouble` (m, default 10) | yes |
| `safeDistance` | `float` (computed read-back, not settable) | yes |
| `targetSize` | `float` (computed read-back, not settable) | yes |
| `drawBoundingBox` | bool | yes |
| `dockingStep` | nested enum `DockingStep` (state read-back) | yes |
| `DockingStep` | nested enum type | yes |
| `Box3d` / `vesselBoundingBox` / `targetBoundingBox` | nested struct + fields | yes |
| `EndDocking` / `InitDocking` / `UpdateDistance` | internal methods | yes |
| `EditableDouble` + `val` (field) / `Val` (property) | value holder | yes |
| `acquireTargetVelocity` | (was in the source brief) | **NO - absent in your build; not in `dev` source either. Do not use.** |

Stock-KSP names this module leans on (defined in `Assembly-CSharp.dll`, **not** MechJeb2.dll — absence
from MechJeb2.dll is expected, not drift): `VesselTargetModes.DirectionVelocityAndOrientation`,
`ModuleDockingNode`. `GetTargetingMode`, `GetTargetables`, `GetBoundingBox` are present in MechJeb2.dll
(MechJeb extension methods).

## 1. Reflection access path

Identical to [`00-smartass.md` section 1](./00-smartass.md), substituting the module type:

```
DockAP dap -> core.GetComputerModule<MechJebModuleDockingAutopilot>()   (generic, via reflection)
nested types -> DockingStep (MechJebModuleDockingAutopilot+DockingStep)
                Box3d       (MechJebModuleDockingAutopilot+Box3d)  -- read-back only
```

Resolve and **cache** `Type`/`FieldInfo`/`PropertyInfo`/`MethodInfo`/enum types once at scene load.
Null lookup => MechJeb absent => feature no-ops (soft dependency).

## 2. The command contract — engage/disengage is NOT `Engage()`

This is the key difference from SmartASS. The docking AP has **no apply method**. It runs continuously
once enabled (`OnFixedUpdate`/`Drive` are called every frame by the MechJeb core while the module is in
the `Enabled` state). You turn it on and off through the **`Users` pool**, the canonical MechJeb
enable/disable mechanism shared by most autopilots (Ascent, Landing, Rendezvous, RCS, Attitude, ...):

```
ENGAGE:    dap.Users.Add(<some object>)      // first user flips Enabled=true -> OnModuleEnabled() fires
DISENGAGE: dap.Users.Remove(<same object>)   // last user removed -> Enabled=false -> OnModuleDisabled()
```

`Users` is a `UserPool`: a set of "who wants this module on." `Enabled` is true iff the pool is
non-empty. Adding a user the first time triggers `OnModuleEnabled()`, which for this module does:

```csharp
protected override void OnModuleEnabled()
{
    Core.RCS.Users.Add(this);          // it also enables the RCS controller
    Core.Attitude.Users.Add(this);     // and the attitude controller
    dockingStep = DockingStep.INIT;     // start the state machine
}
```

Removing the last user triggers `OnModuleDisabled()` (releases RCS, `Core.Attitude.attitudeDeactivate()`,
`dockingStep = OFF`, `drawBoundingBox = false`). The module also self-disables: `EndDocking()` calls
`Users.Clear(); Enabled = false;` on successful dock (`zSep < acquireRange`), on `onPartCouple`, or
whenever the target is lost (`!Core.Target.NormalTargetExists`).

### Bridge engage pattern (the gotcha)

`Users.Add(obj)` keys on the **object reference** you pass. The GUI module
(`MechJebModuleDockingGuidance`) passes `this` (itself). The bridge has no persistent module instance to
hand in, and you must `Remove` the **same** reference you `Add`ed. Two workable approaches:

1. **Preferred — drive `Enabled` directly.** `Enabled` is a public settable bool on the ComputerModule
   base; setting it true/false runs the same enable/disable path. Set
   `dap.Enabled = true` to engage, `dap.Enabled = false` to disengage. This sidesteps the reference-
   identity bookkeeping of the pool. (VERIFY at build: confirm the `Enabled` setter alone fires
   `OnModuleEnabled`/`OnModuleDisabled` in your build — in `dev` it does, via the base property.)
2. **Pool with a cached sentinel.** Keep one long-lived `object _bridgeUser = new object();` (or reflect
   the guidance module instance) and always `Add`/`Remove` that exact reference.

Either way: **a target must be selected first** (see section 5) or the module immediately calls
`EndDocking()` on its next `OnFixedUpdate` and turns itself back off.

## 3. MQTT command schema

One topic. `action` engages/disengages; the same payload may carry option fields, which are applied
**before** engage so they take effect on the first tick.

```
topic: ksp/cmd/mj/dock

{"action":"engage"}
{"action":"engage","speed_limit":0.5,"force_roll":true,"roll":0}
{"action":"engage","override_target_size":true,"target_size":15,"override_safe_distance":true,"safe_distance":20}
{"action":"set","speed_limit":1.0}          // change options without toggling engage state
{"action":"disengage"}
```

### Action table

| MQTT `action` | Effect | Mechanism |
|---|---|---|
| `engage` | apply any option fields, then turn the AP on | `dap.Enabled = true` (or `Users.Add(sentinel)`) — **requires a selected target** |
| `disengage` | turn the AP off | `dap.Enabled = false` (or `Users.Remove(sentinel)`) |
| `set` | apply option fields only, leave engage state alone | field writes, no toggle |

## 4. Parameter reference (the settable options)

| JSON key | MechJeb field | Type / units | How to set | Notes |
|---|---|---|---|---|
| `speed_limit` | `speedLimit` | `EditableDouble`, m/s (default 1) | `.val` (see below) | 0 = unlimited; GUI clamps `<0` to 0 |
| `roll` | `rol` | readonly `EditableDouble`, deg (default 0) | `.val` on the existing instance | only used when `force_roll` true |
| `force_roll` | `forceRol` | bool (default false) | direct `SetValue` | true => hold `rol` about the docking axis |
| `override_safe_distance` | `overrideSafeDistance` | bool (default false) | direct `SetValue` | true => use `overridenSafeDistance` instead of auto |
| `safe_distance` | `overridenSafeDistance` | `EditableDouble`, m (default 5) | `.val` | GUI clamps `<0` to 0; only consulted when override on |
| `override_target_size` | `overrideTargetSize` | bool (default false) | direct `SetValue` | true => use `overridenTargetSize` (start distance) |
| `target_size` | `overridenTargetSize` | `EditableDouble`, m (default 10) | `.val` | GUI clamps `<10` to 10; only consulted when override on |
| `draw_bounding_box` | `drawBoundingBox` | bool | direct `SetValue` | cosmetic; auto-cleared on disable |

**`safeDistance` / `targetSize` (no "override" prefix) are NOT settable** — they are recomputed every
`OnFixedUpdate` from bounding boxes (or from the `overriden*` values when the matching `override*` bool
is set). Read them for telemetry only.

### EditableDouble note (same as SmartASS)

`speedLimit`, `rol`, `overridenSafeDistance`, `overridenTargetSize` are `EditableDouble`, not `double`.
Use the shared `SetEditable` helper from [`00-smartass.md` section 4](./00-smartass.md): get the
`EditableDouble` instance from the field, then set its public `val` field. (`Val` — capital V — is the
read property; both names are present in your DLL. The auto-update code reads `overridenTargetSize.Val`
and `overridenSafeDistance.Val`.)

## 5. Target / docking-port selection — it uses the STOCK selected target

There is **no MechJeb-side "set docking port" API on this module.** The docking AP reads the game's
currently selected target through `Core.Target` (the shared `MechJebModuleTargetController`):

- `Core.Target.NormalTargetExists` — false => AP refuses to run / `EndDocking()`.
- `Core.Target.Target` (`ITargetable`) — the selected target; used for bounding box + acquire range.
- `Core.Target.DockingAxis`, `.RelativePosition`, `.RelativeVelocity`, `.TargetOrbit` — geometry.
- If `Core.Target.Target is ModuleDockingNode`, `acquireRange` is taken from that port; else 0.25 m.

So to dock to a **specific port**, the port must be set as the stock target (right-click port -> "Set as
target"), exactly as a human does it. The bridge therefore needs a **target-selection command**, which
belongs to the target-controller module spec, not here. Two ways to set the stock target by reflection:

1. **Stock API:** `FlightGlobals.fetch.SetVesselTarget(ITargetable, bool)` — pass the `ModuleDockingNode`
   (a part module on the target vessel). This is what "Set as target" calls. (VERIFY exact overload in
   your KSP build.)
2. **MechJeb target controller:** reflect `Core.Target.Set...`/`SetPositionTarget`-style setters on
   `MechJebModuleTargetController` (covered in the target-controller spec section, TBD).

Likewise, the **own** docking port (which port on *your* vessel docks) is the part you "Control from
here" — i.e. `Vessel.GetReferenceTransformPart()` must be a `ModuleDockingNode`. The guidance GUI only
*warns* if it isn't (`#MechJeb_Docking_label4`); it does not set it. The bridge would set it via stock
`part.SetReferenceTransform()` / `MakeReferenceTransform()` (VERIFY) if we want to expose own-port
selection. Both of these are **stock target/control concerns, not options on this module** — the docking
AP just consumes whatever the game currently has selected and controlled-from.

## 6. Read-back (telemetry)

On the main-thread tick, publish to `ksp/telemetry/mj/dock`:

- `dap.Enabled` (bool) and `dap.dockingStep` (enum -> name: `INIT`, `WRONG_SIDE_BACKING_UP`,
  `WRONG_SIDE_LATERAL`, `WRONG_SIDE_SWITCHSIDE`, `BACKING_UP`, `MOVING_TO_START`, `DOCKING`, `OFF`) —
  the live phase of the state machine.
- `dap.safeDistance`, `dap.targetSize` (floats, computed) — useful to confirm overrides took.
- `dap.status` (string) is localized free text (`#MechJeb_Docking_status*`); optional.
- Optionally the geometry doubles (`zSep`, `relativeZ`, `relativeLateral`, `lateralSep.magnitude`).

`dockingStep` returning to `OFF` while `Enabled` was true is your signal the AP finished or aborted
(successful dock, part couple, or target lost).

## 7. Remaining VERIFY (resolve during build)

- **Engage mechanism:** confirm setting `dap.Enabled = true/false` alone fires
  `OnModuleEnabled`/`OnModuleDisabled` in your build (it does in `dev` via the ComputerModule base
  property). If not, fall back to the cached-sentinel `Users.Add`/`Remove` pattern.
- **`DockingStep` enum member spellings** against your DLL (dump `Enum.GetNames` at runtime to confirm
  the 8 values above).
- **Target setting:** exact `FlightGlobals.fetch.SetVesselTarget` overload and the
  `MechJebModuleTargetController` setter, to be specified in the target-controller spec section.
- **`acquireTargetVelocity` is absent** in both your DLL and `dev` source — it was in the source brief's
  member list but does not exist; drop it. (The acquire-range constant is `acquireRange`, a private
  field, not exposed.)
- `EditableDouble.val` is a field in your build (no `set_val` accessor); the shared `SetEditable` helper
  should try property-then-field if a future MechJeb makes it a property.
