# Maneuver Node Exposure Spec (MechJeb2 via reflection)

Phase-0 deliverable for the MQTT -> KSPBridge -> reflect-into-MechJeb control route.
Covers two modules: **Maneuver Planner** (node CREATION via the `Operation*` family) and
**Node Executor** (node EXECUTION). Every member below was confirmed present (or flagged absent)
as a string in the **installed** binary at
`C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\GameData\MechJeb2\Plugins\MechJeb2.dll`
(Apr 19 2026 build, MechJebLib-era). Member names also cross-checked against MechJeb2 `dev` source
(`MechJeb2/Maneuver/Operation*.cs`, `MechJebModuleManeuverPlanner.cs`, `MechJebModuleNodeExecutor.cs`).

The reflection access path (Vessel -> MechJebCore -> module) is defined in
[`00-smartass.md` section 1](./00-smartass.md). Reuse the same cached `_coreType` /
`GetComputerModule<T>()` plumbing; everything here hangs off the same `MechJebCore`.

> **IMPORTANT - dev vs your DLL drift:** the node creators are individual `Operation` subclasses, NOT
> a node-editor enum like SmartASS. The set of operations is discovered by reflection at load. Several
> recent dev additions are **absent** in your installed build - see the drift table. Notably the
> "Hohmann / bi-impulsive transfer" operation's class is **`OperationGeneric`** (the file is
> `OperationTransfer.cs`, but `OperationTransfer` is NOT a type) and "stationary orbit"
> (`OperationStationaryOrbit`) does not exist in your DLL at all.

## 0. Verification status (against your DLL)

### Core types & methods

| Member | Type | In your DLL |
|---|---|---|
| `MechJebModuleManeuverPlanner` | DisplayModule | yes |
| `MechJebModuleNodeExecutor` | ComputerModule | yes |
| `MechJebModuleTargetController` | ComputerModule (target ctx for ops) | yes |
| `Operation` (abstract base) | base class | yes |
| `Operation.GetAvailableOperations()` | static `Operation[]` factory | yes |
| `Operation.MakeNodes(o, ut, target)` | `List<ManeuverParameters>?` (public wrapper) | yes |
| `Operation.MakeNodesImpl(...)` | protected abstract (the real impl) | yes |
| `Operation.DoParametersGUI(...)` | abstract (GUI; not needed for bridge) | yes |
| `Operation.GetName()` / `GetErrorMessage()` | string accessors | yes |
| `Operation.Draggable` | bool | yes |
| `ManeuverParameters` (`dV` Vector3d, `UT` double) | result struct | yes |
| `TimeSelector` | per-op burn-time chooser | yes |
| `TimeReference` (enum) | when-to-burn | yes |
| `TimeSelector.ComputeManeuverTime(o, ut, target)` | double | yes |
| `Vessel.PlaceManeuverNode(o, dV, UT)` | stock - places the node | yes |
| `Vessel.RemoveAllManeuverNodes()` | stock - clears nodes | yes |

### Node Executor members

| Member | Type | In your DLL |
|---|---|---|
| `ExecuteOneNode(object controller)` | method (burn next node) | yes |
| `ExecuteAllNodes(object controller)` | method (burn all nodes) | yes |
| `Abort()` | method (stop + release) | yes |
| `Autowarp` | bool (auto time-warp to node) | yes |
| `RCSOnly` | bool (burn on RCS only) | yes |
| `KillRollRotation` | bool | yes |
| `LeadTime` | `EditableDouble` (sec before ignition; default 3) | yes |
| `Enabled` / `Users` | ComputerModule activation state | yes |
| `States` (enum: WARPALIGN, LEAD, BURN, IDLE) | public run state (read-back) | yes |

### Operation classes (the node creators)

| Class | File | In your DLL |
|---|---|---|
| `OperationCircularize` | OperationCircularize.cs | yes |
| `OperationApoapsis` | OperationApoapsis.cs | yes |
| `OperationPeriapsis` | OperationPeriapsis.cs | yes |
| `OperationEllipticize` | OperationEllipticize.cs | yes |
| `OperationInclination` | OperationInclination.cs | yes |
| `OperationPlane` | OperationPlane.cs | yes |
| `OperationGeneric` (Hohmann / bi-impulsive transfer) | OperationTransfer.cs | yes |
| `OperationInterplanetaryTransfer` | OperationInterplanetaryTransfer.cs | yes |
| `OperationAdvancedTransfer` (porkchop) | OperationAdvancedTransfer.cs | yes |
| `OperationLambert` (intercept at time) | OperationLambert.cs | yes |
| `OperationKillRelVel` (match velocities) | OperationKillRelVel.cs | yes |
| `OperationResonantOrbit` | OperationResonantOrbit.cs | yes |
| `OperationLongitude` | OperationLongitude.cs | yes |
| `OperationMoonReturn` | OperationMoonReturn.cs | yes |
| `OperationCourseCorrection` | OperationCourseCorrection.cs | yes |
| `OperationEccentricity` | OperationEccentricity.cs | yes |
| `OperationLan` (shift LAN) | OperationLan.cs | yes |
| `OperationSemiMajor` | OperationSemiMajor.cs | yes |
| `OperationTransfer` (type name) | - | **NO - class is `OperationGeneric`, not this** |
| `OperationStationaryOrbit` | OperationStationary.cs | **NO - dev-only, absent in your build** |

### Drift / absent members (do NOT use against this DLL)

| Member | Where (dev) | Status in your DLL |
|---|---|---|
| `OperationTransfer` (as a type) | transfer | **absent** - the class is `OperationGeneric` |
| `OperationStationaryOrbit` | stationary orbit | **absent** - feature not in this build |
| `MatchOrbit` | `OperationGeneric` field | **absent** - newer dev field; omit it |
| `InclinationFlag` | `OperationMoonReturn` / `OperationCourseCorrection` toggle | **absent** - omit; Inclination always applied (see VERIFY) |
| `set_val` | EditableDouble accessor | **absent** - `val`/`Val` is a field, not a property (same as SmartASS) |

Everything else in this doc verified **PRESENT** in your DLL.

## 1. Reflection access path (delta over 00-smartass.md)

```
MechJebCore core    -> (same as 00-smartass.md section 1)
planner             -> core.GetComputerModule<MechJebModuleManeuverPlanner>()    // optional; see note
nodeExecutor        -> core.GetComputerModule<MechJebModuleNodeExecutor>()       // for execute/abort
target ctrl         -> core.GetComputerModule<MechJebModuleTargetController>()   // pass to MakeNodes
operations[]        -> (Operation[]) typeof(Operation)
                        .GetMethod("GetAvailableOperations").Invoke(null,null)   // static factory
```

You do **not** need the planner DisplayModule to create a node. The clean reflection path is:

1. Call the static `Operation.GetAvailableOperations()` once -> get an `Operation[]`.
2. Index/identify the operation you want by its concrete `Type.Name`
   (e.g. `op.GetType().Name == "OperationCircularize"`). Cache a `name -> Operation` map.
   (`GetName()` returns a localized GUI string - match on the **type name**, not GetName().)
3. Set the operation's public param fields (see section 4) and its `TimeSelector`.
4. Call `op.MakeNodes(orbit, UT, targetController)` -> `List<ManeuverParameters>` (may be null on error).
5. For each result, call stock `Vessel.PlaceManeuverNode(orbit, mp.dV, mp.UT)`.

`orbit` = `FlightGlobals.ActiveVessel.orbit` and `UT` = `Planetarium.GetUniversalTime()` for a node off
the current orbit. (To chain after an existing node, use the last node's `nextPatch` / `UT`, exactly as
the planner's `WindowGUI` does.) Resolve and **cache** all `Type`/`FieldInfo`/`MethodInfo` once at scene
load; null lookup => MechJeb absent => feature no-ops (soft dependency).

## 2. The command contract

### Create (`ksp/cmd/mj/node/create`)
Pick the `Operation` by name, set its fields + `TimeSelector` (time reference + any lead/altitude),
call **`MakeNodes(o, UT, target)`**, then `PlaceManeuverNode` each returned `ManeuverParameters`.
`MakeNodes` catches its own `OperationException` and returns **null** on failure (read
`op.GetErrorMessage()` for the reason) - guard the null. Target-relative operations (transfer, plane,
lambert, killrelvel) throw/return-null with no selected target.

### Execute (`ksp/cmd/mj/node/execute`)
On `MechJebModuleNodeExecutor`: set options (`Autowarp`, `RCSOnly`, `KillRollRotation`, `LeadTime.Val`)
then call **`ExecuteOneNode(controller)`** or **`ExecuteAllNodes(controller)`**. To stop, call
**`Abort()`**. The `controller` arg is any object used as the module's "user" token (the executor adds
it to `Users` to stay enabled). Pass a stable singleton (e.g. the bridge module instance, or the
`MechJebModuleManeuverPlanner` instance as the GUI does). There is **no separate tolerance %**; the burn
terminates by angle-past-node (stock) - `LeadTime` (sec) is the only timing knob.

## 3. MQTT command schema

Two topics: one to create a node, one to execute/abort.

### 3a. Create - `ksp/cmd/mj/node/create`

```
topic: ksp/cmd/mj/node/create

{"op":"circularize","time_ref":"apoapsis"}
{"op":"apoapsis","new_apoapsis_km":250,"time_ref":"periapsis"}
{"op":"periapsis","new_periapsis_km":80,"time_ref":"apoapsis"}
{"op":"ellipticize","new_apoapsis_km":300,"new_periapsis_km":120,"time_ref":"x_from_now","lead_s":60}
{"op":"inclination","new_inclination_deg":30,"time_ref":"eq_ascending"}
{"op":"transfer","time_ref":"computed","capture":true,"plan_capture":true,"coplanar":false}
{"op":"interplanetary","wait_for_window":true}
{"op":"resonant","numerator":2,"denominator":3,"time_ref":"apoapsis"}
{"op":"moon_return","periapsis_km":100,"inclination_deg":-90,"use_inclination":true}
{"op":"lambert","intercept_interval_s":3600,"lead_s":120}
{"op":"kill_rel_vel","time_ref":"closest_approach"}
{"op":"semimajor","new_sma_km":900,"time_ref":"apoapsis"}
{"op":"eccentricity","new_eccentricity":0.0,"time_ref":"periapsis"}
{"op":"course_correction","periapsis_km":200,"intercept_distance_km":200}
{"op":"longitude","time_ref":"apoapsis"}
{"op":"lan","time_ref":"apoapsis"}
```

### 3b. Execute - `ksp/cmd/mj/node/execute`

```
topic: ksp/cmd/mj/node/execute

{"action":"one"}
{"action":"all","autowarp":true,"rcs_only":false,"kill_roll":true,"lead_s":3}
{"action":"one","autowarp":false}
{"action":"abort"}
```

### Operation table (`op` -> class -> params)

| MQTT `op` | Operation class | Settable params (field) | Target req'd |
|---|---|---|---|
| `circularize` | `OperationCircularize` | (none) | no |
| `apoapsis` | `OperationApoapsis` | `new_apoapsis_km` (`NewApA`) | no |
| `periapsis` | `OperationPeriapsis` | `new_periapsis_km` (`NewPeA`) | no |
| `ellipticize` | `OperationEllipticize` | `new_apoapsis_km` (`NewApA`), `new_periapsis_km` (`NewPeA`) | no |
| `inclination` | `OperationInclination` | `new_inclination_deg` (`NewInc`) | no |
| `plane` | `OperationPlane` | (none; uses target) | **yes** |
| `transfer` | `OperationGeneric` | `capture`(`Capture`), `plan_capture`(`PlanCapture`), `coplanar`(`Coplanar`), `lag_s`(`LagTime`) | **yes** |
| `interplanetary` | `OperationInterplanetaryTransfer` | `wait_for_window` (`WaitForPhaseAngle`) | **yes** |
| `advanced_transfer` | `OperationAdvancedTransfer` | `max_arrival_time_s` (`maxArrivalTime`) + porkchop (see VERIFY) | **yes** |
| `lambert` | `OperationLambert` | `intercept_interval_s` (`InterceptInterval`) | **yes** |
| `kill_rel_vel` | `OperationKillRelVel` | (none) | **yes** |
| `resonant` | `OperationResonantOrbit` | `numerator`(`ResonanceNumerator`), `denominator`(`ResonanceDenominator`) | no |
| `longitude` | `OperationLongitude` | (none; sets `target.targetLongitude`) | no |
| `lan` | `OperationLan` | (none; uses `target.targetLongitude` as LAN) | no |
| `moon_return` | `OperationMoonReturn` | `periapsis_km`(`Periapsis`), `inclination_deg`(`Inclination`), `use_inclination`(`InclinationFlag`*) | no |
| `course_correction` | `OperationCourseCorrection` | `periapsis_km`(`Periapsis`), `inclination_deg`(`Inclination`), `intercept_distance_km`(`InterceptDistance`) | **yes** |
| `eccentricity` | `OperationEccentricity` | `new_eccentricity` (`NewEcc`) | no |
| `semimajor` | `OperationSemiMajor` | `new_sma_km` (`NewSma`) | no |

\* `InclinationFlag` is **absent in your DLL** - see drift table; treat `use_inclination` as VERIFY.

Every operation also carries a `TimeSelector`. The `time_ref` key maps to its `TimeReference` enum
(uppercased), and is only honored for ops whose allowed set includes it (see section 4 table).

### Parameter reference

| JSON key | MechJeb field | Type / units | Editable type | Applies to |
|---|---|---|---|---|
| `new_apoapsis_km` | `NewApA` | km (stored x1000 m) | `EditableDoubleMult` | apoapsis, ellipticize |
| `new_periapsis_km` | `NewPeA` | km | `EditableDoubleMult` | periapsis, ellipticize |
| `new_inclination_deg` | `NewInc` | deg | `EditableDouble` | inclination |
| `new_sma_km` | `NewSma` | km | `EditableDoubleMult` | semimajor |
| `new_eccentricity` | `NewEcc` | dimensionless | `EditableDoubleMult` | eccentricity |
| `numerator` / `denominator` | `ResonanceNumerator` / `ResonanceDenominator` | int | `EditableInt` | resonant |
| `periapsis_km` | `Periapsis` | km | `EditableDoubleMult` | moon_return, course_correction |
| `inclination_deg` | `Inclination` | deg | `EditableDouble` | moon_return, course_correction |
| `use_inclination` | `InclinationFlag`* | bool | bool | moon_return, course_correction |
| `intercept_distance_km` | `InterceptDistance` | km | `EditableDoubleMult` | course_correction |
| `intercept_interval_s` | `InterceptInterval` | sec | `EditableTime` | lambert |
| `lag_s` | `LagTime` | sec | `EditableDouble` | transfer |
| `capture` / `plan_capture` / `coplanar` | `Capture` / `PlanCapture` / `Coplanar` | bool | bool | transfer |
| `wait_for_window` | `WaitForPhaseAngle` | bool | bool | interplanetary |
| `max_arrival_time_s` | `maxArrivalTime` | sec | `EditableTime` | advanced_transfer |
| `time_ref` | `TimeSelector._currentTimeRef` | enum index (see note) | int | most ops |
| `lead_s` (create) | `TimeSelector.LeadTime` | sec (only for `x_from_now`) | `EditableTime` | most ops |
| `alt_km` (create) | `TimeSelector.CircularizeAltitude` | km (only for `altitude`) | `EditableDoubleMult` | most ops |
| `autowarp` | `MechJebModuleNodeExecutor.Autowarp` | bool | bool | execute |
| `rcs_only` | `RCSOnly` | bool | bool | execute |
| `kill_roll` | `KillRollRotation` | bool | bool | execute |
| `lead_s` (execute) | `MechJebModuleNodeExecutor.LeadTime` | sec | `EditableDouble` | execute |

### `TimeReference` enum (when to burn) - all PRESENT in your DLL

```
COMPUTED, X_FROM_NOW, APOAPSIS, PERIAPSIS, ALTITUDE,
EQ_ASCENDING, EQ_DESCENDING, EQ_NEAREST_AD, EQ_HIGHEST_AD,
REL_ASCENDING, REL_DESCENDING, REL_NEAREST_AD, REL_HIGHEST_AD,
CLOSEST_APPROACH
```

**Each operation only allows a SUBSET** (its `_timeReferences` array). `_currentTimeRef` is an **index
into that op's allowed array, not the global enum value.** So you cannot blindly set the enum - you must
map the requested `time_ref` to the index within that operation's allowed list. The allowed lists:

| Operation | Allowed TimeReferences (in order; index 0..n) |
|---|---|
| circularize | APOAPSIS, PERIAPSIS, X_FROM_NOW, ALTITUDE |
| apoapsis | PERIAPSIS, APOAPSIS, X_FROM_NOW, ALTITUDE, EQ_DESCENDING, EQ_ASCENDING |
| periapsis | APOAPSIS, PERIAPSIS, X_FROM_NOW, ALTITUDE |
| ellipticize | APOAPSIS, X_FROM_NOW, ALTITUDE |
| inclination | EQ_HIGHEST_AD, EQ_NEAREST_AD, EQ_ASCENDING, EQ_DESCENDING, X_FROM_NOW |
| plane | REL_HIGHEST_AD, REL_NEAREST_AD, REL_ASCENDING, REL_DESCENDING |
| transfer (`OperationGeneric`) | COMPUTED, PERIAPSIS, APOAPSIS, X_FROM_NOW, ALTITUDE, EQ_DESCENDING, EQ_ASCENDING, REL_NEAREST_AD, REL_ASCENDING, REL_DESCENDING, CLOSEST_APPROACH |
| lambert | X_FROM_NOW |
| kill_rel_vel | CLOSEST_APPROACH, X_FROM_NOW |
| resonant | APOAPSIS, PERIAPSIS, X_FROM_NOW, ALTITUDE |
| longitude / lan | APOAPSIS, PERIAPSIS |
| interplanetary / moon_return / advanced_transfer | (no TimeSelector - own scheduling) |

Reflection helper: read the op's private `_timeSelector` field (a `TimeSelector`), read its private
`_allowedTimeRef` (`TimeReference[]`), find the index whose value == requested enum, set the public
`_currentTimeRef` to that index. If not found, leave default (index 0) and report.

## 4. Reflection mechanics (the gotchas)

1. **Operations are types, not enum values.** Get them from the static factory
   `Operation.GetAvailableOperations()`; identify by `GetType().Name`. `GetName()` is a *localized GUI
   label* and is not stable across languages - never match on it.

2. **`MakeNodes` returns null on failure, doesn't throw.** The public `MakeNodes` wraps
   `MakeNodesImpl` in try/catch, stores the message in `ErrorMessage`, and returns null. Always
   null-check, then read `op.GetErrorMessage()` and surface it on a telemetry/ack topic.

3. **`EditableDouble` / `EditableDoubleMult` / `EditableInt` / `EditableTime`** - same as SmartASS:
   the numeric backing is a **field** (`val`, also exposed as property-like `Val`), NOT a `set_val`
   accessor (`set_val` confirmed **absent**). Get the editable instance from the op's field, then set
   its `val`. **Unit gotcha:** `EditableDoubleMult` stores in base units with a multiplier - the km
   fields (`NewApA`, `NewPeA`, `NewSma`, `Periapsis`, `InterceptDistance`) use mult=1000, so set `val`
   to the value **in metres** (e.g. 250 km -> `val = 250000`), or set the `.Text` to "250". Match the
   GUI: GUI shows km, stores metres.

4. **`_currentTimeRef` is an index into the op-specific allowed array**, not the global `TimeReference`
   value (see section 3 table + helper). Setting the wrong index silently burns at the wrong reference.

5. **Place the node yourself.** `MakeNodes` does NOT touch the flight plan - it just returns
   `(dV, UT)` pairs. You must call stock `Vessel.PlaceManeuverNode(orbit, dV, UT)` for each. Multi-node
   results happen (transfer with `PlanCapture` -> 2 nodes). To replace instead of append, remove the
   last node first (or `Vessel.RemoveAllManeuverNodes()` to clear).

6. **Executor `controller`/`Users` token.** `ExecuteOneNode` / `ExecuteAllNodes` take an `object`
   added to the module's `Users`. Use one stable token for the lifetime of the bridge; `Abort()`
   clears `Users` and deactivates attitude+thrust. Don't pass a throwaway each call.

### C# sketch (cached lookups omitted for brevity)

```csharp
// CREATE
object CreateNode(JObject cmd)
{
    Vessel v = FlightGlobals.ActiveVessel;
    Orbit  o = v.orbit;
    double UT = Planetarium.GetUniversalTime();

    object op = _opByName[cmd["op"].ToString()];            // gotcha #1: matched on Type.Name
    if (op == null) return Nack("unknown op");

    // set params (gotcha #3: editable .val; metres for *_km mult fields)
    switch (cmd["op"].ToString())
    {
        case "apoapsis":
            SetEditable(op, "NewApA", (double)cmd["new_apoapsis_km"] * 1000.0); break;
        case "inclination":
            SetEditable(op, "NewInc", (double)cmd["new_inclination_deg"]); break;
        case "resonant":
            SetEditable(op, "ResonanceNumerator",   (int)cmd["numerator"]);
            SetEditable(op, "ResonanceDenominator", (int)cmd["denominator"]); break;
        case "transfer":
            SetBool(op, "Capture",     cmd.Value<bool?>("capture")      ?? true);
            SetBool(op, "PlanCapture", cmd.Value<bool?>("plan_capture") ?? true);
            SetBool(op, "Coplanar",    cmd.Value<bool?>("coplanar")     ?? false);
            break;
        // ...other ops...
    }

    if (cmd["time_ref"] != null) SetTimeRef(op, cmd["time_ref"].ToString().ToUpper()); // gotcha #4
    if (cmd["lead_s"]   != null) SetEditable(GetTimeSelector(op), "LeadTime", (double)cmd["lead_s"]);

    object target = _core_GetComputerModule_TargetController();
    var nodes = (System.Collections.IList)_mMakeNodes.Invoke(op, new[]{ o, (object)UT, target }); // gotcha #2
    if (nodes == null) return Nack(_mGetErrorMessage.Invoke(op, null) as string);

    foreach (var mp in nodes) {                            // gotcha #5: place each node
        Vector3d dV = (Vector3d)_fDV.GetValue(mp);
        double   ut = (double)  _fUT.GetValue(mp);
        v.PlaceManeuverNode(o, dV, ut);
    }
    return Ack(nodes.Count);
}

// EXECUTE
void ExecuteNode(JObject cmd, object exec /* MechJebModuleNodeExecutor */)
{
    string action = cmd["action"].ToString();
    if (action == "abort") { _mAbort.Invoke(exec, null); return; }

    if (cmd["autowarp"]  != null) _fAutowarp.SetValue(exec, (bool)cmd["autowarp"]);
    if (cmd["rcs_only"]  != null) _fRcsOnly.SetValue(exec, (bool)cmd["rcs_only"]);
    if (cmd["kill_roll"] != null) _fKillRoll.SetValue(exec, (bool)cmd["kill_roll"]);
    if (cmd["lead_s"]    != null) SetEditable(exec, "LeadTime", (double)cmd["lead_s"]); // gotcha #6 token below

    var m = action == "all" ? _mExecuteAllNodes : _mExecuteOneNode;
    m.Invoke(exec, new object[]{ _bridgeUserToken });      // stable Users token
}
```

## 5. Read-back (optional telemetry)

On the main-thread tick, publish to `ksp/telemetry/mj/node`:
- node count = `Vessel.patchedConicSolver.maneuverNodes.Count`
- next node `UT`, remaining dV = `node.GetBurnVector(orbit).magnitude` (PRESENT),
  and `NextNodeBurnTime()` / `NextNodeCountdown()` (executor `ValueInfoItem` string helpers).
- executor `State` (`States` enum: WARPALIGN / LEAD / BURN / IDLE) so the dashboard shows burn phase,
  plus `Enabled`.
- last-create ack/error (the `GetErrorMessage()` string) so a failed `MakeNodes` is visible.

## 6. Remaining VERIFY (resolve during build)

- **`InclinationFlag` absent in your DLL.** `moon_return` / `course_correction` expose an inclination
  toggle (`InclinationFlag`) in dev, but that field string is NOT in your build. Either (a) the field
  is named differently in this build, or (b) the toggle predates this and inclination is always applied
  when set. Dump the actual field names via reflection (`op.GetType().GetFields()`) on first load and
  confirm before wiring `use_inclination`. Until then, treat moon_return inclination as always-on
  (set `Inclination`, omit the flag).
- **`MatchOrbit` absent** - the dev `OperationGeneric` "Match orbit" toggle isn't in your build. Drop
  `match_orbit` from the transfer schema for now; re-add if a future MechJeb adds the field.
- **`OperationStationaryOrbit` / `OperationTransfer` (type) absent** - don't expose a `stationary` op;
  use `op:"transfer"` -> `OperationGeneric`. Re-enumerate `GetAvailableOperations()` at runtime and
  build the `name->op` map from what's actually present, so a DLL upgrade auto-picks up new ops.
- **`OperationAdvancedTransfer` porkchop params** - it runs a `TransferCalculator`/porkchop solver with
  its own private `Mode` enum and a `maxArrivalTime`; the full settable surface wasn't enumerated here.
  If interplanetary porkchop transfers are needed, decompile `OperationAdvancedTransfer` for the
  selection fields. For now prefer `interplanetary` (`OperationInterplanetaryTransfer`, simple) which is
  fully covered.
- **`_currentTimeRef` index mapping** - confirm at runtime by reading each op's private
  `_timeSelector._allowedTimeRef` array (both fields confirmed present) and building the
  requested-enum -> index map; don't hardcode the index tables above without a runtime cross-check.
- **EditableDoubleMult units** - confirm each km field's multiplier is 1000 at runtime (read the mult)
  rather than trusting the source default, then set `val` in metres (or just set `.Text` in km).
- **Executor controller token** - confirm `Users` is a `List<object>`-style collection that accepts an
  arbitrary token; the GUI passes the `MechJebModuleManeuverPlanner` instance. A stable bridge
  singleton should work, but verify the module stays enabled across ticks (read `Enabled`).
