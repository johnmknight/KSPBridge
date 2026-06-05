# Match-Orbit / Rendezvous Exposure Spec (MechJeb2 via reflection)

Phase-0 deliverable for the MQTT -> KSPBridge -> reflect-into-MechJeb control route.
Capability: **"match a target's orbit / rendezvous"** - command the active vessel to end up
**co-orbiting the selected target** at a small standoff distance with relative velocity ~0.

Every member below was confirmed present (or flagged absent) as a string in the **installed**
binary at
`C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\GameData\MechJeb2\Plugins\MechJeb2.dll`
**version `2.15.2.0`** (PVG-era; version string `2.15.2.0` read directly out of the DLL). Member
names cross-checked against MechJeb2 `master` source
(`MechJeb2/MechJebModuleRendezvousAutopilot.cs`, `MechJebModuleRendezvousAutopilotWindow.cs`,
`MechJeb2/Maneuver/Operation*.cs`). **The dev-only `MatchOrbit` flag on `OperationGeneric` is
confirmed ABSENT in this DLL and is not used anywhere in this spec.**

The reflection access path (Vessel -> MechJebCore -> module) is defined in
[`00-smartass.md` section 1](./00-smartass.md). Reuse the same cached `_coreType` /
`GetComputerModule<T>()` plumbing. The maneuver-planner / node-executor plumbing this spec's
fallback route depends on is defined in [`02-maneuver-node.md`](./02-maneuver-node.md) - this
subsection does not redefine it.

## 0. Verification status (against your DLL, `2.15.2.0`)

### Recommended route - Rendezvous Autopilot

| Member | Type | In your DLL |
|---|---|---|
| `MechJebModuleRendezvousAutopilot` | ComputerModule | yes |
| `MechJebModuleRendezvousGuidance` | ComputerModule (info/manual aid; not used here) | yes |
| `MechJebModuleRendezvousAutopilotWindow` | DisplayModule (source of the enable pattern) | yes |
| `desiredDistance` | `readonly EditableDouble` (final standoff, m; default 100) | yes |
| `maxPhasingOrbits` | `readonly EditableDouble` (phasing-orbit cap; default 5) | yes |
| `maxClosingSpeed` | `readonly EditableDouble` (m/s; default 100) | yes |
| `status` | `string` (localized phase read-back) | yes |
| `Users` | `UserPool` (activation token set - `.Add`/`.Remove`) | yes |
| `Enabled` | bool (module active) | yes |
| `OnModuleEnabled` / `OnModuleDisabled` | lifecycle (clears nodes on enable, aborts node exec on disable) | yes |
| `Drive(FlightCtrlState)` | the per-tick autosequencer | yes |

### Supporting `MechJebCore` accessors + target context

| Member | Type | In your DLL |
|---|---|---|
| `MechJebCore.Target` | **public field** `MechJebModuleTargetController` (note: `get_Target` getter exists too) | yes |
| `MechJebCore.Node` | **public field** `MechJebModuleNodeExecutor` (NO `get_Node` getter - field access) | yes |
| `MechJebCore.Thrust` | **public field** `MechJebModuleThrustController` (NO `get_Thrust` getter) | yes |
| `MechJebCore.Warp` | public field/prop `MechJebModuleWarpController` (`get_Warp` present) | yes |
| `MechJebModuleTargetController.NormalTargetExists` | bool prop (`get_NormalTargetExists` present) | yes |
| `MechJebModuleTargetController.Distance` | double prop (`get_Distance` present) | yes |
| `MechJebModuleTargetController.RelativeVelocity` | `Vector3d` prop (`get_RelativeVelocity` present) | yes |
| `MechJebModuleTargetController.TargetOrbit` | `Orbit` | yes |
| `MechJebModuleNodeExecutor.ExecuteAllNodes` | method (autopilot calls it internally) | yes |
| `MechJebModuleNodeExecutor.Abort` | method | yes |

> **Field-vs-property gotcha:** `Core.Node` and `Core.Thrust` have **no `get_` getter** in this DLL
> - they are public *fields*, so reflect them with `Type.GetField("Node")`, not `GetProperty`.
> `Core.Target` and `Core.Warp` resolve either way; prefer `GetField` for consistency. The bridge
> never touches `Core.Node`/`Core.Thrust` directly for this capability (the autopilot's own `Drive`
> owns them) - they are listed only because the read-back in section 5 reads `Core.Node` state.

### Fallback route - Operation chain (all PRESENT; see `02-maneuver-node.md` for full contract)

| Step | Operation class | `op` (02 schema) | Target req'd | In your DLL |
|---|---|---|---|---|
| 1. match planes with target | `OperationPlane` | `plane` | yes | yes |
| 2. Hohmann / transfer to target | `OperationGeneric` (file `OperationTransfer.cs`) | `transfer` | yes | yes |
| 3. match velocities at closest approach | `OperationKillRelVel` | `kill_rel_vel` | yes | yes |

### Confirmed ABSENT (do NOT use against this DLL)

| Member | Where (dev) | Status |
|---|---|---|
| `MatchOrbit` | `OperationGeneric` "match orbit" toggle | **absent** - not in `2.15.2.0`; not used here |
| `OperationTransfer` (as a type name) | transfer | **absent** - the class is `OperationGeneric` |
| `get_Node` / `get_Thrust` | `MechJebCore` property getters | **absent** - `Node`/`Thrust` are fields |

## 1. Recommended route + why

**Use the Rendezvous Autopilot (`MechJebModuleRendezvousAutopilot`). Engage it, then read its
`status` until it reports success.** Justification:

- **It IS "match orbit."** Its `Drive()` is a self-contained state machine that, each tick, picks
  the next correct maneuver and ends by matching velocities. The end state (section 6) is literally
  co-orbiting the target at `desiredDistance` with `RelativeVelocity.magnitude < 1 m/s` - exactly
  the requested guarantee, and it sets `status = "Successful rendezvous"` then clears its own
  `Users` to shut down.
- **One enable call, no sequencing.** Engaging is `autopilot.Users.Add(token)` - identical to the
  pattern proven in the autopilot window (`if (GUILayout.Button(...)) autopilot.Users.Add(this);`).
  The autopilot internally plots nodes and calls `Core.Node.ExecuteAllNodes(this)` itself, so the
  bridge does **not** drive the node executor, does **not** call `MakeNodes`, and does **not** place
  nodes. That removes the entire `_currentTimeRef`-index / `EditableDoubleMult`-units / null-`MakeNodes`
  gotcha surface from `02-maneuver-node.md`.
- **It covers every phase generically.** `Drive()` branches over plane-match -> circularize ->
  Hohmann phasing (respecting `maxPhasingOrbits`) -> intercept -> match-velocities-at-closest-approach,
  for arbitrary starting geometry. The op-chain fallback only handles the "already roughly coplanar &
  circular, just transfer + brake" case cleanly; for plane changes or bad phasing it needs many more
  ops and per-step timing the autopilot does for free.
- **Clean abort + soft-dependency.** Disengage is `Users.Remove(token)`; `OnModuleDisabled` calls
  `Core.Node.Abort()` so thrust/attitude release. Null type lookup => MechJeb absent => no-op.

**Keep the op-chain as a documented fallback only**, for when the player wants to inspect/tweak the
plan as discrete maneuver nodes rather than hand control to the autopilot. It reuses 02 verbatim:
`plane` -> `transfer` -> execute -> (at closest approach) `kill_rel_vel` -> execute. Do not build it
unless the autopilot proves unusable; it is strictly more code and more gotchas for the same result.

## 2. The command contract

### Engage (recommended)
On `MechJebModuleRendezvousAutopilot`:
1. **Prereq:** a target must be selected (`Core.Target.NormalTargetExists == true`) **and** the
   target must orbit the **same body** as the vessel (the window disables the engage button when
   `Core.Target.TargetOrbit.referenceBody != Orbit.referenceBody`). Guard both; nack otherwise.
2. (optional) set params: `desiredDistance`, `maxClosingSpeed`, `maxPhasingOrbits` (all
   `EditableDouble` - set the `.val` field, same mechanic as SmartASS; no `set_val` accessor).
3. **Engage:** `autopilot.Users.Add(_bridgeUserToken)`. Use one stable token for the bridge's
   lifetime (mirror of the executor token rule in 02 section 4 gotcha 6). The module activates,
   `OnModuleEnabled` clears existing maneuver nodes, and `Drive()` takes over.
4. **Disengage / abort:** `autopilot.Users.Remove(_bridgeUserToken)` (or it self-clears on success).
   `OnModuleDisabled` runs `Core.Node.Abort()`.

There is no "tolerance %" and no burn knob to set - the only tunables are the three `EditableDouble`
params above. Do **not** call `MakeNodes`, do **not** place nodes, do **not** drive `Core.Node`
yourself for this route.

### Fallback (op-chain) - see `02-maneuver-node.md`
Sequence, with a target selected: create `plane` -> execute (02 `node/execute`) -> create `transfer`
-> execute -> when within closest approach, create `kill_rel_vel` (`time_ref:"closest_approach"`) ->
execute. Each create/execute uses the 02 topics and gotchas unchanged.

## 3. MQTT command schema

One topic. `action` switches engage/disengage; params optional on engage.

```
topic: ksp/cmd/mj/rendezvous          (alias accepted: ksp/cmd/mj/match_orbit)

{"action":"engage"}
{"action":"engage","desired_distance_m":100,"max_closing_speed_ms":100,"max_phasing_orbits":5}
{"action":"disengage"}
{"action":"status"}                    (optional: force-publish current status now)
```

### Action table

| MQTT `action` | Effect | Reflection |
|---|---|---|
| `engage` | start rendezvous autosequence | set params -> `Users.Add(token)` |
| `disengage` / `abort` | stop + release | `Users.Remove(token)` |
| `status` | publish current phase now | read `status` + `Core.Target.Distance` etc. |

### Parameter reference

| JSON key | MechJeb field | Type / units | Default | Notes |
|---|---|---|---|---|
| `desired_distance_m` | `desiredDistance` | metres | 100 | final standoff; success band is `desiredDistance*1.05 + 2` |
| `max_closing_speed_ms` | `maxClosingSpeed` | m/s | 100 | caps approach speed when closing |
| `max_phasing_orbits` | `maxPhasingOrbits` | orbits (count) | 5 | values < 5 are internally floored to 5 (`Math.Max(maxPhasingOrbits, 5)`) - see VERIFY |

All three are `EditableDouble`: set the instance's `val` field (same as SmartASS section 4 gotcha
2). They carry `[Persistent]` so they survive scene reloads; reset to defaults if the bridge wants a
known state.

## 4. Reflection recipe

```
core        -> (00-smartass.md section 1)  MuMech.MechJebCore on the active vessel
autopilot   -> core.GetComputerModule<MechJebModuleRendezvousAutopilot>()   (generic, via reflection)
targetCtrl  -> reflect FIELD core.Target  (MechJebModuleTargetController)    // GetField, not GetProperty
```

Cached once at scene load: `_apType` (`MechJebModuleRendezvousAutopilot`),
`_fDesiredDistance/_fMaxClosingSpeed/_fMaxPhasingOrbits` (FieldInfo, each an `EditableDouble`),
`_fStatus` (string FieldInfo), `_apUsers` (FieldInfo for `Users`) + its `Add`/`Remove`
MethodInfos, `_fCoreTarget` (FieldInfo `Target` on core), target-controller getters
`get_NormalTargetExists`/`get_Distance`/`get_RelativeVelocity`. Null lookup => MechJeb absent =>
feature no-ops.

```csharp
// resolved + cached once: _apType, _fDesiredDistance, _fMaxClosingSpeed, _fMaxPhasingOrbits,
//   _fStatus, _apUsers, _mUsersAdd, _mUsersRemove, _edValField (EditableDouble 'val'),
//   _fCoreTarget, _mTgtExists, _mTgtDistance, _mTgtRelVel
static readonly object _bridgeUserToken = new object();   // ONE stable token, bridge lifetime

void Rendezvous(JObject cmd, object core)
{
    object ap     = CoreGetModule(core, _apType);                 // GetComputerModule<RendezvousAutopilot>
    object tgtCtl = _fCoreTarget.GetValue(core);                  // FIELD access (no get_Node-style getter)
    if (ap == null) { Nack("mechjeb absent"); return; }

    string action = cmd["action"].ToString();

    if (action == "disengage" || action == "abort") {
        object users = _apUsers.GetValue(ap);
        _mUsersRemove.Invoke(users, new[]{ _bridgeUserToken });   // OnModuleDisabled -> Core.Node.Abort()
        return;
    }
    if (action == "status") { PublishStatus(ap, tgtCtl); return; }

    // action == "engage"
    if (!(bool)_mTgtExists.Invoke(tgtCtl, null)) { Nack("no target selected"); return; }
    // (also guard same referenceBody: Core.Target.TargetOrbit.referenceBody == vessel.orbit.referenceBody)

    if (cmd["desired_distance_m"]   != null) SetEditable(ap, _fDesiredDistance,  (double)cmd["desired_distance_m"]);
    if (cmd["max_closing_speed_ms"] != null) SetEditable(ap, _fMaxClosingSpeed,  (double)cmd["max_closing_speed_ms"]);
    if (cmd["max_phasing_orbits"]   != null) SetEditable(ap, _fMaxPhasingOrbits, (double)cmd["max_phasing_orbits"]);

    object users2 = _apUsers.GetValue(ap);
    _mUsersAdd.Invoke(users2, new[]{ _bridgeUserToken });        // ENGAGE: equivalent to GUI "Engage autopilot"
}

// SetEditable / the EditableDouble 'val' field write: see 00-smartass.md section 4.
```

The enable mechanic is verified against `MechJebModuleRendezvousAutopilotWindow`:
`if (GUILayout.Button(...)) autopilot.Users.Add(this);` to engage,
`autopilot.Users.Remove(this);` to disengage. The bridge token replaces `this`.

## 5. Read-back (telemetry)

On the main-thread tick, publish to `ksp/telemetry/mj/rendezvous`:
- `status` (the localized phase string: "Matching planes." / "Circularizing." / "Planning Hohmann
  transfer..." / "Within Nm: matching velocities." / **"Successful rendezvous"**) - this is the
  primary progress signal; dashboards key "done" off the success string.
- `enabled` = autopilot `Enabled` (false again after success, since `Drive` calls `Users.Clear()`).
- `distance_m` = `Core.Target.Distance`, `rel_velocity_ms` = `Core.Target.RelativeVelocity.magnitude`
  - the two numbers that define the end-state guarantee.
- optional: `Core.Node` executor state (02 section 5 `States` enum) while a plotted node is burning.

## 6. End-state guarantee (what "matched" means)

When the autopilot reports success it has, from `Drive()`:

- `Core.Target.Distance < desiredDistance * 1.05 + 2` (i.e. within ~105% of the requested standoff
  plus 2 m), **and**
- `Core.Target.RelativeVelocity.magnitude < 1` m/s,

at which point it sets `status = "Successful rendezvous"`, calls `Core.Thrust.ThrustOff()`, and
`Users.Clear()` (self-disengage). **"Matched" therefore = co-orbiting the target: essentially the
same orbit, holding station ~`desiredDistance` m away with relative velocity under 1 m/s.** It is a
station-keeping rendezvous, **not** a dock - final docking is a separate capability
(`MechJebModuleDockingAutopilot`, out of scope here).

## 7. Remaining VERIFY (resolve during build)

- **`Users` collection API.** Confirm `Users` is a `UserPool`/`List`-style object exposing
  `Add(object)`/`Remove(object)` instance methods (the GUI calls `autopilot.Users.Add(this)`).
  Resolve `Add`/`Remove` off the runtime type of the `Users` field value, and confirm the module
  flips `Enabled` true after `Add`. (Same token caveat as the executor in 02.)
- **`Core.Target` / `Core.Node` access form.** `get_Node`/`get_Thrust` getters are **absent** -
  reflect these as **fields**. `get_Target` exists but prefer `GetField("Target")` for uniformity.
  Confirm at load that `GetField` returns non-null for `Target`/`Node`/`Thrust`/`Warp`.
- **Same-body guard.** The GUI disables engage when target orbits a different body
  (`Core.Target.TargetOrbit.referenceBody != Orbit.referenceBody`). Enforce this guard in the bridge
  before `Users.Add`; decide UX for cross-body (likely nack with "transfer to target's body first").
- **`maxPhasingOrbits` floor.** `Drive()` does `Math.Max(maxPhasingOrbits, 5)` - inputs below 5 are
  ignored. Document that `max_phasing_orbits < 5` has no effect (don't promise tighter phasing).
- **`EditableDouble.val` write.** Same as SmartASS/02 - `val` is a field, no `set_val`. If a future
  MechJeb makes it a property, the shared `SetEditable` helper should try property-then-field.
- **Success-string localization.** Read-back keys "done" off `status`. The string is localized
  (`#MechJeb_RZauto_statu1`); if the bridge must detect success language-independently, instead
  detect `Enabled` going false **after** having been engaged AND `Distance < desiredDistance*1.05+2`
  AND `RelVel.magnitude < 1`, rather than string-matching "Successful rendezvous".
- **Fallback op-chain only if needed.** The `plane`/`transfer`/`kill_rel_vel` chain is fully
  verified present but unbuilt; if ever required, implement per `02-maneuver-node.md` (note its
  `transfer` = `OperationGeneric`, and `MatchOrbit` stays omitted).
