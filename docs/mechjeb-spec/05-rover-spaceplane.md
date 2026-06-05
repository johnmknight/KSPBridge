# Rover + Spaceplane (Aircraft) Autopilot Exposure Spec (MechJeb2 via reflection)

Phase-0 deliverable for the MQTT -> KSPBridge -> reflect-into-MechJeb control route.
Two modules: the **Rover Autopilot** (`MechJebModuleRoverController` + waypoint helpers)
and the **Spaceplane / Aircraft Autopilot** (`MechJebModuleSpaceplaneAutopilot` autoland
orchestrator, which drives the actual hold-mode engine `MechJebModuleAirplaneAutopilot`).

Every member below was confirmed present as a string in the **installed** binary at
`C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\GameData\MechJeb2\Plugins\MechJeb2.dll`
(Apr 2026 build, MechJebLib-era) via `grep -aqF`. Source cross-checked against MechJeb2.

> **Source-branch note (matters for this section):** `MechJebModuleSpaceplaneAutopilot`,
> `MechJebModuleSpaceplaneGuidance`, `MechJebModuleAirplaneAutopilot`, and
> `MechJebModuleAirplaneGuidance` exist on the **`master`** branch but were **removed from
> `dev`**. Your installed DLL contains all four (verified present), so this spec is written
> against **`master`**. The Rover controller (`MechJebModuleRoverController`,
> `MechJebModuleRoverWindow`, `MechJebModuleWaypointWindow`) is taken from `dev`, where it
> still lives and matches the DLL.

Shared reflection access path (Vessel -> MechJebCore -> `GetComputerModule<T>()`, nested-type
resolution, cache-once-at-scene-load, soft-dependency no-op) is defined in
[`00-smartass.md` section 1](./00-smartass.md). Everything here reuses that path; the only
difference is which `ComputerModule` subtype you fetch and that **these modules use the
`Users` enable pattern instead of a single `Engage` call.**

## 0. Verification status (against your DLL)

### Rover (`MechJebModuleRoverController`, source: `dev`)

| Member | Type | In your DLL |
|---|---|---|
| `MechJebModuleRoverController` | ComputerModule | yes |
| `ControlHeading` | bool (heading-hold toggle) | yes |
| `ControlSpeed` | bool (speed-hold toggle) | yes |
| `heading` | `EditableDouble` (deg, target heading) | yes |
| `speed` | readonly `EditableDouble` (m/s, target speed) | yes |
| `StabilityControl` | readonly bool | yes |
| `BrakeOnEject` | readonly bool | yes |
| `BrakeOnEnergyDepletion` | readonly bool | yes |
| `WarpToDaylight` | readonly bool | yes |
| `LimitAcceleration` | bool | yes |
| `turnSpeed` | readonly `EditableDouble` (m/s) | yes |
| `tractionLimit` | `EditableDouble` (%) | yes |
| `WaypointIndex` | int (-1 = nav off) | yes |
| `Waypoints` | `List<MechJebWaypoint>` | yes |
| `LoopWaypoints` | bool | yes |
| `MechJebWaypoint` | waypoint class | yes |
| `MechJebModuleWaypointWindow` | waypoint editor module | yes |
| `Users` (on `ComputerModule`) | UserPool (enable via Add) | yes |

### Spaceplane / Autoland (`MechJebModuleSpaceplaneAutopilot`, source: `master`)

| Member | Type | In your DLL |
|---|---|---|
| `MechJebModuleSpaceplaneAutopilot` | ComputerModule (autoland orchestrator) | yes |
| `Autoland(object controller)` | method (START autoland) | yes |
| `AutopilotOff()` | method (abort/disable) | yes |
| `approachState` | `AutolandApproachState` enum field | yes |
| `AutolandApproachState` | nested enum (8 states) | yes |
| `runway` | `Runway` struct (selected runway) | yes |
| `runways` | `static List<Runway>` (all runways) | yes |
| `glideslope` | readonly `EditableDouble` (deg) | yes |
| `approachSpeed` | readonly `EditableDouble` (m/s) | yes |
| `touchdownSpeed` | readonly `EditableDouble` (m/s) | yes |
| `maximumSafeBankAngle` | readonly `EditableDouble` (deg) | yes |
| `bEngageReverseIfAvailable` | bool | yes |
| `bBreakAsSoonAsLanded` | bool | yes |
| `Autopilot` (=> `MechJebModuleAirplaneAutopilot`) | accessor `get_Autopilot` | yes |
| `RoverPilot` (=> `MechJebModuleRoverController`) | accessor `get_RoverPilot` | yes |
| `MechJebModuleSpaceplaneGuidance` | UI module (runway combo + buttons) | yes |
| `runwayIndex` | int (on Guidance) | yes |

### Aircraft hold-mode engine (`MechJebModuleAirplaneAutopilot`, source: `master`)

| Member | Type | In your DLL |
|---|---|---|
| `MechJebModuleAirplaneAutopilot` | ComputerModule (the actual hold autopilot) | yes |
| `HeadingHoldEnabled` `AltitudeHoldEnabled` `VertSpeedHoldEnabled` `RollHoldEnabled` `SpeedHoldEnabled` | bool flags | yes |
| `HeadingTarget` `AltitudeTarget` `RollTarget` `SpeedTarget` `VertSpeedTarget` | **plain `double`** (NOT EditableDouble) | yes |
| `BankAngle` | double | yes |
| `RollLimit` `YawLimit` `PitchUpLimit` `PitchDownLimit` | `EditableDouble` | yes |
| `EnableHeadingHold` / `DisableHeadingHold` | method | yes |
| `EnableAltitudeHold` / `DisableAltitudeHold` | method | yes |
| `EnableVertSpeedHold` / `DisableVertSpeedHold` | method | yes |
| `EnableSpeedHold` / `DisableSpeedHold` | method | yes |
| `EnableRollHold` / `DisableRollHold` | method | **NO - absent; roll-hold is coupled to heading-hold, no standalone setter** |
| `Users` / `Enabled` | enable pool + flag | yes |
| `EditableDouble.Val` (property) + `val` (field) | value holder | yes - **BOTH present (see gotcha 4)** |

## 1. Reflection access path (delta from 00-smartass.md)

```
core      -> (same as 00-smartass.md section 1)
rover     -> core.GetComputerModule<MechJebModuleRoverController>()
wpWindow  -> core.GetComputerModule<MechJebModuleWaypointWindow>()      (only for waypoint edit)
splane    -> core.GetComputerModule<MechJebModuleSpaceplaneAutopilot>()
airplane  -> core.GetComputerModule<MechJebModuleAirplaneAutopilot>()   (or splane.Autopilot)
nested    -> AutolandApproachState  (MechJebModuleSpaceplaneAutopilot+AutolandApproachState)
            Runway struct (MuMech.Runway)  -> reach .runways static list, .name per entry
```

Resolve + **cache** all `Type`/`FieldInfo`/`MethodInfo`/`PropertyInfo` once at scene load.
Null lookup => MechJeb absent => no-op (soft dependency), exactly as SmartASS.

## 2. The command contract

Unlike SmartASS (set `target`, call `Engage`), these modules use the **MechJeb `Users` enable
pool**. A `ComputerModule` runs while its `Users` pool is non-empty; you enable by adding a
token object and disable by removing it / clearing the pool.

- **Rover**: there is NO single "engage" call. You set the desired toggles
  (`ControlHeading` / `ControlSpeed` / `StabilityControl` / brake bools) and setpoints
  (`heading` / `speed`); the rover window's own `OnUpdate` adds/removes the controller to
  `Users` based on whether any toggle is active. For an out-of-band bridge that does not run
  the GUI tick, **explicitly do `rover.Users.Add(token)` after enabling a toggle, and
  `rover.Users.Remove(token)` (or set all toggles false) to stop.** Waypoint navigation is
  started by `WaypointIndex = 0` + `ControlHeading = ControlSpeed = true`; stopped by setting
  those two false (and conventionally `WaypointIndex = -1`).
- **Spaceplane autoland**: call `splane.Autoland(token)` to begin (it internally does
  `Users.Add(token)`, `Autopilot.Users.Add(this)`, `RoverPilot.Users.Add(this)`, resets
  `approachState = START`). Abort with `splane.AutopilotOff()` (clears pools + deactivates
  attitude). You MUST set `splane.runway` first (pick from `runways`).
- **Aircraft hold (manual, no autoland)**: enable with `airplane.Users.Add(token)`, then flip
  per-axis holds via the `Enable*Hold()` / `Disable*Hold()` methods and set the matching
  `*Target` doubles. Disable the whole autopilot with `airplane.Users.Remove(token)`.

## 3. MQTT command schema

Two topics. `cmd` switch selects the verb; params depend on the verb.

### 3a. Rover — `ksp/cmd/mj/rover`

```
topic: ksp/cmd/mj/rover

{"cmd":"drive","heading":90,"speed":12}        # hold heading+speed
{"cmd":"hold_heading","heading":270}           # heading only
{"cmd":"hold_speed","speed":8}                 # speed only
{"cmd":"stability","on":true}                  # stability (attitude) control
{"cmd":"brake_on_energy","on":true}            # brake when batteries depleted
{"cmd":"waypoints_start","loop":false}         # begin waypoint nav from index 0
{"cmd":"waypoints_stop"}                        # stop waypoint nav
{"cmd":"off"}                                   # all toggles false, remove from Users
```

| MQTT `cmd` | Effect (fields set) | Params | Prereq |
|---|---|---|---|
| `drive` | `ControlHeading=true`,`ControlSpeed=true`, set `heading`,`speed` | `heading`,`speed` | rover w/ wheels |
| `hold_heading` | `ControlHeading=true`, set `heading` | `heading` (deg, 0=N 90=E) | - |
| `hold_speed` | `ControlSpeed=true`, set `speed` | `speed` (m/s, neg=reverse) | - |
| `stability` | `StabilityControl = on` | `on` (bool) | - |
| `brake_on_eject` | `BrakeOnEject = on` | `on` (bool) | readonly field* |
| `brake_on_energy` | `BrakeOnEnergyDepletion = on` | `on` (bool) | readonly field* |
| `warp_to_daylight` | `WarpToDaylight = on` | `on` (bool) | readonly field* |
| `waypoints_start` | `WaypointIndex=0`,`ControlHeading=ControlSpeed=true`,`LoopWaypoints=loop` | `loop` (bool) | >=1 waypoint exists |
| `waypoints_stop` | `ControlHeading=ControlSpeed=LoopWaypoints=false` (`WaypointIndex=-1`) | - | - |
| `off` | all of the above false; `rover.Users.Remove(token)` | - | - |

\* `BrakeOnEject`/`BrakeOnEnergyDepletion`/`WarpToDaylight`/`speed`/`turnSpeed` are declared
`readonly` in source. `readonly` is a C# compiler constraint, not a CLR one — **reflection
`SetValue`/`set_Val` still writes them** (the GUI mutates them the same way through the
InfoItem registry). For `readonly EditableDouble` you set its inner value, never reassign the
EditableDouble reference (see gotcha 4). After any toggle change, ensure the rover is in the
`Users` pool: `rover.Users.Add(token)` (idempotent — pool is a set).

### 3b. Spaceplane / Aircraft — `ksp/cmd/mj/spaceplane`

```
topic: ksp/cmd/mj/spaceplane

# Manual hold mode (HOLD): enable autopilot, set per-axis holds + targets
{"cmd":"hold","heading":90,"altitude":2000,"speed":120,"vert_speed":20,"roll":0}
{"cmd":"hold","altitude":3000}                 # just altitude hold
{"cmd":"hold_off"}                             # disable aircraft autopilot

# Autoland mode (AUTOLAND): pick runway, start approach
{"cmd":"autoland","runway":"KSC Runway 09"}    # by name (matched against runways list)
{"cmd":"autoland","runway_index":0}            # or by index into runways on current body
{"cmd":"autoland_abort"}                       # AutopilotOff()
```

#### Mode enum: `MechJebModuleSpaceplaneAutopilot.AutolandApproachState` (8 values)

There is no single "mode" enum spanning HOLD vs AUTOLAND — those are two distinct code paths
(manual `MechJebModuleAirplaneAutopilot` holds vs the autoland state machine). The autoland
**phase** is the `AutolandApproachState` enum, exposed read-only as telemetry:

| Enum value | Meaning |
|---|---|
| `START` | initial; decides IAP vs direct glideslope |
| `IAP` | proceeding to Initial Approach Point |
| `FAP` | proceeding to Final Approach Point |
| `GLIDESLOPEINTERCEPT` | intercepting the glide slope |
| `TOUCHDOWN` | proceeding to touchdown point |
| `WAITINGFORFLARE` | descending, waiting for flare altitude |
| `FLARE` | flaring |
| `ROLLOUT` | on ground, braking / reverse thrust, rover steers |

#### Param -> field table

| JSON key | MechJeb member | Type / units | Applies to | Enable method to call |
|---|---|---|---|---|
| `heading` | `Autopilot.HeadingTarget` | **double**, deg | hold | `EnableHeadingHold()` |
| `altitude` | `Autopilot.AltitudeTarget` | **double**, m ASL | hold | `EnableAltitudeHold()` |
| `vert_speed` | `Autopilot.VertSpeedTarget` | **double**, m/s (max climb/descent) | hold | `EnableVertSpeedHold()` |
| `speed` | `Autopilot.SpeedTarget` | **double**, m/s | hold | `EnableSpeedHold()` |
| `roll` | `Autopilot.RollTarget` | **double**, deg | hold | (none - see note) | 
| `runway` | match `runways[i].name` -> `splane.runway` | string | autoland | `Autoland(token)` |
| `runway_index` | index into per-body `runways` -> `splane.runway` | int | autoland | `Autoland(token)` |
| `glideslope` | `splane.glideslope` | EditableDouble, deg | autoland (opt) | - |
| `approach_speed` | `splane.approachSpeed` | EditableDouble, m/s | autoland (opt) | - |
| `touchdown_speed` | `splane.touchdownSpeed` | EditableDouble, m/s | autoland (opt) | - |
| `reverse_thrust` | `splane.bEngageReverseIfAvailable` | bool | autoland (opt) | - |

> **Roll note:** there is **no `EnableRollHold` / `DisableRollHold`** (verified absent in DLL).
> `RollHoldEnabled` is set internally by `EnableHeadingHold()`/`DisableHeadingHold()` (they set
> both flags together). `RollTarget` is only consulted when heading-hold is OFF. So to command
> a fixed bank: enable the autopilot, do NOT enable heading-hold, set `RollHoldEnabled=true`
> directly (the field, present) and set `RollTarget`. Treat this as the one manual-field case.

> **Runway selection:** the GUI (`MechJebModuleSpaceplaneGuidance`) builds
> `runways.Where(r => r.body == MainBody)`, shows a combo box, and assigns
> `autoland.runway = availableRunways[runwayIndex]`. Reproduce that: filter `runways` by the
> active body, pick by `name` (preferred) or index, assign to `splane.runway`, then call
> `Autoland(token)`. Stock runways: `"KSC Runway 09"`, `"KSC Runway 27"`,
> `"Island Runway 09"`, `"Island Runway 27"` (plus any from `MechJeb2Landing` cfgs).

## 4. Reflection mechanics (the gotchas)

1. **Enable via `Users`, not `Engage`.** These modules have no `Engage`. Get the public
   `Users` field off the `ComputerModule` (it is a `UserPool`/list-like; `get_Users` is
   **absent** so it is a **field**, not a property — use `FieldInfo`). Call its `Add(object)`
   to enable and `Remove(object)` to disable. Use a stable singleton token object as "this".
   For autoland just call `Autoland(token)` / `AutopilotOff()` and let them manage the pools.

2. **Spaceplane targets are plain `double`, not `EditableDouble`.** `HeadingTarget`,
   `AltitudeTarget`, `SpeedTarget`, `VertSpeedTarget`, `RollTarget` on
   `MechJebModuleAirplaneAutopilot` are `double` fields — set them directly with
   `field.SetValue(airplane, (double)v)`. (Contrast the rover's `heading`/`speed`, which ARE
   `EditableDouble`.) The GUI's `*Targettmp` EditableDoubles live on the *Guidance* module and
   are just text-box scratch; ignore them, write the real `*Target` doubles.

3. **Autoland needs a runway first.** `Autoland()` will NPE / misbehave if `splane.runway` is
   an unset struct. Always assign `splane.runway` from the `runways` static list before
   starting. Also note `runways` is **static** — fetch it via the Type, not an instance.

4. **`EditableDouble` in THIS build has BOTH `Val` (property) AND `val`/`set_Val` (field +
   setter).** This differs from `00-smartass.md` (which found field-only `val`). Confirmed in
   the DLL: `get_Val`, `set_Val`, `val`, `Val` all present. Source for these modules uses the
   **`.Val` property** (`autopilot.heading.Val -= 1`, `AltitudeTargettmp.Val += 1`). So your
   `SetEditable` helper should **prefer the `Val` property setter, fall back to the `val`
   field** — the property-then-field strategy that 00-smartass.md flagged as a future need is
   already required here. For `readonly EditableDouble` fields (rover `speed`, `turnSpeed`;
   spaceplane `glideslope`, `approachSpeed`, etc.) you mutate the *instance's* `Val`, you never
   reassign the field, so `readonly` is irrelevant.

5. **Rover toggles are `readonly bool` but still reflection-writable.** `BrakeOnEject`,
   `BrakeOnEnergyDepletion`, `WarpToDaylight`, `StabilityControl` are `readonly bool`.
   `FieldInfo.SetValue` ignores `readonly` for instance fields under full-trust reflection
   (which KSP plugins run as). Writing them is exactly what the InfoItem toggle does.

### C# sketch (cached lookups omitted)

```csharp
// ---- ROVER ----
void RoverHold(object rover, double? hdg, double? spd) {
    if (hdg.HasValue) { _fCtrlHeading.SetValue(rover, true); SetEditable(rover, _fHeading, hdg.Value); }
    if (spd.HasValue) { _fCtrlSpeed.SetValue(rover, true);   SetEditable(rover, _fSpeed,   spd.Value); }
    AddUser(rover, _token);                                  // gotcha #1
}
void RoverWaypointsStart(object rover, bool loop) {
    _fWaypointIndex.SetValue(rover, 0);
    _fCtrlHeading.SetValue(rover, true);
    _fCtrlSpeed.SetValue(rover, true);
    _fLoop.SetValue(rover, loop);
    AddUser(rover, _token);
}
void RoverOff(object rover) {
    _fCtrlHeading.SetValue(rover, false);
    _fCtrlSpeed.SetValue(rover, false);
    _fLoop.SetValue(rover, false);
    _fWaypointIndex.SetValue(rover, -1);
    RemoveUser(rover, _token);
}

// ---- SPACEPLANE: manual hold ----
void PlaneHold(object splane, object airplane, JObject c) {
    AddUser(airplane, _token);                              // enable autopilot
    if (c["altitude"] != null) { _mEnableAltHold.Invoke(airplane, null);
                                 _fAltTarget.SetValue(airplane, (double)c["altitude"]); }   // gotcha #2
    if (c["heading"]  != null) { _mEnableHdgHold.Invoke(airplane, null);
                                 _fHdgTarget.SetValue(airplane, (double)c["heading"]); }
    if (c["speed"]    != null) { _mEnableSpdHold.Invoke(airplane, null);
                                 _fSpdTarget.SetValue(airplane, (double)c["speed"]); }
    if (c["vert_speed"] != null){ _mEnableVsHold.Invoke(airplane, null);
                                 _fVsTarget.SetValue(airplane, (double)c["vert_speed"]); }
}
void PlaneHoldOff(object airplane) { RemoveUser(airplane, _token); }

// ---- SPACEPLANE: autoland ----
void Autoland(object splane, string runwayName, int? idx) {
    var allRunways = (System.Collections.IList)_fRunwaysStatic.GetValue(null);   // static!  gotcha #3
    object chosen = PickRunway(allRunways, runwayName, idx);   // match .name / index on MainBody
    _fRunway.SetValue(splane, chosen);
    _mAutoland.Invoke(splane, new object[] { _token });       // gotcha #1 (pools managed inside)
}
void AutolandAbort(object splane) { _mAutopilotOff.Invoke(splane, null); }

void SetEditable(object module, FieldInfo edField, double v) {  // gotcha #4
    object ed = edField.GetValue(module);
    if (_edValProp != null && _edValProp.CanWrite) _edValProp.SetValue(ed, v);  // prefer .Val
    else _edValField.SetValue(ed, v);                                           // fall back to val
}
void AddUser(object module, object token) {
    object pool = _fUsers.GetValue(module);                   // Users is a FIELD (no get_Users)
    _mUsersAdd.Invoke(pool, new[] { token });
}
void RemoveUser(object module, object token) {
    object pool = _fUsers.GetValue(module);
    _mUsersRemove.Invoke(pool, new[] { token });
}
```

## 5. Read-back (optional telemetry)

On the main-thread tick publish:
- `ksp/telemetry/mj/rover`: `ControlHeading`, `ControlSpeed`, `StabilityControl`,
  `heading.Val`, `speed.Val`, `WaypointIndex`, `Waypoints.Count`, `traction`, `headingErr`,
  `speedErr`.
- `ksp/telemetry/mj/spaceplane`: `airplane.Enabled` + the five `*HoldEnabled` flags + their
  `*Target` doubles; for autoland publish `splane.approachState` (enum -> name, via
  `AutolandApproachStateToHumanReadableDescription()` if you want the localized string) and
  `splane.runway.name`.

## 6. Remaining VERIFY (resolve during build)

- **`Users` pool element/method shape.** Confirmed `Users` is a field (no `get_Users`) and the
  source calls `.Add`/`.Remove`/`.Clear`/`.Contains`. Confirm the concrete type (`UserPool`)
  and that `Add(object)` accepts an arbitrary token (`this` is a `ComputerModule` in source —
  your token may need to be the bridge's own `ComputerModule`-typed object, or any object if
  the pool is untyped). Dump the field's runtime type once to settle this.
- **`Runway` is a `struct`.** `splane.runway` is a value type; `SetValue` boxes/copies it.
  Confirm assigning a picked element from the boxed `runways` list round-trips (it should —
  the GUI does the same `autoland.runway = availableRunways[i]`).
- **`runwayIndex` lives on `MechJebModuleSpaceplaneGuidance`, not the autopilot.** If you want
  to mirror the GUI's selection index for telemetry, fetch the Guidance module; otherwise
  index into `runways` yourself and skip it.
- **EditableDouble write path:** confirm at runtime whether `set_Val` (property) or `val`
  (field) is the one the GUI observes for repaint; both exist, property is what source uses.
  Prefer property, fall back to field (helper above already does).
- **Roll-hold without heading-hold:** verify setting `RollHoldEnabled=true` + `RollTarget`
  while heading-hold is off actually banks (no public `EnableRollHold` exists, so this is the
  only route) — test in-flight before exposing a `roll` verb.
- **Branch drift watch:** Spaceplane/Aircraft modules are gone on `dev`. If MechJeb updates and
  you re-pull, re-grep the DLL — a future build may rename or remove these types, at which point
  the spaceplane verbs must no-op (soft dependency).
