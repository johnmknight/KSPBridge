# KSPBridge Telemetry Audit — Glass-Cockpit Coverage

**Audited version:** v0.15.1
**Sources:** `README.md`, `docs/TOPICS.md`, `src/KSPBridge/Telemetry/*.cs`,
`src/KSPBridge/Telemetry/Producers/*.cs`, `TelemetryScheduler.cs`
**Method:** Enumerated every producer registered in
`TelemetryScheduler._producers`, cross-checked each against its telemetry
POCO and the schema in `docs/TOPICS.md`, and grepped the whole `src/` tree
for crew / CommNet / thermal / AoA / lat-long / radar-altitude fields to
confirm absence. The doc matches the code exactly; no undocumented fields
and no documented-but-missing producers were found.

---

## 1. Full Topic Inventory

18 telemetry topics ship (plus the `_bridge/status` meta topic = 19 total
MQTT topics). All under the configured prefix (default `ksp/telemetry`).
Every vessel payload also carries `id` (Vessel.id Guid string) and
`persistentId` (uint) as correlation keys — omitted from the per-topic
field lists below.

| # | Topic | Rate | Retained | Fields (camelCase) |
|---|---|---|---|---|
| — | `_bridge/status` | 1 Hz | yes | `online` (bool), `version` (str), `ts` (unix s) |
| 1 | `vehicle` | 10 Hz | no | `vehicleName`, `parentBody`, `situation` (enum str), `speed` (m/s, **orbital**) |
| 2 | `state_vectors` | 10 Hz | no | `positionX/Y/Z` (m, parent-centred inertial), `velocityX/Y/Z` (m/s) |
| 3 | `orbit` | 2 Hz | no | `apoapsis`, `periapsis`, `apoapsisElevation`, `periapsisElevation` (m); `eccentricity`; `inclination`, `longitudeOfAscendingNode`, `argumentOfPeriapsis` (rad); `period` (s); `semiMajorAxis`, `semiMinorAxis` (m); `timeToApoapsis`, `timeToPeriapsis` (s); `orbitType` (str); `parentRadius` (m); `parentMass` (kg) |
| 4 | `navigation` | 10 Hz | no | `altitude` (m, ASL), `altitudeKm` (km), `speed` (m/s, **surface**), `orbitalSpeed` (m/s) |
| 5 | `attitude` | 10 Hz | no | `heading`, `pitch`, `roll` (rad, local-surface frame); `rotationX/Y/Z/W` (Unity world-frame quaternion) |
| 6 | `parent_body` | 2 Hz | no | `bodyName`, `radius` (m), `mass` (kg), `rotationPeriod` (s), `rotationQuatX/Y/Z/W`, `axialTilt` (rad) |
| 7 | `maneuver` | 2 Hz | no | `burnCount`, `hasActiveBurns` (bool), `flightPlanComplete` (bool), `nextNodeIn` (s), `nextNodeDeltaV` (m/s) |
| 8 | `encounter` | 2 Hz | no | `hasEncounter` (bool), `closestApproachDistance` (m, = SOI radius), `encounterBody` (str), `timeToEncounter` (s) |
| 9 | `performance` | 2 Hz | no | `deltaV`, `deltaVVac`, `deltaVAsl`, `currentStageDeltaV` (m/s); `twr`; `mass` (kg, wet); `thrust` (N) |
| 10 | `target/vehicle` | 10 Hz | no | Mirror of `vehicle` for selected vessel-bearing target (silent if no target) |
| 11 | `target/state_vectors` | 10 Hz | no | Mirror of `state_vectors` (target's own parent-body frame) |
| 12 | `target/attitude` | 10 Hz | no | Mirror of `attitude` (target's own surface frame + quaternion) |
| 13 | `docking/context` | 1 Hz | yes | `ownVesselId`, `ownVesselPersistentId`, `ownPortPersistentId`, `ownPortModuleIndex`, `targetVesselId`, `targetVesselPersistentId`, `targetPortPersistentId`, `targetPortModuleIndex`, `state` (idle/armed/soft_dock/hard_dock/disabled), `rawState` |
| 14 | `dynamics` | 5 Hz | no | `bodyRatePitch/Yaw/Roll` (rad/s); `linearAccelX/Y/Z`, `linearAccelMag` (m/s²); `gForce` (g); `angularAccelPitch/Yaw/Roll` (rad/s²) |
| 15 | `resources` | 2 Hz | no | `wetMass`, `dryMass`, `resourceMass` (kg); `resources[]` of `{name, amount, maxAmount, density (kg/unit), mass (kg)}` |
| 16 | `situation` | 1 Hz | no | `situation` (str) + booleans `landed`, `splashed`, `prelaunch`, `flying`, `subOrbital`, `orbiting`, `escaping`, `docked`, `onSurface`, `inAtmosphere`, `controllable` |
| 17 | `atmosphere` | 5 Hz | no | `density` (kg/m³), `staticPressure`, `dynamicPressure` (kPa, = Q), `atmosphereTemperature`, `externalTemperature` (K), `mach`, `inAtmosphere` (bool), `bodyHasAtmosphere` (bool), `atmosphereDepth` (m) |
| 18 | `staging` | 1 Hz | yes | `currentStage`, `stagesRemaining`, `partsInNextStage`, `enginesInNextStage`, `decouplersInNextStage`, `partsInNextStageNames[]`, `partsInFollowingStage`, `enginesInFollowingStage`, `decouplersInFollowingStage`, `partsInFollowingStageNames[]` |

Units convention: metres / seconds / radians / kilograms unless noted.
Pressures are kPa, temperatures K, atmospheric density kg/m³.

---

## 2. Coverage Table vs Glass-Cockpit Gauge Checklist

Legend: **Covered** = published directly; **Partial** = derivable or
incomplete; **MISSING** = not published.

### Orbit
| Gauge | Status | Source topic / note |
|---|---|---|
| Apoapsis | Covered | `orbit.apoapsis` (+ `apoapsisElevation`) |
| Periapsis | Covered | `orbit.periapsis` (+ `periapsisElevation`) |
| Inclination | Covered | `orbit.inclination` (rad) |
| Eccentricity | Covered | `orbit.eccentricity` |
| SMA | Covered | `orbit.semiMajorAxis` (+ `semiMinorAxis`) |
| Period | Covered | `orbit.period` |
| LAN | Covered | `orbit.longitudeOfAscendingNode` |
| ArgP | Covered | `orbit.argumentOfPeriapsis` |
| True / mean anomaly | **MISSING** | Not published. No `trueAnomaly` / `meanAnomaly` / `eccentricAnomaly`. |
| UT (universal time) | **MISSING** | No absolute game clock published anywhere. |
| MET (mission elapsed time) | **MISSING** | Not published. |

### Surface / Flight
| Gauge | Status | Source topic / note |
|---|---|---|
| Altitude ASL | Covered | `navigation.altitude` / `altitudeKm` |
| Altitude AGL / radar | **MISSING** | No `Vessel.radarAltitude` / terrain-relative altitude. |
| Latitude | **MISSING** | Not published. |
| Longitude | **MISSING** | Not published. |
| Surface speed | Covered | `navigation.speed` (surface frame) |
| Orbital speed | Covered | `navigation.orbitalSpeed` / `vehicle.speed` |
| Vertical speed | **MISSING** | Not published (no `verticalSpeed`). |
| Horizontal speed | **MISSING** | Not published (no `horizontalSpeed`). |
| Heading | Covered | `attitude.heading` |
| Pitch | Covered | `attitude.pitch` |
| Roll | Covered | `attitude.roll` |
| AoA (angle of attack) | **MISSING** | Not published. |

### Vessel
| Gauge | Status | Source topic / note |
|---|---|---|
| Name | Covered | `vehicle.vehicleName` |
| Type | **MISSING** | `Vessel.vesselType` (Probe/Ship/Lander/Rover/...) not published. |
| Situation | Covered | `vehicle.situation` + full `situation` topic booleans |
| Current stage | Covered | `staging.currentStage` |
| Parts count | Partial | Per-stage counts in `staging`; **total vessel parts count not published**. |
| Total mass | Covered | `resources.wetMass`, `performance.mass` |
| Wet / dry mass | Covered | `resources.wetMass` / `resources.dryMass` |

### Resources
| Gauge | Status | Source topic / note |
|---|---|---|
| Per-resource amount / capacity | Covered | `resources.resources[]` `{amount, maxAmount, density, mass}`, aggregated vessel-wide, one entry per type |
| LiquidFuel / Oxidizer / MonoProp / EC / Xenon / Ablator | Covered | Generic — any `PartResourceDefinition` is emitted (zero-amount included). Ablator appears when present. |
| Stage resources | **MISSING** | Breakdown is vessel-wide only; no per-stage resource amounts. |

### Attitude / Dynamics
| Gauge | Status | Source topic / note |
|---|---|---|
| Quaternion | Covered | `attitude.rotationX/Y/Z/W` (also on `parent_body`, target) |
| Angular velocity | Covered | `dynamics.bodyRatePitch/Yaw/Roll` |
| G-force | Covered | `dynamics.gForce` (= stock G-meter) |
| Dynamic pressure (Q) | Covered | `atmosphere.dynamicPressure` (kPa) |
| Mach | Covered | `atmosphere.mach` |
| Atmospheric density | Covered | `atmosphere.density` |
| Temperature | Partial | `atmosphere.atmosphereTemperature` / `externalTemperature` = **air** temps; vessel/part skin temps not published (see Thermal). |

### Navigation
| Gauge | Status | Source topic / note |
|---|---|---|
| Target name | Partial | `target/vehicle.vehicleName` (only when target is a vessel; no name for body/port targets) |
| Target distance | **MISSING** | Not published directly; consumer must diff own vs `target/state_vectors` (and only across same SOI). |
| Target relative velocity | **MISSING** | Not published; must be computed client-side from two state-vector sets. |
| Closest approach (target) | **MISSING** | `encounter.closestApproachDistance` is **SOI-entry distance**, not target closest-approach. No true target closest-approach/time. |
| Maneuver node dV | Covered | `maneuver.nextNodeDeltaV` (magnitude of next node) |
| Time-to-node | Covered | `maneuver.nextNodeIn` |
| Burn time | **MISSING** | No estimated burn duration (would need dV vs thrust/Isp). |

### Performance
| Gauge | Status | Source topic / note |
|---|---|---|
| Stage dV | Covered | `performance.currentStageDeltaV` |
| Total dV | Covered | `performance.deltaV` / `deltaVVac` / `deltaVAsl` |
| TWR | Partial | `performance.twr` = current-stage TWR only; no per-stage or surface-vs-vacuum TWR ladder |

### Comms
| Gauge | Status | Source topic / note |
|---|---|---|
| CommNet signal strength | **MISSING** | Not published anywhere. |
| Connection status | Partial | Only indirect: `situation.controllable` folds comms requirement into one bool. No explicit connected/signal/relay-path data. |

### Crew
| Gauge | Status | Source topic / note |
|---|---|---|
| Crew count | **MISSING** | Not published. |
| Crew names | **MISSING** | Not published. |

### Thermal
| Gauge | Status | Source topic / note |
|---|---|---|
| Skin / part temperature | **MISSING** | No part/skin temps. `atmosphere.externalTemperature` is ambient heated-air temp, not part skin temp. |
| Overheating flags | **MISSING** | No per-part temp-fraction or overheat warning. |

---

## 3. Prioritized Gap List

What a glass cockpit would still want that KSPBridge does not publish yet,
roughly ordered by how often a real instrument panel needs it:

1. **Vertical speed** (and horizontal speed) — core landing/ascent gauge,
   currently absent. `Vessel.verticalSpeed` / `horizontalSrfSpeed` are
   one-line adds to the `navigation` topic. **High priority.**
2. **Altitude AGL / radar altitude** — essential for landing and low
   flight; `Vessel.radarAltitude` / terrain height. Only ASL exists today.
   **High priority.**
3. **Latitude / longitude** — needed for ground-track, map position, and
   landing-site readouts. **High priority.**
4. **MET and UT** — every mission clock panel needs them; nothing publishes
   the game clock at all. **High priority** (cheap: `Planetarium.GetUniversalTime()`,
   `Vessel.missionTime`).
5. **CommNet signal strength + connection status** — a dedicated comms
   gauge; today only the conflated `situation.controllable` bool exists.
   Read via `Vessel.connection` (signalStrength, ControlState, relay path).
6. **Crew count / names** — a crew roster panel has no data source.
   `Vessel.GetCrewCount()` / `GetVesselCrew()`.
7. **Thermal: part/skin temperatures + overheat flags** — re-entry and
   overheating instrumentation. Needs per-part `part.temperature` /
   `skinTemperature` vs `maxTemp` (at minimum a hottest-part summary).
8. **Target closest-approach + relative velocity + distance** — the
   rendezvous gauges. `encounter` covers SOI changes only; true target
   closest-approach/time and closing speed must currently be computed
   client-side and are not derivable for cross-SOI cases.
9. **True / mean anomaly** — completes the Keplerian set for an orbit MFD;
   `Orbit.trueAnomaly` / `meanAnomaly` / `eccentricAnomaly`.
10. **Burn time estimate** on `maneuver` — pairs dV with thrust/Isp so the
    node panel can show "burn: 42 s" and a half-burn lead time.
11. **Vessel type + total parts count** — minor metadata gaps
    (`Vessel.vesselType`, `vessel.parts.Count`).
12. **Angle of attack** — spaceplane/aero panels; `Vessel`-derived AoA.
13. **Per-stage TWR ladder and per-stage resources** — richer ascent
    planning; today only current-stage figures and vessel-wide resource
    totals exist.

### Strongest coverage areas
Orbital elements (near-complete Keplerian set), attitude (HPR + full Unity
quaternion), dynamics (body rates, accelerations, g-load), atmosphere
(density, Q, Mach, temps), resources (vessel-wide per-type breakdown), and
ΔV/TWR performance are all well covered. Target-vessel mirroring and
docking-context lifecycle are unusually thorough for a telemetry bridge.

### Weakest areas (whole categories essentially absent)
CommNet, crew, thermal/part-temperature, ground position (lat/long + AGL),
mission clocks (MET/UT), and vertical/horizontal speed — all MISSING and
all things a conventional glass cockpit shows prominently.
