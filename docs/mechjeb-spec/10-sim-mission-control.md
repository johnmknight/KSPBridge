# Section 10 - Mission-Control "Sim" commands + the event layer (`ksp/cmd/sim/*`, `ksp/event/*`)

The third command area, and the one that makes the bridge feel like *mission control* rather than a stick.
Grounded in a survey of John's existing consumers so it FITS them rather than clashing:
- **MOCR-Console-Replica-Suite** `docs/CONSOLES.md` - the flight-controller positions + go/no-go polling.
- **KSA-PAO** `event_processor.py` - the mission-event taxonomy (LIFTOFF, TOWER_CLEAR, STAGE_SEPARATION, MECO,
  ORBIT_ACHIEVED, PARACHUTE_DEPLOY, LANDING, SOI_CHANGE, EVA_START/END, MAX_Q).
- **MarchogSystemsOps** `docs/PUBSUB_ARCHITECTURE.md` - state-vs-event topic split, source+timestamp payloads.
- **ArtemisOps** - consumes milestones (countdown -> T+, orbit-achieved, landing).
- **KSPBridge** `docs/TOPICS.md` - the `ksp/` prefix, camelCase fields, id/persistentId, retained state.

Feasibility per the spike (`_mission-control-sim-spike.md`). All command handlers inherit the section-09
main-thread-marshaling rule.

## The key architectural addition: an EVENT tree

Commands get an **ack** (did it work). But MOCR/PAO/ArtemisOps must react to *mission facts* without being
command-aware. So sim handlers (and flight-state detection) also **publish to a parallel `ksp/event/*` tree**.
This decoupling is the Marchog pattern (`state/*` vs `event/*`) applied to KSP.

```
ksp/cmd/sim/<verb>            IN   commands (this section)
ksp/ack                       OUT  command result (existing contract)
ksp/event/flight/<e>          OUT  flight-derived facts: liftoff, tower-clear, staging, meco, max-q, parachute, eva
ksp/event/sim/mission/<e>     OUT  mission facts: phase change, orbit-achieved, landing, go-no-go-poll, abort
ksp/event/sim/mission-phase   OUT  RETAINED current phase (PRE_LAUNCH->ASCENT->ORBIT->...->RECOVERED)
```

**Standard event payload** (matches Marchog + KSPBridge id/persistentId conventions):
```json
{ "type":"mission_event", "event":"liftoff", "timestamp":"<ISO8601>",
  "data":{ "vesselId":"<guid>", "persistentId":123, "vesselName":"Apollo 13",
           "altitude":42.5, "speed":156.3, "body":"Kerbin", "phase":"ASCENT" },
  "source":"ksp/cmd/sim/countdown" }
```
Events are **QoS 1**; `mission-phase` is **retained** so a console connecting mid-mission gets current phase
immediately. PAO subscribes to all events; ArtemisOps to milestones; MOCR consoles to their role's subset.

### Where do events get emitted? (one open call)
- **Flight-derived events** (liftoff, staging, MECO, max-Q, parachute, orbit-achieved, SOI change, EVA) are
  detected from `GameEvents` + vessel state. **Recommended: emit these from KSPBridge** - it already has the
  GameEvents hooks and the live state, and it's the telemetry mod. (Add an `EventEmitter` producer there.)
- **Command-side events** (countdown started/held, abort armed/executed, go-no-go-poll opened) are emitted by
  **KSPCommandBridge** as side effects of the sim handlers.
- This splits event emission across the two mods cleanly along the same telemetry/command line. Adjustable if
  you'd rather centralize.

## Console-role -> command authority (from CONSOLES.md)

| Role | Authority | Sim commands it issues |
|---|---|---|
| **FLIGHT** | ultimate abort + go authority | `sim/abort {execute}`, `sim/fts {execute}`, `sim/mission/go` (open poll) |
| **RETRO** | abort planning / recovery | `sim/abort {arm, mode}`, publishes available abort options as events |
| **FDO** | trajectory / launch timing | `sim/countdown`, `sim/warp_to` |
| **CAPCOM** | voice relay | `sim/mission/poll` (initiate go/no-go); reacts to `event/sim/mission/go-no-go-poll` |
| **FAO** | timeline | none direct - subscribes `ksp/event/flight/*`, inserts markers |
| Recovery | post-landing | `sim/vessel/recover`, `sim/vessel/terminate` |
| Range Safety | FTS | `sim/fts {arm, execute}` |

A go/no-go **poll** is a command (`sim/mission/poll`) that publishes a `go-no-go-poll` event the consoles
answer; FLIGHT's `sim/mission/go` resolves it. (CONSOLES.md already calls for a multi-user go/no-go interface.)

## Command set (`ksp/cmd/sim/*`)

| Verb | Payload | Stock hook | Feasibility |
|---|---|---|---|
| `vessel/switch` | `{vesselId|name}` | `FlightGlobals.ForceSetActiveVessel` | Easy |
| `vessel/recover` | `{}` | recovery API | Easy-Med |
| `vessel/terminate` | `{confirm:true}` | `Vessel.Die()` | Easy (guard) |
| `countdown` | `{action:"arm|hold|resume|t0", duration_s}` | bridge timer + `StageManager.ActivateNextStage` at T-0 | Easy |
| `warp_to` | `{target:"node|ap|pe|soi|ut|morning", ut?}` | `TimeWarp.fetch.WarpTo(UT)` | Easy |
| `quicksave` / `quickload` | `{name?}` | quicksave/quickload API | Easy (kOS-proven) |
| `revert_launch` | `{confirm:true}` | revert-to-launch API | Easy (a "scrub") |
| `pause` | `{on:bool}` | `FlightDriver.SetPause` (NOT kOS PAUSE - that freezes the bridge) | Easy |
| `mission/poll` | `{question}` | bridge state + publish `go-no-go-poll` event | Easy (bridge) |
| `mission/go` | `{}` | resolves the open poll | Easy (bridge) |
| `abort` | `{action:"arm|execute", mode:"I|II|III"}` | see abort state machine | I=Easy, II/III=Med |
| `fts` | `{action:"arm|execute"}` | `Vessel.Die()` / `Part.explode()` | Easy |

## Abort + FTS - the arm->execute state machine

Apollo Mode I-IV is **not native** (stock has only the binary `Abort` action group), so it's a bridge-side
state machine over three real primitives, **always two-step (arm -> execute)** so a stray packet can't blow
the stack:

- **`arm`** records the requested mode and a short expiry; publishes `event/sim/mission/abort {state:"armed",mode}`.
- **`execute`** (only valid while armed) runs the mode, then publishes `abort {state:"executed",mode}`:
  - **Mode I** (pad/LES): fire the `Abort` action group (`ActionGroups.SetGroup(KSPActionGroup.Abort,true)`) -
    works *if the craft is wired* for LES + tower-sep + chutes.
  - **Mode II / III** (separation sequences): fire decoupler/stage steps - a short scripted sequence.
  - **FTS / range safety**: `Vessel.Die()` (whole stack) or per-part `Part.explode()`. "Booster only" needs a
    `ForceSetActiveVessel`-to-capsule step first, then destroy the discarded stage.
  - **Mode IV** (abort-to-orbit): **advisory only** - no clean stock hook; publish an advisory event, don't fake it.

Both `abort` and `fts` REQUIRE the arm step; an `execute` with no prior `arm` (or after expiry) NACKs.

## Mission-phase state machine (retained)

A small bridge-side state machine drives `ksp/event/sim/mission-phase` (retained) and is the source of most
flight events. Transitions from `GameEvents` + thresholds, mirroring KSA-PAO's `Phase` enum:
`PRE_LAUNCH -> ASCENT (liftoff) -> COASTING (MECO) -> ORBIT (periapsis>0) -> ... -> ENTRY (parachute/atmo) ->
LANDED/SPLASHED -> RECOVERED`. Each transition publishes the matching `event/flight/*` or `event/sim/mission/*`.

## Open VERIFY / feasibility flags
- Exact recovery / quicksave / revert API entry points (kOS `KUniverse` proves they exist - confirm the stock
  method names: `GamePersistence`/`FlightDriver`/`Vessel.Die`). 
- `TimeWarp.fetch.WarpTo` signature; warp-to-node UT comes from the maneuver node, warp-to-Ap/Pe from orbit.
- `FlightDriver.SetPause` for non-blocking pause (do NOT use the kOS pause route).
- Comms "blackout" is **derived** from CommNet `ControlPath`, not a stock boolean.
- Launch-from-VAB-to-pad and launch-site/facility changes are **not stock-scriptable** - out of scope.
