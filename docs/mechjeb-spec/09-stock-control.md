# Stock KSP Fly-By-Wire + Switch Control Exposure Spec

Phase-0 deliverable for the MQTT -> KSPBridge -> **stock game** control route. This is the direct
"stick, throttle, and switches" layer: continuous attitude/throttle/translation via the fly-by-wire
callback, plus the discrete switches (SAS, RCS, lights, gear, brakes, abort, custom groups), staging,
target selection, and time warp. It is a **peer** to the MechJeb sections, not MechJeb - nothing here
touches MechJeb2.dll.

**KEY DIFFERENCE from the MechJeb sections:** the bridge's plugin already references
`Assembly-CSharp.dll` (it is a KSP mod), so all members below are reached by **direct API calls, not
reflection**. No `Type`/`FieldInfo`/`MethodInfo` caching, no `Enum.Parse` against nested types - you
`using` the namespaces and call the methods. Reflection-specific gotchas from `00-smartass.md` do
**not** apply here.

Every member below was confirmed present as a string in the **installed** binary at
`C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\KSP_x64_Data\Managed\Assembly-CSharp.dll`
(KSP 1.12.5) via `grep -aqF`, and cross-checked against the KSP API XML docs
(<https://anatid.github.io/XML-Documentation-for-the-KSP-API/>).

## 0. Verification status (against your DLL)

| Member | Owner | Type | In your DLL |
|---|---|---|---|
| **Fly-by-wire / FlightCtrlState** | | | |
| `Vessel.OnFlyByWire` | Vessel | `FlightInputCallback` event/delegate field | yes |
| `FlightCtrlState` | - | control-state struct/class | yes |
| `pitch` `yaw` `roll` | FlightCtrlState | float **fields** (no `set_*` accessor) | yes (`set_yaw` absent = it's a field) |
| `X` `Y` `Z` | FlightCtrlState | float fields (translation) | yes (single-letter; see note) |
| `mainThrottle` | FlightCtrlState | float field 0..1 | yes |
| `wheelSteer` `wheelThrottle` | FlightCtrlState | float fields -1..1 / 0..1 | yes |
| `pitchTrim` `yawTrim` `rollTrim` | FlightCtrlState | float fields | yes |
| `killRot` | FlightCtrlState | bool field | yes |
| `gearUp` `gearDown` | FlightCtrlState | bool fields | yes |
| `Neutralize()` | FlightCtrlState | method (zeroes all axes) | yes |
| `CopyFrom(FlightCtrlState)` | FlightCtrlState | method | yes |
| `fastThrottle` | FlightCtrlState | field | **NO - absent, do not use** |
| **Throttle persistence** | | | |
| `FlightInputHandler` | - | singleton | yes |
| `FlightInputHandler.state` (`get_state`) | FlightInputHandler | static `FlightCtrlState` | yes |
| `FlightInputHandler.state.mainThrottle` | - | persistent throttle | yes |
| **SAS / autopilot** | | | |
| `Vessel.ActionGroups` | Vessel | `ActionGroupList` | yes |
| `ActionGroups.SetGroup(KSPActionGroup, bool)` | ActionGroupList | method | yes |
| `ActionGroups.ToggleGroup(KSPActionGroup)` | ActionGroupList | method | yes |
| `KSPActionGroup` | - | flags enum | yes |
| `Vessel.Autopilot` (`get_Autopilot`) | Vessel | `VesselAutopilot` | yes |
| `Autopilot.SetMode(AutopilotMode)` | VesselAutopilot | method | yes |
| `Autopilot.CanSetMode(AutopilotMode)` | VesselAutopilot | method -> bool | yes |
| `VesselAutopilot.AutopilotMode` | - | nested enum | yes |
| **Staging** | | | |
| `StageManager.ActivateNextStage()` | StageManager | static method | yes |
| `StageManager.CurrentStage` (`get_CurrentStage`) | StageManager | static int | yes |
| `StageManager.CanSeparate` (`get_CanSeparate`) | StageManager | static bool | yes |
| `StageManager.ActivateStage(int)` | StageManager | static method | yes |
| **Target** | | | |
| `FlightGlobals.fetch` (`get_fetch`) | FlightGlobals | singleton | yes |
| `FlightGlobals.fetch.SetVesselTarget(ITargetable[, bool])` | FlightGlobals | method | yes |
| `FlightGlobals.fetch.VesselTarget` (`get_VesselTarget`) | FlightGlobals | `ITargetable` read-back | yes |
| `ITargetable` | - | interface (Vessel, CelestialBody, ModuleDockingNode all impl) | yes |
| `FlightGlobals.ActiveVessel` (`get_ActiveVessel`) | FlightGlobals | Vessel | yes |
| `PlanetariumCamera.fetch` (map selection) | PlanetariumCamera | for resolving map target | yes |
| **Time warp** | | | |
| `TimeWarp.SetRate(int rateIndex, bool instant)` | TimeWarp | static method | yes |
| `TimeWarp.fetch.current_rate_index` | TimeWarp | int | yes |
| `TimeWarp.CurrentRate` (`get_CurrentRate`) | TimeWarp | static float | yes |
| `TimeWarp.WarpMode` | TimeWarp | enum (LOW_ALTITUDE=physics / HIGH=rails) | yes |
| `TimeWarp.fetch.warpRates` / `physicsWarpRates` | TimeWarp | float[] rate tables | yes |
| `TimeWarp.fetch.GThreshold` | TimeWarp | float | yes |
| `TimeWarp.MaxCurrentRate` | TimeWarp | - | **NO - absent, do not use** |

Two "absent" results are **expected and correct**: `set_yaw` is absent because `pitch/yaw/roll` are
public **fields**, not properties, so there is no setter accessor to find (the field itself is
present). `fastThrottle`, `set_thrustToWeight`, `GetVesselTarget`, `set_VesselTarget`, and
`TimeWarp.MaxCurrentRate` are genuinely not in this build - do not reference them.

## 1. Access path (no reflection)

```
Vessel v          -> FlightGlobals.ActiveVessel
FlightCtrlState   -> the 's' argument the OnFlyByWire callback hands you each tick
persistent thr    -> FlightInputHandler.state.mainThrottle  (static)
SAS / groups      -> v.ActionGroups          (ActionGroupList)
SAS mode          -> v.Autopilot             (VesselAutopilot)  + VesselAutopilot.AutopilotMode enum
staging           -> StageManager            (static)
target            -> FlightGlobals.fetch.SetVesselTarget(...)
warp              -> TimeWarp.SetRate(...) / TimeWarp.fetch / TimeWarp.CurrentRate (static)
```

Everything is a direct `using`-and-call. The only thing you must build and hold yourself is the
**continuous control state** (section 2) - the rest are imperative one-shots.

## 2. The OnFlyByWire continuous-control contract

This is the heart of the section and the one place stock control is **not** a one-shot.

### Continuous vs one-shot

`vessel.OnFlyByWire += cb;` registers a `FlightInputCallback cb(FlightCtrlState s)` that KSP invokes
**every physics frame**, handing you the current `FlightCtrlState`. Whatever you write into `s`
during that call is the control input for that frame - **and then it is gone**. The next frame KSP
hands you a fresh state (re-seeded from the player's keyboard/joystick and the throttle), so if you
only write once on receipt of an MQTT message, your input lasts a single frame and snaps back.

Therefore the bridge must **HOLD** the last commanded values and **re-apply them every callback**:

1. Store the desired axes in plugin fields (e.g. `_pitch`, `_yaw`, `_roll`, `_throttle`,
   `_x`, `_y`, `_z`, `_wheelSteer`, `_wheelThrottle`), plus a `bool _ctrlActive` master flag.
2. In the `OnFlyByWire` handler, if `_ctrlActive`, write each stored field into `s` every frame.
3. An MQTT command only **updates the stored fields** - it never writes `s` directly (it runs off the
   main thread anyway; see gotchas).

```csharp
// registered once when a vessel goes active (and re-registered on vessel switch):
//   FlightGlobals.ActiveVessel.OnFlyByWire += FlyByWire;

float _pitch, _yaw, _roll;          // -1..1
float _x, _y, _z;                   // translation -1..1
float _throttle;                    // 0..1
float _wheelSteer, _wheelThrottle;  // -1..1 / -1..1
bool  _ctrlActive;                  // master: are we driving the stick at all?
bool  _holdThrottle;                // drive mainThrottle from _throttle?

void FlyByWire(FlightCtrlState s)
{
    if (!_ctrlActive) return;       // released -> let the player/SAS own the stick

    s.pitch = Clamp1(_pitch);
    s.yaw   = Clamp1(_yaw);
    s.roll  = Clamp1(_roll);
    s.X     = Clamp1(_x);
    s.Y     = Clamp1(_y);
    s.Z     = Clamp1(_z);
    s.wheelSteer    = Clamp1(_wheelSteer);
    s.wheelThrottle = Clamp1(_wheelThrottle);

    if (_holdThrottle) s.mainThrottle = Clamp01(_throttle);
}

static float Clamp1(float v)  => v < -1f ? -1f : v > 1f ? 1f : v;
static float Clamp01(float v) => v <  0f ?  0f : v > 1f ? 1f : v;
```

### Release / neutral

`ksp/cmd/ctrl/attitude {"release":true}` (or a dedicated `.../release`) sets `_ctrlActive = false`,
which makes the handler return early and hands the stick back to the player / SAS. A **neutral**
command zeroes the stored axes (`_pitch=_yaw=_roll=_x=_y=_z=0`) but **keeps `_ctrlActive` true**, so
the bridge actively holds neutral (useful to fight a tumbling input). Note `s.Neutralize()` exists if
you ever want to zero the whole state in one call, but the bridge keeps its own fields as the source
of truth.

> **SAS interaction:** stock SAS also writes `s` via its own fly-by-wire each frame. When the bridge
> is `_ctrlActive` and SAS is on, both write and the **last writer wins** by handler registration
> order - in practice your held stick will fight SAS. The clean rule: when commanding attitude from
> the bridge, turn SAS **off** (`SetGroup(SAS,false)`); when you want SAS to hold, **release** the
> bridge stick (`_ctrlActive=false`). Do not drive both at once.

### Ranges + clamps

| Field | Range | Meaning |
|---|---|---|
| `pitch` `yaw` `roll` | -1 .. +1 | rotational stick deflection (clamp) |
| `X` `Y` `Z` | -1 .. +1 | RCS translation (X=right/left, Y=up/down, Z=fwd/back); needs RCS on |
| `mainThrottle` | 0 .. 1 | throttle (clamp; negative meaningless) |
| `wheelSteer` | -1 .. +1 | rover steering |
| `wheelThrottle` | -1 .. +1 | rover drive (reverse allowed) |
| `pitchTrim` `yawTrim` `rollTrim` | -1 .. +1 | persistent trim (additive, optional) |

Always clamp on write - KSP does not hard-clamp your value before using it, and out-of-range numbers
produce nonlinear control authority.

## 3. Throttle persistence

The fly-by-wire `s.mainThrottle` write above only holds the throttle **while `_holdThrottle` is true
and `_ctrlActive` is true**. For a "set throttle to X and forget it" command that survives even when
the bridge releases the stick (so the player can fly while your throttle setting sticks), write the
**persistent** throttle the input system reads from:

```csharp
FlightInputHandler.state.mainThrottle = Clamp01(value);   // static, sticks against the input system
```

`FlightInputHandler.state` is the global `FlightCtrlState` the game re-seeds each frame's callback
state from. Setting its `mainThrottle` makes the throttle level persist exactly like the player
pressing `Shift`/`Ctrl` - it survives vessel switches' input re-seed and does not require the
fly-by-wire hold loop. Use this for the `ksp/cmd/ctrl/throttle` verb; use the fly-by-wire `_throttle`
hold only when you are *also* actively driving the stick (e.g. a coordinated burn).

> Set **both** when you want belt-and-suspenders: write `FlightInputHandler.state.mainThrottle` for
> persistence and keep `_throttle`/`_holdThrottle` so the per-frame write matches. They must agree or
> the throttle visibly chatters between the two values frame to frame.

## 4. SAS and SAS mode

### SAS on/off (a switch)

```csharp
vessel.ActionGroups.SetGroup(KSPActionGroup.SAS, true);   // or false
// vessel.ActionGroups.ToggleGroup(KSPActionGroup.SAS);   // flip
```

### SAS mode (the prograde/retrograde/etc. selector)

```csharp
var mode = VesselAutopilot.AutopilotMode.Prograde;
if (vessel.Autopilot.CanSetMode(mode))         // guard: mode may be unavailable
    vessel.Autopilot.SetMode(mode);
```

`CanSetMode` returns false when the mode is not currently selectable - e.g. `Target`/`AntiTarget`
with no target, `Maneuver` with no maneuver node, or any mode while SAS itself is off. **Always guard
with `CanSetMode`**; `SetMode` on an unavailable mode is a no-op at best. SAS must be **on** for a
mode to take hold - if SAS is off, turn it on first (`SetGroup(SAS,true)`), then `SetMode`.

#### `AutopilotMode` enum values (all 10 confirmed in your DLL)

| MQTT `mode` | `AutopilotMode` | Prereq |
|---|---|---|
| `stability_assist` | `StabilityAssist` | SAS on (default mode) |
| `prograde` | `Prograde` | SAS on |
| `retrograde` | `Retrograde` | SAS on |
| `normal` | `Normal` | SAS on |
| `antinormal` | `Antinormal` | SAS on |
| `radial_in` | `RadialIn` | SAS on |
| `radial_out` | `RadialOut` | SAS on |
| `target` | `Target` | SAS on + target selected |
| `antitarget` | `AntiTarget` | SAS on + target selected |
| `maneuver` | `Maneuver` | SAS on + maneuver node exists |

> **Stock SAS modes overlap MechJeb SmartASS** (`00-smartass.md`). They are two independent
> autopilots that both write the stick: stock SAS via `VesselAutopilot`, MechJeb via its attitude
> controller. Do not run both - pick one owner per vessel. The bridge should expose them as separate
> topics (`ksp/cmd/ctrl/sas` stock vs `ksp/cmd/mj/smartass` MechJeb) and treat enabling one as
> implicitly releasing the other if you want a single "attitude authority" abstraction.

## 5. RCS / lights / gear / brakes / abort / custom 1-10 (the switches)

All driven through the same `ActionGroupList` on the vessel:

```csharp
vessel.ActionGroups.SetGroup(KSPActionGroup.RCS, true);      // explicit on/off
vessel.ActionGroups.ToggleGroup(KSPActionGroup.Gear);        // flip
```

#### `KSPActionGroup` values (all confirmed in your DLL)

| MQTT `group` | `KSPActionGroup` | Notes |
|---|---|---|
| `stage` | `Stage` | prefer `StageManager.ActivateNextStage()` (section 6) over toggling this |
| `gear` | `Gear` | |
| `light` | `Light` | |
| `rcs` | `RCS` | required before translation (`X/Y/Z`) does anything |
| `sas` | `SAS` | see section 4 |
| `brakes` | `Brakes` | |
| `abort` | `Abort` | |
| `custom01`..`custom10` | `Custom01`..`Custom10` | the 10 user action groups (keys 1-0) |
| `none` | `None` | sentinel; do not command |

`SetGroup(group, bool)` sets an explicit state (idempotent - good for MQTT where you want
"lights ON" to mean ON regardless of current state). `ToggleGroup(group)` flips - use only when the
intent is genuinely "toggle". For a control bridge, **prefer `SetGroup` with an explicit bool** so
re-sending a command is safe.

## 6. Staging

```csharp
if (StageManager.CanSeparate)            // guard (confirmed get_CanSeparate present)
    StageManager.ActivateNextStage();

int stage = StageManager.CurrentStage;   // read-back (get_CurrentStage)
```

`CanSeparate` is the guard that prevents firing a stage that cannot fire yet (e.g. mid-decouple, or
no stages remain). `ActivateNextStage()` fires the current stage and decrements `CurrentStage`.
`StageManager.ActivateStage(int)` jumps to a specific stage index if you ever need it, but the bridge
verb is the simple "next stage". This is preferred over `ActionGroups.ToggleGroup(Stage)` because the
StageManager path respects the same guard the spacebar does.

## 7. Target

```csharp
// set: target is any ITargetable (Vessel, CelestialBody, ModuleDockingNode, etc.)
FlightGlobals.fetch.SetVesselTarget(someTargetable);
// clear:
FlightGlobals.fetch.SetVesselTarget(null);

// read-back:
ITargetable cur = FlightGlobals.fetch.VesselTarget;   // get_VesselTarget; null = none
```

### Resolving a target

- **By vessel name:** scan `FlightGlobals.Vessels` for the one whose `vesselName` matches (case-fold;
  skip the active vessel and debris if desired), then pass that `Vessel` (it implements `ITargetable`)
  to `SetVesselTarget`.
- **By celestial body name:** scan `FlightGlobals.Bodies` for `bodyName`, pass the `CelestialBody`.
- **Current map selection:** when the player has clicked something in the map view,
  `PlanetariumCamera.fetch.target` holds the focused object; for an explicitly *targeted* object use
  the `VesselTarget` read-back. The bridge's `target` command should accept a name string and resolve
  it itself rather than depending on what the player clicked.

> `SetVesselTarget` has an overload taking a second `bool` (whether to play the UI sound / mark it as
> a user action). The one-arg form is fine for the bridge. **VERIFY** the exact overload set in your
> build if you want to suppress the sound (dump the method signatures, or just call the one-arg form).

## 8. Time warp

```csharp
// rateIndex is an index into the active rate table, NOT a multiplier:
TimeWarp.SetRate(rateIndex, instant);          // instant=true skips the spin-up ramp

int idx   = TimeWarp.fetch.current_rate_index; // current index (read-back)
float mult= TimeWarp.CurrentRate;              // actual multiplier currently applied (e.g. 50f)
```

### Physics vs rails warp

`TimeWarp.WarpMode` distinguishes the two regimes:

- **Rails (on-rails / HIGH):** `warpRates` table, the familiar 1x/5x/10x/50x/.../100000x. Vessels are
  on rails (no physics). Indices map into `TimeWarp.fetch.warpRates`. Available only when out of
  atmosphere and above the per-altitude limit.
- **Physics (LOW_ALTITUDE):** `physicsWarpRates` table (1x/2x/3x/4x). Physics keeps running; used in
  atmosphere / under thrust. To request physics warp you set `WarpMode` to the physics mode before
  `SetRate`, or the game auto-selects physics when rails warp is disallowed at the current state.

Because `SetRate` takes an **index into the currently-active table**, the bridge must decide the
regime first (set `TimeWarp.WarpMode`) and then choose an index valid for that table. The actual
applied multiplier is whatever `TimeWarp.CurrentRate` reports after the call (the game may clamp the
index to what is allowed at the current altitude / G-load via `GThreshold`).

> There is **no `TimeWarp.MaxCurrentRate`** in this build (confirmed absent). To know the ceiling,
> read the length of the active rate table (`warpRates` / `physicsWarpRates`) and/or clamp your
> requested index to it. `MinimumWarp`-style "drop to 1x" is just `SetRate(0, true)`.

## 9. MQTT command schema (`ksp/cmd/ctrl/*`)

All stock-control verbs live under `ksp/cmd/ctrl/`. Continuous verbs update held fields; the rest are
one-shots. Every payload is JSON.

### 9a. `ksp/cmd/ctrl/throttle` (persistent)

```json
{"throttle": 0.75}
{"throttle": 0.0}
```
Writes `FlightInputHandler.state.mainThrottle` (and mirrors `_throttle` for the hold loop). Persists.

### 9b. `ksp/cmd/ctrl/attitude` (continuous, held)

```json
{"pitch": 0.2, "yaw": 0.0, "roll": -0.1}
{"pitch": 0, "yaw": 0, "roll": 0}
{"release": true}
```
Updates `_pitch/_yaw/_roll` and sets `_ctrlActive=true`. `{"release":true}` sets `_ctrlActive=false`
(hands the stick back). Any axis omitted keeps its previous held value (send 0 to neutralize one
axis; send all-zero to hold neutral). Values clamp to -1..+1.

### 9c. `ksp/cmd/ctrl/translation` (continuous, held)

```json
{"x": 0.0, "y": 0.0, "z": 1.0}
{"release": true}
```
Updates `_x/_y/_z` (-1..+1). **Requires RCS on** to have any effect (`ksp/cmd/ctrl/rcs {"on":true}`).

### 9d. `ksp/cmd/ctrl/wheels` (continuous, held - rovers/planes)

```json
{"steer": -0.5, "throttle": 1.0}
{"release": true}
```
Updates `_wheelSteer` (-1..1) and `_wheelThrottle` (-1..1, reverse allowed).

### 9e. `ksp/cmd/ctrl/stage`

```json
{}
```
Fires `StageManager.ActivateNextStage()` if `StageManager.CanSeparate`. (Empty object = "next stage".)

### 9f. `ksp/cmd/ctrl/sas`

```json
{"on": true}
{"on": true, "mode": "prograde"}
{"on": false}
{"mode": "maneuver"}
```
`on` -> `SetGroup(SAS, bool)`. `mode` -> resolve to `AutopilotMode` (table in section 4), guard with
`CanSetMode`, then `SetMode`. If `mode` is present and SAS is off, turn SAS on first.

### 9g. `ksp/cmd/ctrl/rcs`

```json
{"on": true}
{"on": false}
{"toggle": true}
```
`on` -> `SetGroup(RCS, bool)`; `toggle` -> `ToggleGroup(RCS)`.

### 9h. `ksp/cmd/ctrl/actiongroup` (lights, gear, brakes, abort, custom 1-10, and any group)

```json
{"group": "light", "on": true}
{"group": "gear", "on": false}
{"group": "custom01", "toggle": true}
{"group": "brakes", "on": true}
{"group": "abort", "on": true}
```
`group` is the MQTT name from the section 5 table -> `KSPActionGroup`. `on` -> `SetGroup(g, bool)`
(idempotent, preferred); `toggle` -> `ToggleGroup(g)`. (SAS and RCS also work here but have their own
dedicated topics above.)

### 9i. `ksp/cmd/ctrl/target`

```json
{"vessel": "Mun Station"}
{"body": "Minmus"}
{"clear": true}
```
`vessel`/`body` -> resolve by name (section 7) -> `SetVesselTarget(t)`. `clear:true` ->
`SetVesselTarget(null)`.

### 9j. `ksp/cmd/ctrl/warp`

```json
{"index": 3}
{"index": 3, "instant": true}
{"mode": "physics", "index": 2}
{"mode": "rails", "index": 5}
{"index": 0, "instant": true}
```
`mode` (optional) sets `TimeWarp.WarpMode` (`rails`=HIGH / `physics`=LOW_ALTITUDE) before the rate
call; `index` -> `TimeWarp.SetRate(index, instant)`. `index:0` is 1x (real time). The bridge should
clamp `index` to the active rate table length.

## 10. Parameter -> member tables

### Continuous control (held fields)

| JSON key | Field written each frame | Range | Member |
|---|---|---|---|
| `pitch` | `_pitch` -> `s.pitch` | -1..1 | `FlightCtrlState.pitch` |
| `yaw` | `_yaw` -> `s.yaw` | -1..1 | `FlightCtrlState.yaw` |
| `roll` | `_roll` -> `s.roll` | -1..1 | `FlightCtrlState.roll` |
| `x` | `_x` -> `s.X` | -1..1 | `FlightCtrlState.X` |
| `y` | `_y` -> `s.Y` | -1..1 | `FlightCtrlState.Y` |
| `z` | `_z` -> `s.Z` | -1..1 | `FlightCtrlState.Z` |
| `throttle` (hold) | `_throttle` -> `s.mainThrottle` | 0..1 | `FlightCtrlState.mainThrottle` |
| `steer` | `_wheelSteer` -> `s.wheelSteer` | -1..1 | `FlightCtrlState.wheelSteer` |
| `throttle` (wheels) | `_wheelThrottle` -> `s.wheelThrottle` | -1..1 | `FlightCtrlState.wheelThrottle` |
| `release` | `_ctrlActive=false` | bool | (handler early-return) |

### One-shot switches / commands

| JSON | Member called | Guard |
|---|---|---|
| throttle (persistent) | `FlightInputHandler.state.mainThrottle = v` | clamp 0..1 |
| sas on/off | `ActionGroups.SetGroup(KSPActionGroup.SAS, b)` | - |
| sas mode | `Autopilot.SetMode(AutopilotMode.X)` | `Autopilot.CanSetMode(X)` + SAS on |
| rcs | `ActionGroups.SetGroup/ToggleGroup(RCS)` | - |
| action group | `ActionGroups.SetGroup/ToggleGroup(KSPActionGroup.X)` | - |
| stage | `StageManager.ActivateNextStage()` | `StageManager.CanSeparate` |
| target set | `FlightGlobals.fetch.SetVesselTarget(ITargetable)` | name resolves to a target |
| target clear | `FlightGlobals.fetch.SetVesselTarget(null)` | - |
| warp | `TimeWarp.SetRate(index, instant)` (+ `WarpMode`) | clamp index to active table |

## 11. Gotchas

1. **Main-thread marshaling (applies to everything here).** The MQTT client runs on a background
   thread. **Every** call in this section - `SetGroup`, `SetMode`, `SetVesselTarget`, `SetRate`,
   `ActivateNextStage`, and especially writing into a `FlightCtrlState` - must run on KSP's main
   (Unity) thread. The MQTT receive callback must **only enqueue** the parsed command; a `MonoBehaviour`
   `Update`/`FixedUpdate` (or the `OnFlyByWire` handler itself, for the held-control fields) drains the
   queue and performs the call. Calling KSP API off-thread crashes or corrupts state. This is the same
   marshaling rule as the MechJeb sections but it is *more* important here because fly-by-wire is
   per-frame.

2. **Continuous-hold or it snaps back.** (Restating the section 2 core.) Writing `s.pitch` once on
   MQTT receipt lasts a single frame. You MUST store the value and re-write it in `OnFlyByWire` every
   frame. The MQTT command updates fields; the callback applies them. There is no "set and forget" for
   the stick - only for the *persistent throttle* (`FlightInputHandler.state.mainThrottle`).

3. **Register / unregister `OnFlyByWire` on vessel switch.** `OnFlyByWire` is per-`Vessel`. When the
   active vessel changes (`GameEvents.onVesselChange`), unhook from the old vessel and hook the new one,
   or your held control silently stops applying. Re-seed `_ctrlActive=false` on switch so a new vessel
   does not inherit a stale held stick.

4. **`pitch/yaw/roll/X/Y/Z` are fields, not properties.** That is why `set_yaw` is absent from the DLL
   - there is no setter accessor. With a direct reference you just assign the field
   (`s.yaw = v;`). Do not look for `set_yaw`.

5. **SAS vs bridge stick vs MechJeb - one writer.** Stock SAS, the bridge's held stick, and MechJeb's
   attitude controller all write the same `FlightCtrlState` each frame. Running two of them produces a
   fight (last-registered handler wins per axis, frame to frame). Enforce a single attitude owner:
   commanding the bridge stick turns SAS off; releasing the stick lets SAS hold.

6. **Throttle: two sources must agree.** If you both hold `_throttle` in the fly-by-wire loop and set
   `FlightInputHandler.state.mainThrottle`, set them to the same value or the throttle chatters between
   them. Prefer the persistent write for "set throttle"; use the held write only during active stick
   control.

7. **RCS gate on translation.** `s.X/Y/Z` do nothing unless RCS is on. The bridge should either
   auto-enable RCS when a translation command arrives, or document that `ksp/cmd/ctrl/rcs {"on":true}`
   is a prerequisite.

8. **Warp index is table-relative, and the game clamps it.** `SetRate` takes an index into the active
   `warpRates`/`physicsWarpRates` table, not a multiplier. The game will refuse / clamp an index that
   is not allowed at the current altitude or G-load (`GThreshold`). Read back `TimeWarp.CurrentRate` to
   learn what actually got applied; do not assume your index took effect.

## 12. Remaining VERIFY (resolve during build)

- **`SetVesselTarget` overload set.** The one-arg `SetVesselTarget(ITargetable)` and a
  `SetVesselTarget(ITargetable, bool)` (sound/user-action) both appear referenced; confirm the exact
  signatures in your build if you want to suppress the targeting sound. The one-arg call is safe.
- **`FlightCtrlState` translation field names.** Confirmed the single-letter `X/Y/Z` translation fields
  are present and are the RCS translation axes (X=right, Y=up, Z=forward per KSP convention); verify the
  sign convention at runtime with a known thrust direction, since axis polarity is easy to get backwards.
- **`TimeWarp.WarpMode` enum member spellings** (rails vs physics). Confirmed `WarpMode` present; dump
  `Enum.GetNames(typeof(TimeWarp.WarpMode))` to get the exact members (`LOW_ALTITUDE` / `HIGH`) before
  hard-coding the `"physics"`/`"rails"` mapping.
- **Active warp-rate table length** for index clamping - read `TimeWarp.fetch.warpRates.Length` /
  `physicsWarpRates.Length` at runtime (no `MaxCurrentRate` exists to ask directly).
- **`OnFlyByWire` delegate type** (`FlightInputCallback`) - confirm the exact delegate signature
  (`void (FlightCtrlState)`) when wiring `+=`; it is stable across 1.12.x but verify against the API
  docs for your reference assembly version.
