# Mission-Control "Sim" Command Spike

Exploratory map of **non-flight / non-piloting** commands a control bridge could expose to drive an
Apollo-style MOCR console (flight director / FIDO / EECOM / CAPCOM / recovery / range safety) - beyond
just flying the rocket. Motivating example: **ABORT mode**. Pairs with John's MOCR-Console-Replica-Suite /
KSA-PAO / ArtemisOps. Feasibility ratings reflect stock KSP 1.12.5 (kOS-proven where noted).

> This captures the research agent's executive conclusions. A fuller multi-section version was composed by
> the agent but blocked from writing by its sandbox; retrievable on request if more depth is wanted.

## Standout opportunities (stock-feasible, high value)

| Capability | Stock hook | R/W | Scene | Feasibility |
|---|---|---|---|---|
| **"Switch the board"** to a vehicle | `FlightGlobals.ForceSetActiveVessel(v)` | cmd | Flight/Track | **Easy** (kOS-proven) |
| **Bridge-owned countdown** (clock + hold/resume + T-0 stage) | bridge timer + `StageManager.ActivateNextStage` | cmd | Flight | **Easy** (bridge-side) |
| **Warp-to** (node / Ap / Pe / SOI / next morning) | `TimeWarp.fetch.WarpTo(UT)` | cmd | Flight/Track | **Easy** |
| **Save / scrub** (quicksave, quickload, revert-to-launch) | quicksave/quickload + revert APIs | cmd | any | **Easy** (kOS-proven; gate with 2-step) |
| **CommNet + crew reads** (signal, control state, relay path, manifest, MET/UT) | CommNet `ControlPath`, crew roster, `Planetarium`/MET | read | any | **Easy** - also closes telemetry-audit gaps |
| **Recover / terminate** vessel | recovery + `Vessel.Die()` | cmd | Track/Flight | Easy-Medium |

## Abort modes - the headline (verdict)

Apollo **Mode I-IV is NOT native** - stock has only a single binary `Abort` action group. Realistic design
= a **bridge-side state machine over three real primitives**:

1. **Fire the `Abort` AG** -> **Mode I** (pad/LES) *if the craft is wired for LES + tower-sep + chutes*.
2. **Fire a decoupler / stage** -> separation for **Mode II / III** sequences.
3. **`Vessel.Die()` / per-part `Part.explode()`** -> **range safety / FTS** (genuine destruction).

**Safety:** wrap in an **arm -> execute** two-step so a stray MQTT packet can't blow the stack. FTS
"booster only" needs a `SetActiveVessel`-to-capsule step first.

**Feasibility:** Mode I + FTS = **Easy**; Mode II/III = **Medium** (scripted sequences); Mode IV
(abort-to-orbit) = **advisory-only** (no clean stock hook).

## Infeasible in stock (would need scripting / a helper mod)

- Loading an arbitrary craft from the VAB onto the pad (`ShipConstruction` scene-launch) - kOS won't touch it.
- Launch-site selection / facility upgrades - UI-bound.
- A clean comms **"blackout / occluded" boolean** - must be *derived* from the CommNet `ControlPath`.
- **Non-blocking pause** - the kOS `PAUSE()` route opens the Escape menu and would freeze the bridge; use
  `FlightDriver.SetPause` instead.
- All command-side work inherits the `09-stock-control.md` **main-thread-marshaling** rule.

## Suggested grouping by console role

- **Flight Director:** switch-vessel, countdown hold/resume, GO/NO-GO (bridge state), abort **arm**.
- **FIDO / Trajectory:** warp-to, maneuver readouts.
- **EECOM / Systems:** resources, thermal, crew, electric charge.
- **CAPCOM / Comms:** CommNet signal / relay path, crew manifest.
- **Recovery:** recover vessel, terminate.
- **Range Safety:** FTS **arm -> execute**.

## Proposed command area: `ksp/cmd/sim/*`

A third command area alongside `ctrl/*` (stock) and `mj/*` (MechJeb), for the mission-control verbs:
`switch_vessel`, `countdown {arm,hold,resume,t0}`, `warp_to {target}`, `quicksave`, `quickload`,
`revert_launch`, `abort {mode}`, `fts {arm,execute}`, `recover`, `terminate`, `pause {on,off}`.
Most are Easy; **abort / fts behind a mandatory arm->execute** so they can't fire on a single packet.

**Sources:** [KSP API XML docs](https://anatid.github.io/XML-Documentation-for-the-KSP-API/) ·
[KSP official API](https://www.kerbalspaceprogram.com/ksp/api/) ·
[kOS KUniverse](https://ksp-kos.github.io/KOS/structures/misc/kuniverse.html) ·
[kOS Connection](https://ksp-kos.github.io/KOS/structures/communication/connection.html)
