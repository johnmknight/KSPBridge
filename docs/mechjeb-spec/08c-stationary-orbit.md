# One-Click Stationary (Synchronous) Orbit (MechJeb2 via reflection)

Phase-0 deliverable for the MQTT -> KSPBridge -> reflect-into-MechJeb control route.
This capability is **bridge-side orchestration**: it computes the synchronous altitude itself and
drives **only the maneuver `Operation*` family that already exists** in the installed binary - it does
**NOT** use the dev-only `OperationStationaryOrbit` (absent in this build).

Confirmed against the **installed** binary at
`C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\GameData\MechJeb2\Plugins\MechJeb2.dll`
(**FileVersion `2.15.2.0`**, PVG-era; assembly version `2.5.1.0`). Every member used below was checked
with `grep -aqF "<name>" <dll>` -> present/absent.

The reflection access path (Vessel -> MechJebCore -> module), the `Operation` factory, `MakeNodes` ->
`PlaceManeuverNode` flow, the `TimeSelector`/`_currentTimeRef`-index gotcha, the `EditableDoubleMult`
km/m unit gotcha, and the Node Executor (`ExecuteAllNodes`/`Abort`) are all defined in
[`02-maneuver-node.md`](./02-maneuver-node.md). **This doc reuses that plumbing verbatim** and only adds
the synchronous-altitude math + the fixed two-node op sequence. The MechJebCore access path itself is in
[`00-smartass.md` section 1](./00-smartass.md).

> **Why not `OperationStationaryOrbit`?** That class (file `OperationStationary.cs`) is dev-branch only.
> Confirmed **absent** in this DLL: both `OperationStationaryOrbit` and `OperationStationary` return no
> match. So "stationary orbit" must be synthesized from primitives that *are* present.

## 0. Verification status (against your DLL, FileVersion 2.15.2.0)

| Member | Type | In your DLL |
|---|---|---|
| `OperationApoapsis` | Operation (set new apoapsis) | **yes** |
| `OperationCircularize` | Operation (circularize at time-ref) | **yes** |
| `OperationEllipticize` | Operation (set ApA+PeA) - fallback path | **yes** |
| `OperationSemiMajor` | Operation (set SMA directly) - alt path | **yes** |
| `NewApA` | `EditableDoubleMult` (km field, mult 1000) | **yes** |
| `NewPeA` | `EditableDoubleMult` (km field, mult 1000) | **yes** |
| `NewSma` | `EditableDoubleMult` (km field, mult 1000) | **yes** |
| `Operation.GetAvailableOperations()` | static factory | **yes** |
| `Operation.MakeNodes(o, ut, target)` | `List<ManeuverParameters>?` | **yes** |
| `ManeuverParameters` (`dV`, `UT`) | result struct | **yes** |
| `TimeSelector` / `_timeSelector` / `_allowedTimeRef` / `_currentTimeRef` | burn-time chooser + index | **yes** |
| `TimeReference` members `APOAPSIS` `PERIAPSIS` `X_FROM_NOW` `ALTITUDE` | enum | **yes** |
| `Vessel.PlaceManeuverNode(o, dV, UT)` | stock - places node | **yes** |
| `MechJebModuleNodeExecutor` / `ExecuteAllNodes` / `Abort` | executor (auto-burn) | **yes** |
| `MechJebModuleTargetController` | target ctx for `MakeNodes` | **yes** |
| `EditableDoubleMult` + `multiplier` | km/m mult holder | **yes** |
| `set_val` | EditableDouble accessor | **NO - `val`/`Val` is a field, not a property** |
| `OperationStationaryOrbit` / `OperationStationary` | dev stationary-orbit op | **NO - absent, do not use** |

`CelestialBody.gravParameter` and `CelestialBody.rotationPeriod` are stock KSP (present); not MechJeb.

## 1. Synchronous-altitude math (bridge-side)

Synchronous orbit = orbital period equals the body's sidereal rotation period, so the craft returns to
the same point over the surface each rotation. From Kepler's third law (`T = 2*pi*sqrt(a^3/mu)`), solve
for the semi-major axis:

```
a_sync   = cbrt( mu * T^2 / (4 * pi^2) )
mu       = body.gravParameter        // m^3/s^2  (stock CelestialBody)
T        = body.rotationPeriod       // seconds, sidereal (stock CelestialBody)
body     = FlightGlobals.ActiveVessel.orbit.referenceBody   // the body the craft ORBITS
alt_sync = a_sync - body.Radius      // metres above sea level (target circular altitude)
```

`alt_sync` is the **circular** altitude we want both apoapsis and periapsis to reach. For Kerbin
(`mu = 3.5316e12`, `T = 21549.425 s`, `R = 600000 m`) this yields `a_sync ~= 3.4687e6 m`,
`alt_sync ~= 2.8687e6 m` (~2868.75 km) - the canonical keostationary altitude, a useful self-check.

Guards (compute, then refuse with a clear nack rather than placing a garbage node):
- `T <= 0` (tidally-locked / sun edge cases) or non-finite -> nack "body has no usable rotation period".
- `alt_sync <= body.Atmosphere top` (or `< current PeA` by a lot) -> warn; the synchronous orbit may be
  below a usable altitude (won't happen for stock bodies, can for modded tiny/fast bodies).
- Craft must currently be in a closed orbit around `body` (`orbit.eccentricity < 1`, on rails / in
  flight). If sub-orbital, nack.

### The inclination caveat (synchronous != stationary)

A **synchronous** orbit only fixes the *period*. To be truly **stationary** (geo/keo-stationary - hovers
over ONE fixed lat/long) the orbit must also be **equatorial (inclination 0)** AND circular; otherwise
the ground track traces a figure-eight / analemma centered on a longitude, drifting north-south by
+/- inclination each period. This capability delivers the **circular synchronous** orbit (period +
roundness). It does **NOT** zero inclination. If the caller wants true stationary, a separate
`OperationInclination` node (`new_inclination_deg: 0`, time_ref `EQ_*`) must be planned and burned first
(or after) - see [`02-maneuver-node.md`](./02-maneuver-node.md) `op:"inclination"`. The optional
`longitude` param (below) is likewise *not* enforced by these two nodes - it is advisory metadata for a
follow-on `OperationLongitude`/phasing step and is documented as VERIFY.

## 2. Chosen op sequence (and why)

**Primary path - raise apoapsis to sync, then circularize at apoapsis (two nodes):**

1. **`OperationApoapsis`** with `NewApA.val = alt_sync` (metres; see unit gotcha), `time_ref` set to the
   index for **`PERIAPSIS`** in its allowed array. -> node 1 burns at the **current periapsis** to lift
   apoapsis to `alt_sync`. (Burning the apsis-raise at periapsis is the cheapest, and leaves the new
   apoapsis exactly at `alt_sync`.)
2. **`OperationCircularize`** with `time_ref` index for **`APOAPSIS`** in *its* allowed array. ->
   `MakeNodes` is called against the orbit **after node 1** (the `nextPatch`/post-node-1 UT, exactly as
   the planner's `WindowGUI` chains), so node 2 circularizes at the new apoapsis = `alt_sync`. Result:
   circular orbit at synchronous altitude.

**Why this pair over alternatives:**
- `OperationApoapsis` + `OperationCircularize` are the two most universally-present, lowest-parameter
  ops (apoapsis takes one km field; circularize takes none) and exactly mirror the manual "burn at PeA
  to set ApA, then circularize at ApA" that players do by hand. Robust regardless of starting orbit
  shape (works from any closed orbit, low or high).
- **`OperationSemiMajor`** (set `NewSma = a_sync` directly, single node) is present and *tempting* - it
  targets the SMA in one burn. But a single SMA-change burn from a non-circular orbit yields the right
  *period* with the **wrong eccentricity** (still elliptical) - synchronous but not circular, so it does
  NOT give a stationary hover. Use it only if the craft is *already* near-circular. Documented as an
  alternate, not the default.
- **`OperationEllipticize`** (set both `NewApA` and `NewPeA` to `alt_sync` in one op) is present and is a
  clean **single-node fallback** when the craft is already circular-ish near one apsis, but from a
  general orbit it still typically needs a circularize pass. Kept as fallback.

**Decision:** default = the **two-node Apoapsis->Circularize** sequence. It is the most starting-state-
robust and uses the fewest/most-certain parameters.

### Node-2 chaining detail (the one subtlety)

`OperationCircularize.MakeNodes` must run against the orbit **as it will be after node 1**, not the live
orbit, or it will circularize at the *current* apoapsis. Follow the same chaining the planner uses:
take the patched-conics solver's last node, use its `nextPatch` as the orbit and its `UT` as the base
time for the circularize `MakeNodes` call. Equivalent to: place node 1, read
`vessel.patchedConicSolver.maneuverNodes[last]`, then
`circ.MakeNodes(lastNode.nextPatch, lastNode.UT, target)`. This is the same `nextPatch` pattern already
described in [`02-maneuver-node.md` section 1](./02-maneuver-node.md).

## 3. The command contract

One topic. The bridge:
1. resolves `body = activeVessel.orbit.referenceBody`, computes `a_sync`, `alt_sync` (section 1),
2. runs guards (refuse + nack on failure),
3. clears existing nodes (`Vessel.RemoveAllManeuverNodes()`) unless told to append,
4. plans **node 1** (`OperationApoapsis`, `NewApA = alt_sync`, time_ref `PERIAPSIS`) -> `MakeNodes` ->
   `PlaceManeuverNode`,
5. plans **node 2** (`OperationCircularize`, time_ref `APOAPSIS`) against the post-node-1 patch ->
   `MakeNodes` -> `PlaceManeuverNode`,
6. if `auto_execute` (default false): on `MechJebModuleNodeExecutor`, set options then call
   `ExecuteAllNodes(token)` (see [`02-maneuver-node.md` 3b](./02-maneuver-node.md)); else leave the two
   nodes for the player / a separate `ksp/cmd/mj/node/execute {"action":"all"}`.
7. ack with the computed `alt_sync_km`, both node dVs/UTs, and the inclination-not-zeroed caveat flag.

Each `MakeNodes` may return **null** on failure (read `op.GetErrorMessage()`); guard and nack.

## 4. MQTT schema

```
topic: ksp/cmd/mj/stationary_orbit

{}                                                  // plan the two nodes, do not burn
{"auto_execute": true}                              // plan + ExecuteAllNodes
{"auto_execute": true, "autowarp": true, "lead_s": 3}
{"longitude": -75.0}                                // advisory target longitude (VERIFY - see below)
{"append": true}                                    // don't clear existing nodes first
```

### Params

| JSON key | Meaning | Default | Notes |
|---|---|---|---|
| `auto_execute` | after planning, run `MechJebModuleNodeExecutor.ExecuteAllNodes(token)` | `false` | burns both nodes |
| `autowarp` | executor `Autowarp` (warp to node) | (executor default) | only when `auto_execute` |
| `rcs_only` | executor `RCSOnly` | `false` | only when `auto_execute` |
| `kill_roll` | executor `KillRollRotation` | `false` | only when `auto_execute` |
| `lead_s` | executor `LeadTime.val` (sec before ignition) | `3` | only when `auto_execute` |
| `longitude` | **advisory** target longitude (deg) for a follow-on phasing step | none | NOT enforced by these 2 nodes - see VERIFY |
| `append` | skip `RemoveAllManeuverNodes()` before planning | `false` | |

### Ack / telemetry (publish to `ksp/telemetry/mj/stationary_orbit`)

```
{ "ok": true, "body": "Kerbin",
  "a_sync_m": 3468751.0, "alt_sync_km": 2868.75,
  "nodes": [ {"ut": ..., "dv": ...}, {"ut": ..., "dv": ...} ],
  "inclination_deg": 6.4, "stationary": false,
  "note": "synchronous + circular; inclination NOT zeroed (true stationary needs inc=0)" }
```

Set `"stationary": (abs(inclination_deg) < 0.1)`. On failure: `{ "ok": false, "error": "<reason>" }`
(reason from the guard, or `op.GetErrorMessage()`).

## 5. Reflection recipe

Reuses the cached lookups from [`02-maneuver-node.md`](./02-maneuver-node.md): `_opByName`
(`Type.Name` -> Operation from `GetAvailableOperations()`), `_mMakeNodes`, `_fDV`/`_fUT` on
`ManeuverParameters`, `SetEditable(op, "Field", metres)` (sets the editable's `val` field; **no
`set_val`**), `SetTimeRef(op, "ENUMNAME")` (maps the requested `TimeReference` to the **index** in that
op's `_timeSelector._allowedTimeRef`), and the executor helpers.

```csharp
void StationaryOrbit(JObject cmd, object target /*TargetController*/, object exec /*NodeExecutor*/)
{
    Vessel v = FlightGlobals.ActiveVessel;
    Orbit  o = v.orbit;
    CelestialBody body = o.referenceBody;

    // --- section 1 math ---
    double mu = body.gravParameter;          // stock
    double T  = body.rotationPeriod;         // stock, sidereal seconds
    if (!(T > 0) || double.IsNaN(mu)) { Nack("body has no usable rotation period"); return; }
    double aSync   = Math.Pow(mu * T * T / (4.0 * Math.PI * Math.PI), 1.0 / 3.0);
    double altSync = aSync - body.Radius;    // metres
    if (o.eccentricity >= 1.0) { Nack("craft not in a closed orbit"); return; }

    if (cmd.Value<bool?>("append") != true) v.RemoveAllManeuverNodes();
    double UT = Planetarium.GetUniversalTime();

    // --- node 1: OperationApoapsis, NewApA = altSync (METRES), burn at PERIAPSIS ---
    object apo = _opByName["OperationApoapsis"];
    SetEditable(apo, "NewApA", altSync);     // gotcha: EditableDoubleMult mult=1000 => set val in METRES
    SetTimeRef(apo, "PERIAPSIS");            // index into apo's _allowedTimeRef
    var n1 = (System.Collections.IList)_mMakeNodes.Invoke(apo, new[]{ o, (object)UT, target });
    if (n1 == null || n1.Count == 0) { Nack(_mGetErrorMessage.Invoke(apo, null) as string); return; }
    foreach (var mp in n1) v.PlaceManeuverNode(o, (Vector3d)_fDV.GetValue(mp), (double)_fUT.GetValue(mp));

    // --- node 2: OperationCircularize at APOAPSIS, planned off the POST-node-1 patch ---
    var nodes = v.patchedConicSolver.maneuverNodes;
    ManeuverNode last = nodes[nodes.Count - 1];
    Orbit  oAfter = last.nextPatch;          // orbit after node 1
    double utAfter = last.UT;
    object circ = _opByName["OperationCircularize"];
    SetTimeRef(circ, "APOAPSIS");
    var n2 = (System.Collections.IList)_mMakeNodes.Invoke(circ, new[]{ oAfter, (object)utAfter, target });
    if (n2 == null || n2.Count == 0) { Nack(_mGetErrorMessage.Invoke(circ, null) as string); return; }
    foreach (var mp in n2) v.PlaceManeuverNode(oAfter, (Vector3d)_fDV.GetValue(mp), (double)_fUT.GetValue(mp));

    // --- optional auto-execute (02-maneuver-node.md 3b) ---
    if (cmd.Value<bool?>("auto_execute") == true) {
        if (cmd["autowarp"]  != null) _fAutowarp.SetValue(exec, (bool)cmd["autowarp"]);
        if (cmd["rcs_only"]  != null) _fRcsOnly.SetValue(exec, (bool)cmd["rcs_only"]);
        if (cmd["kill_roll"] != null) _fKillRoll.SetValue(exec, (bool)cmd["kill_roll"]);
        SetEditable(exec, "LeadTime", cmd.Value<double?>("lead_s") ?? 3.0);
        _mExecuteAllNodes.Invoke(exec, new object[]{ _bridgeUserToken });   // stable Users token
    }

    bool stationary = Math.Abs(o.inclination) < 0.1;
    Ack(body.bodyName, aSync, altSync/1000.0, o.inclination, stationary);
}
```

`SetEditable` / `SetTimeRef` / the cached `FieldInfo`/`MethodInfo` are exactly the helpers from
[`02-maneuver-node.md` section 4](./02-maneuver-node.md). Null lookup => MechJeb absent => no-op
(soft dependency).

## 6. Remaining VERIFY (resolve during build)

- **`EditableDoubleMult` km/m unit for `NewApA`.** The km fields store metres with `multiplier = 1000`
  (GUI shows km, backing `val` is metres). Confirm at runtime by reading `NewApA`'s `multiplier` field
  (`multiplier` string confirmed present in DLL) and set `val = altSync` **in metres** (NOT `altSync/1000`).
  If a build flips this, prefer setting the editable's `.Text` to the km string. This is the single most
  likely off-by-1000 bug - test against Kerbin's known `alt_sync ~= 2868.75 km`.
- **Exact op class names + param field names against the DLL.** `OperationApoapsis`/`OperationCircularize`/
  `NewApA` are confirmed-present strings; confirm at first load via `op.GetType().GetFields()` that
  `OperationApoapsis` actually exposes `NewApA` (vs a renamed field) and that `OperationCircularize`
  takes no params in this build. Build the `_opByName` map from the live `GetAvailableOperations()` so a
  DLL upgrade auto-adapts (and would auto-pick up `OperationStationaryOrbit` if a future build adds it -
  at which point prefer it over this synthesis).
- **`time_ref` index mapping.** `_currentTimeRef` is an index into the **op-specific** `_allowedTimeRef`
  array, not the global `TimeReference` value. Read each op's `_timeSelector._allowedTimeRef` (both
  strings confirmed present) and find the index of `PERIAPSIS` (for apoapsis op) / `APOAPSIS` (for
  circularize op) at runtime. Per [`02-maneuver-node.md`](./02-maneuver-node.md): apoapsis allows
  `PERIAPSIS, APOAPSIS, X_FROM_NOW, ALTITUDE, EQ_DESCENDING, EQ_ASCENDING`; circularize allows
  `APOAPSIS, PERIAPSIS, X_FROM_NOW, ALTITUDE` - cross-check both at load.
- **Node-2 chaining.** Confirm `lastNode.nextPatch` is populated (patched-conics solver must have run a
  tick after `PlaceManeuverNode`). If `nextPatch` is null on the same frame, defer node-2 planning by a
  frame, or recompute apoapsis time off node 1's resulting orbit. Validate node 2's UT lands at the new
  apoapsis (~half a synchronous period after node 1).
- **`longitude` param is advisory only.** These two nodes set period + circularity, NOT ground-track
  longitude. To actually park over a chosen longitude, follow with `OperationLongitude` (present) and/or
  a phasing wait; that orchestration is out of scope here. Until wired, the bridge should echo
  `longitude` back in the ack and set a `"longitude_enforced": false` flag, or reject the param.
- **Inclination not zeroed.** As in section 1's caveat: for true *stationary* (not just synchronous),
  plan/burn an `OperationInclination` (`NewInc = 0`, time_ref `EQ_*`) too. Decide whether one-click
  should optionally chain that (a `"zero_inclination": true` param) - left as a follow-on so the default
  stays the verified two-node sequence.
- **Executor `Users` token.** Same as [`02-maneuver-node.md`](./02-maneuver-node.md): pass one stable
  singleton token to `ExecuteAllNodes`; `Abort()` clears it. Confirm the executor stays `Enabled` across
  ticks for the full two-burn sequence.
