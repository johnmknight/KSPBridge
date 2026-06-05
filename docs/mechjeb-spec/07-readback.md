# Read-back Telemetry Exposure Spec (MechJeb2 -> MQTT)

Phase-0 deliverable for the **reverse** direction: reflect computed flight values *out* of MechJeb2
and **PUBLISH** them to MQTT. This is read-only — no `Engage`, no field writes. Every member below
was confirmed present as a string in the **installed** binary at
`C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\GameData\MechJeb2\Plugins\MechJeb2.dll`
(Apr 19 2026 build, MechJebLib-era; 2,041,344 bytes). Names cross-checked against MechJeb2 `dev`
source: `VesselState.cs`, `MechJebModuleStageStats.cs`, `MechJebLib/FuelFlowSimulation/FuelStats.cs`,
`MechJebModuleLandingPredictions.cs`, `ReentrySimulation.cs`, `MuUtils.cs` (MovingAverage).

> **Headline drift:** `MovingAverage` exposes a **`Value` property (capital V)**, NOT a `value`
> field. The 00-smartass spec's "read `.value`" note is **wrong for this build** — see §4.1.
> `get_Value`/`set_Value` both confirmed in the DLL; lowercase `value` does not exist.

---

## 0. Verification status (against your DLL)

### Modules + plumbing

| Member | Type | In your DLL |
|---|---|---|
| `VesselState` | class (computed flight state) | yes |
| `MechJebModuleStageStats` | ComputerModule | yes |
| `MechJebModuleLandingPredictions` | ComputerModule | yes |
| `GetComputerModule<T>()` | core accessor (generic, via reflection) | yes |
| `RequestUpdate()` | StageStats recompute trigger | yes |
| `MovingAverage` | class in `MuMech` (MuUtils.cs) | yes |
| `MovingAverage.Value` (`get_Value`/`set_Value`) | property, **double** | yes |
| `FuelStats` | struct in `MechJebLib.FuelFlowSimulation` | yes |
| `ReentrySimulation` / `ReentrySimulation.Result` | class + nested result | yes |
| `AbsoluteVector` | struct (Latitude/Longitude/Radius/UT) | yes |

### VesselState computed values

| Member | Type / units | In your DLL |
|---|---|---|
| `speedOrbital` `speedSurface` `speedVertical` `speedSurfaceHorizontal` | `MovingAverage` (m/s) | yes |
| `altitudeASL` `altitudeTrue` | `MovingAverage` (m) | yes |
| `surfaceAltitudeASL` | `double` (m) | yes |
| `altitudeBottom` | `double` property (m; lazy, vessel-collider lowest point) | yes |
| `mass` | `double` (t) | yes |
| `radius` | `double` (m, from body center) | yes |
| `thrustAvailable` | `double` property (kN, forward) | yes |
| `thrustCurrent` | `double` property (kN, forward) | yes |
| `thrustMinimum` | `double` property (kN, forward) | yes |
| `maxThrustAccel` | `double` property (m/s²) | yes |
| `limitedMaxThrustAccel` | `double` property (m/s², GUI-throttle-limited) | yes |
| `throttleFixedLimit` | `float` (0..1) | yes |
| `thrustVectorMaxThrottle` `thrustVectorLastFrame` `thrustVectorMinThrottle` | `Vector3d` (kN) | yes |
| `drag` | `double` (m/s²) | yes |
| `pureDrag` `pureLift` | `double` (m/s²) | yes |
| `areaDrag` | `double` | yes |
| `dragCoef` | `double` | yes |
| `dynamicPressure` | `double` (Pa) — this is Q | yes |
| `maxDynamicPressure` | `double` (Pa) | yes |
| `atmosphericDensity` | `double` (kg/m³) | yes |
| `atmosphericDensityGrams` | `double` (g/m³) | yes |
| `speedOfSound` | `double` (m/s) | yes |
| `mach` | `double` | yes |
| `AoA` `AoS` | `MovingAverage` (deg) | yes |

> No bare `TWR` field exists on VesselState. Compute vessel TWR bridge-side as
> `thrustAvailable / (mass * g)` (or `maxThrustAccel / g`). `Q` is exposed as `dynamicPressure`.

### FuelStats (per-stage dV) — `MechJebLib.FuelFlowSimulation.FuelStats`

| Member | Type / units | In your DLL |
|---|---|---|
| `DeltaV` | `double` (m/s) | yes |
| `StartMass` `EndMass` | `double` (t) | yes |
| `StagedMass` | `double` (t, mass dropped at stage sep) | yes |
| `Isp` | `double` (s) | yes |
| `Thrust` `MinThrust` `MaxThrust` | `double` (kN) | yes |
| `DeltaTime` | `double` (s, burn time this stage) | yes |
| `StartTime` | `double` (s) | yes |
| `SpoolUpTime` | `double` (s) | yes |
| `KSPStage` | `int` | yes |
| `ResourceMass` (`get_ResourceMass`) | `double` property = StartMass-EndMass | yes |
| `StartTWR(geeASL)` / `MaxTWR(geeASL)` | **methods taking a geeASL arg** | name yes* |
| `MaxAccel` | property in dev source | **name yes, `get_MaxAccel` ABSENT** |
| `ControllableMass` | `double` (dev source) | **ABSENT — drift** |

\* `StartTWR`/`MaxTWR` are **methods** that take a `geeASL` argument, and `MaxAccel`'s property
getter (`get_MaxAccel`) is **absent** in this build. **Do not reflect these as zero-arg getters.**
Publish the raw fields (`Thrust`, `MaxThrust`, `StartMass`, `EndMass`, `DeltaV`, `Isp`) and let the
bridge / dashboard compute TWR = `Thrust / (9.80665 * geeASL * StartMass)` and
maxAccel = `Thrust / EndMass`. This sidesteps the method/property reflection mismatch entirely.

### Landing prediction — `ReentrySimulation.Result`

| Member | Type / units | In your DLL |
|---|---|---|
| `MechJebModuleLandingPredictions.GetResult()` | returns `ReentrySimulation.Result` | yes |
| `Result.Outcome` | enum `{LANDED, AEROBRAKED, TIMED_OUT, NO_REENTRY, ERROR}` | yes |
| `Result.EndPosition` | `AbsoluteVector` (Latitude/Longitude/Radius/UT) | yes |
| `Result.EndASL` | `double` (m, terrain alt at landing site) | yes |
| `Result.EndUT` / `Result.InputUT` | `double` (universal time) | yes |
| `Result.MaxDragGees` | `double` (g) | yes |
| `Result.DeltaVExpended` | `double` (m/s) | yes |
| `Result.Body` | `CelestialBody` (use `.bodyName`) | yes |
| `SimulationRunning` | `bool` property | yes |

> There is **no dedicated suicide-burn module** in this build (no `MechJebModuleSuicideBurn`). The
> closest reachable "predicted landing" is `MechJebModuleLandingPredictions` (reentry sim). True
> suicide-burn altitude lives only inside the `LandingAutopilot/DecelerationBurn` state machine and
> is not surfaced as a clean public field — treat suicide-burn altitude as a bridge-side computation
> from `VesselState.altitudeBottom`, `speedVertical.Value`, and `limitedMaxThrustAccel`.

---

## 1. Reflection access path

```
Vessel v          -> FlightGlobals.ActiveVessel
MechJebCore core  -> walk v.parts -> PartModule whose type FullName == "MuMech.MechJebCore"
                     (same scan used in 00-smartass §1)
VesselState vs    -> core.vesselState              (public field on MechJebCore)
StageStats ss     -> core.GetComputerModule<MechJebModuleStageStats>()   (generic, via reflection)
LandingPred lp    -> core.GetComputerModule<MechJebModuleLandingPredictions>()
FuelStats type    -> MechJebLib.FuelFlowSimulation.FuelStats  (struct; resolve Type once)
Result type       -> MuMech.ReentrySimulation+Result  (nested; resolve once)
```

Resolve and **cache** every `Type`/`FieldInfo`/`PropertyInfo`/`MethodInfo` once at scene load. Any
null lookup => MechJeb absent => telemetry feature no-ops (soft dependency), same contract as the
command side.

---

## 2. Reading the values (per category)

### 2.1 VesselState scalars
`vs` exposes most values as plain `double`/`float`/`Vector3d` fields or computed `double`
**properties** (e.g. `thrustAvailable`, `maxThrustAccel`, `altitudeBottom`). For fields use
`FieldInfo.GetValue(vs)`; for properties use `PropertyInfo.GetValue(vs)`. Cache a `MemberInfo` per
name and branch on field-vs-property once.

### 2.2 Speeds / altitudes / AoA (MovingAverage — see gotcha §4.1)
`speedOrbital`, `speedSurface`, `speedVertical`, `speedSurfaceHorizontal`, `altitudeASL`,
`altitudeTrue`, `AoA`, `AoS` are `MovingAverage` **objects**. Get the object, then read its
**`Value` property** (capital V). The implicit `operator double` exists but reflection can't ride
implicit operators cleanly — call `get_Value` / the `Value` PropertyInfo.

### 2.3 Per-stage dV (StageStats -> List<FuelStats>)
`MechJebModuleStageStats` holds two `readonly List<FuelStats>`:
- **`VacStats`** — vacuum dV (use for in-space staging / total dV).
- **`AtmoStats`** — current-atmosphere dV (use near a body with air).

Each list is one `FuelStats` per KSP stage. To recompute: call `RequestUpdate()` on the module on
the main thread — it runs `GetResults()` then kicks the async sim (rate-limited to ~100 ms in
flight). The lists are populated by the worker; read them on a **later** tick, not synchronously
after the call. Iterate by index, box each `FuelStats`, read its fields by `FieldInfo`.

### 2.4 Landing prediction
Call `MechJebModuleLandingPredictions.GetResult()` -> a `ReentrySimulation.Result` (may be null
until the sim has run; the module must be **enabled** for it to run). Read `Outcome` first; only
trust `EndPosition`/`EndASL`/`EndUT` when `Outcome == LANDED` (or `AEROBRAKED` for the brake point).

---

## 3. Proposed publish schema (`ksp/telemetry/mj/*`)

Publish on the main-thread `FixedUpdate` tick. Suggested rates: vesselstate @ 5 Hz, stagestats @
1 Hz, landing @ 1 Hz (only while a prediction module is enabled). Retain last value on each topic.

### `ksp/telemetry/mj/vesselstate`
```json
{
  "t": 173456789.0,
  "speed_orbital": 2284.1, "speed_surface": 2210.7,
  "speed_vertical": 14.2, "speed_surface_horizontal": 2210.6,
  "altitude_asl": 71240.0, "altitude_true": 71218.0,
  "altitude_bottom": 71210.0, "surface_altitude_asl": 22.0,
  "mass": 18.4,
  "thrust_available": 215.0, "thrust_current": 168.0,
  "max_thrust_accel": 11.7, "limited_max_thrust_accel": 9.3,
  "twr": 1.19,                       // bridge-computed: thrust_available/(mass*g)
  "drag": 0.42, "drag_coef": 0.21,
  "q": 0.0, "max_q": 18450.0,        // dynamicPressure / maxDynamicPressure, Pa
  "aoa": 1.4, "aos": -0.2,
  "atmospheric_density": 0.0, "speed_of_sound": 0.0, "mach": 0.0
}
```

### `ksp/telemetry/mj/stagestats`
```json
{
  "t": 173456789.0,
  "source": "vac",                   // which list: "vac" | "atmo"
  "total_dv": 4820.3,                // bridge sum of stages[].dv
  "stages": [
    {"ksp_stage": 2, "dv": 1840.0, "start_mass": 18.4, "end_mass": 11.2,
     "staged_mass": 1.1, "isp": 315.0, "thrust": 215.0, "max_thrust": 215.0,
     "delta_time": 96.4, "start_time": 0.0, "spool_up_time": 0.0,
     "twr": 1.19, "max_twr": 1.96}   // twr/max_twr bridge-computed from thrust/mass/g
  ]
}
```

### `ksp/telemetry/mj/landing`
```json
{
  "t": 173456789.0,
  "outcome": "LANDED",               // enum name
  "running": false,
  "body": "Kerbin",
  "end_lat": -0.0931, "end_lon": 285.371,
  "end_asl": 73.4, "end_ut": 173457100.0,
  "max_drag_gees": 4.1, "dv_expended": 0.0
}
```

> Optional `ksp/telemetry/mj/smartass` (active SmartASS mode) is already covered in 00-smartass §5.

---

## 4. Reflection gotchas (the read-back four)

1. **`MovingAverage.Value` (capital V), NOT `.value`.** In this build `MovingAverage` (in
   `MuMech`, MuUtils.cs) is a **class** whose smoothed value is the `Value` **property**
   (`get_Value` confirmed; lowercase `value` field does not exist). Reflect:
   ```csharp
   object ma  = fSpeedOrbital.GetValue(vs);          // the MovingAverage object
   double v   = (double)pMovingAvgValue.GetValue(ma); // its 'Value' property getter
   ```
   Resolve `pMovingAvgValue = movingAverageType.GetProperty("Value")` once. (00-smartass's "read
   `.value`" guidance is stale here — flag it.)

2. **`List<FuelStats>` by index, on a struct.** `VacStats`/`AtmoStats` are `List<FuelStats>` where
   `FuelStats` is a **struct** in `MechJebLib.FuelFlowSimulation`. `list[i]` boxes a copy; read its
   fields off that boxed object via `FieldInfo`. Snapshot `list.Count` and the elements in one pass
   on the main thread — the async sim can clear+refill the list between frames.

3. **StageStats is a ComputerModule, reached via `GetComputerModule<MechJebModuleStageStats>()`.**
   Resolve the generic method once (`GetComputerModule` -> `MakeGenericMethod(stageStatsType)`),
   invoke on the core. Same for `MechJebModuleLandingPredictions`. Call `RequestUpdate()` to nudge a
   recompute, but read the lists on a **subsequent** tick (results are produced asynchronously).

4. **TWR / MaxAccel are NOT zero-arg getters in this build.** `FuelStats.StartTWR`/`MaxTWR` are
   **methods that take a `geeASL` argument**, and `get_MaxAccel` is **absent** in your DLL. Do not
   reflect them as properties. Publish the raw `Thrust`/`MaxThrust`/`StartMass`/`EndMass` and compute
   `twr = Thrust / (9.80665 * geeASL * StartMass)` and `maxAccel = Thrust / EndMass` bridge-side
   (`geeASL` = `body.GeeASL`). Likewise no VesselState `TWR` field — derive it.

---

## 5. Remaining VERIFY (resolve during build)

- **`MovingAverage.Value` return path** — confirm `get_Value` returns `double` at runtime (dump
  `GetProperty("Value").PropertyType`); fall back to the implicit `operator double` only if needed.
- **`ControllableMass` is ABSENT** in your DLL (present in `dev` source). Do not reference it; if a
  future MechJeb adds it, gate behind a null-FieldInfo check.
- **`MaxAccel`/`StartTWR`/`MaxTWR`** — confirm at runtime whether they are methods (geeASL arg) or
  properties in your exact build before reflecting; the field-derived computation in §4.4 avoids the
  question entirely and is the recommended path.
- **`VesselState` accessor on the core** — confirm the public field/property name (`vesselState`)
  used to reach the VesselState instance from `MechJebCore` (dump the core's members once).
- **Async timing of StageStats** — confirm how many ticks after `RequestUpdate()` the lists are
  stable; the sim is rate-limited (~100 ms flight / 500 ms editor). Read on a later frame.
- **Landing module enabled** — `GetResult()` is null unless a predictions/landing module is active;
  decide whether the bridge enables `MechJebModuleLandingPredictions` itself or only publishes when
  a MechJeb landing op is already running.
