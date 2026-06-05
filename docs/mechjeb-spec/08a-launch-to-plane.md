# Launch-to-Plane / Launch-to-Rendezvous Exposure Spec (MechJeb2 via reflection)

Phase-0 deliverable for the MQTT -> KSPBridge -> reflect-into-MechJeb control route.
Every member below was confirmed as a string in the **installed** binary at
`C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\GameData\MechJeb2\Plugins\MechJeb2.dll`
(`MechJeb2 2.15.2.0`, PVG-era). Source structure cross-checked against the **`master`** tag (which uses
the same `PVG`/`...PVGAutopilot` family as this DLL — **not** `dev`'s `PSG` rename).

> **Headline (read this first):** MechJeb does **not** expose a one-shot "launch into target plane" or
> "launch to rendezvous" method. The orchestration lives in a **GUI module**
> (`MechJebModuleAscentMenu`), which (1) computes a launch UT with the static helper
> `MechJebLib.Functions.Astro.MinimumTimeToPlane(...)` (plane) or the menu-local `TimeToPhaseAngle(...)`
> (rendezvous), (2) writes `DesiredInclination` (plane case), then (3) calls
> `autopilot.StartCountdown(VesselState.time + dt)`. **The bridge must replicate that orchestration
> itself** — set target, compute the launch UT, set inclination, engage, arm the countdown. There is no
> single MechJeb call to delegate to. `StartCountdown(double UT)` is the only MechJeb-side primitive
> that does real work here, and it is confirmed present.

This builds directly on `01-ascent.md` (the ascent settings object, the `Users.Add` engage, and
`StartCountdown`) and the shared access path in `00-smartass.md` §1. Read those first; this subsection
only adds the **target-set + launch-UT computation** layer.

## 0. Verification status (against your DLL)

| Member | Type / role | In your DLL |
|---|---|---|
| `MechJebModuleAscentMenu` | DisplayModule that orchestrates the launch (source of the recipe) | yes |
| `MechJebModuleAscentBaseAutopilot` | autopilot base (`Core.Ascent`) | yes |
| `StartCountdown` (`StartCountdown(double UT)`) | the **only** MechJeb launch primitive used | yes |
| `TimedLaunch` | bool, true while a countdown is armed (abort = set false) | yes |
| `TMinus` | double, seconds to launch (telemetry) | yes |
| `WarpCountDown` | EditableInt, auto-warp lead seconds | yes |
| `OverrideWarpToPlane` | bool, launch *now* instead of warping to the window | yes |
| **Plane / rendezvous compute helpers** | | |
| `MechJebLib.Functions.Astro` | static math class (namespace `MechJebLib.Functions` present) | yes |
| `MinimumTimeToPlane` | `Astro.MinimumTimeToPlane(rotPeriod,lat,celLon,lan,inc) -> (time,inclination)` | yes |
| `TimeToPlane` | `Astro.TimeToPlane(rotPeriod,lat,celLon,lan,inc) -> double` (LAN-match variant) | yes |
| `TimeToPhaseAngle` | rendezvous helper — **private static on the menu**, not on Astro | yes (string present; see §5) |
| `Deg2Rad` | used by the Astro helpers internally | yes |
| **Target plumbing (`Core.Target`)** | | |
| `Core.Target` (`get_Target` getter) | returns the `MechJebModuleTargetController` | yes |
| `MechJebModuleTargetController` | the target module | yes |
| `Set` (`Set(ITargetable)`) | **set the target** (mirrors to `Vessel.targetObject`) | yes |
| `Unset` / `Set(null)` | clear the target | yes |
| `NormalTargetExists` (`get_NormalTargetExists`) | bool prereq guard | yes |
| `TargetOrbit` (`get_TargetOrbit`) | `Orbit` of the selected target (LAN, inclination, period) | yes |
| `Target` (`ITargetable`, `get; private set;`) | **no public setter — set via `Set(...)`** | yes |
| `ITargetable` / `targetObject` | stock target interface + vessel field | yes |
| **Settings fields used here** | | |
| `DesiredInclination` | EditableDouble, deg — **written by the plane launch** (from target) | yes |
| `DesiredLan` | EditableDouble, deg — manual LAN launch (PVG) | yes |
| `LaunchPhaseAngle` | EditableDouble, deg — rendezvous phase-angle target | yes |
| `LaunchLANDifference` | EditableDouble, deg — LAN offset for plane/LAN launches | yes |
| `LaunchingToPlane` `LaunchingToRendezvous` `LaunchingToLan` `LaunchingToMatchLan` | bool status flags | yes |
| **Orbit accessors used by the helpers** | | |
| `GetOrbitNormal` `WorldBCIPositionAtUT` `rotationPeriod` | Orbit/body members (rendezvous path) | yes |
| `VesselState.latitude` / `.celestialLongitude` / `.longitude` | **public fields, no getters** | yes (fields) |
| **Absent — do NOT bind** | | |
| `LaunchToPlane` / `LaunchToTargetPlane` / `LaunchToRendezvous` (as a method) | one-shot launch method | **NO — does not exist; orchestrate manually** |
| `MechJebModuleLaunchTiming` / `LaunchTiming` | a standalone timing module | **NO** |
| `DesiredLAN` (all-caps) | misspelling | **NO — the field is `DesiredLan`** |

> `LaunchToTarget` *is* present as a string but it is a localization/menu token, **not** a callable
> launch method. Do not reflect it.

## 1. Reflection access path (delta vs 00/01)

```
core            -> as in 00-smartass.md §1
target ctrl     -> core.Target                    // property getter get_Target -> MechJebModuleTargetController
settings        -> core.AscentSettings            // 01-ascent.md: DesiredInclination/LaunchPhaseAngle/LaunchLANDifference live here
autopilot       -> core.Ascent                    // MechJebModuleAscentBaseAutopilot; engage via Users.Add (01 §2)
astro (static)  -> Type "MechJebLib.Functions.Astro" in MechJeb2.dll
                   static MinimumTimeToPlane(double,double,double,double,double) -> ValueTuple<double,double>
mainBody        -> FlightGlobals.ActiveVessel.mainBody   (CelestialBody; .rotationPeriod)
vesselState     -> core.GetComputerModule<MechJebModuleVesselState>()  (or core.VesselState)
                   .latitude / .celestialLongitude / .longitude  (public FIELDS)
```

Cache `Astro` + its `MinimumTimeToPlane`/`TimeToPlane` `MethodInfo`, the `TargetController` type +
`Set`/`Unset`/`NormalTargetExists`/`TargetOrbit`, and the three `VesselState` fields once at scene load.

## 2. The command contract

Launch-to-plane is a **compound** verb. In order, the bridge does exactly what the GUI button does:

1. **Set the target** (if requested). `core.Target.Set(<ITargetable>)`. The bridge does not normally
   *resolve* an `ITargetable` from a name itself; the simplest contract is: the **player (or another
   bridge command) selects the target in the stock UI**, and this verb reads it via `core.Target`.
   Optionally support `set_target_active_vessel`/by-name (see §5 VERIFY) using stock
   `FlightGlobals.fetch.SetVesselTarget` / `core.Target.Set(...)`.
2. **Guard** `core.Target.NormalTargetExists == true`. If false → no-op + error telemetry
   ("select a target for a timed launch"). This mirrors the menu's `targetExists` gate.
3. **Read the target plane** from `core.Target.TargetOrbit`: `.LAN` and `.inclination`.
4. **Compute the launch UT.** Plane launch:
   `(dt, inc) = Astro.MinimumTimeToPlane(mainBody.rotationPeriod, VesselState.latitude,
   VesselState.celestialLongitude, TargetOrbit.LAN - LaunchLANDifference.val, TargetOrbit.inclination)`.
   This returns BOTH the seconds-to-window **and the signed inclination** (north vs south ascending pass,
   whichever is sooner).
5. **Write inclination** (plane case only): `DesiredInclination.val = inc`. (Rendezvous and LAN-match do
   not overwrite inclination.)
6. **Engage the autopilot**: `autopilot.Users.Add(sentinel)` (01-ascent §2 — same stable sentinel).
7. **Arm the countdown**: `autopilot.StartCountdown(VesselState.time + dt)`. The module then auto-warps
   (`WarpCountDown` lead) and auto-stages at T-0.
8. Set the matching status flag (`LaunchingToPlane`/`LaunchingToRendezvous`/...=true) for read-back parity
   with the GUI. These are cosmetic/telemetry; `StartCountdown` is what actually drives.

**Abort** is identical to 01-ascent §2.5: `autopilot.TimedLaunch = false` (cancel the countdown only),
and clear the `LaunchingTo*` flags; full disengage = `autopilot.Users.Remove(sentinel)`.

> Engage-vs-countdown nuance carried over from 01: `StartCountdown` arms the timer but the module must
> also be **enabled** (`Users.Add`) to actually warp/stage. So a timed launch is **both** calls, in this
> order. `OverrideWarpToPlane=true` makes it launch immediately instead of warping to the window.

## 3. MQTT command schema

**Decision: a dedicated leaf topic, not a param on `…/ascent/launch`.** Justification: (a) it is a
*compound* operation (target read + plane math + inclination write + engage + countdown), not just "pass
a UT to StartCountdown" like the plain timed launch in 01; (b) it reads a different input (the target
orbit) and *writes* `DesiredInclination` as a side effect, which the bare `launch` verb does not; (c)
keeping it separate lets `…/ascent/launch` stay a thin `StartCountdown(ut)` wrapper. The plain timed
launch in 01 (`…/ascent/launch {launch_ut|countdown_s}`) remains the low-level primitive; this is the
high-level "compute the window for me" verb.

```
topic base: ksp/cmd/mj/ascent

ksp/cmd/mj/ascent/launch_to_plane   -> this spec (compute window from target, set inc, engage+countdown)
ksp/cmd/mj/ascent/launch            -> 01-ascent: raw StartCountdown(ut) primitive
ksp/cmd/mj/ascent/abort             -> 01-ascent: Users.Remove / {"timed_only":true}
```

```jsonc
// ksp/cmd/mj/ascent/launch_to_plane
{
  "mode": "plane",            // "plane" | "rendezvous" | "match_lan" | "lan"   (default "plane")
  "set_target": null,         // optional: see §5 VERIFY. null/omitted = use the currently-selected stock target
  "lan_difference": 0,        // deg -> LaunchLANDifference.val   (plane/match_lan/lan); default keep current
  "phase_angle": null,        // deg -> LaunchPhaseAngle.val      (rendezvous only); default keep current
  "warp_countdown": null,     // s   -> WarpCountDown.val         (optional)
  "override_warp": false,     // -> OverrideWarpToPlane (true = launch now, don't warp to window)
  "engage": true              // default true: also Users.Add. false = arm countdown only (rarely useful)
}

// abort the timed launch only (keep autopilot rules):  ksp/cmd/mj/ascent/abort {"timed_only":true}
```

`mode` semantics (all confirmed against the menu source):
- **`plane`** — launch into the target's orbital plane. Window from `Astro.MinimumTimeToPlane`; **sets
  `DesiredInclination` from the target**. Works for both CLASSIC and PVG. *This is the default and the
  "launch to rendezvous"-class capability the player wants for a clean plane match.*
- **`rendezvous`** — launch when the launchpad reaches `LaunchPhaseAngle` ahead of the target. Window
  from the menu's `TimeToPhaseAngle`. **CLASSIC only** in the GUI (`AscentType != PVG` guard); replicate
  that guard or document the deviation. Does **not** set inclination — pair with `mode:"plane"` first or
  set inclination via `…/ascent/set` if you want both plane and phase alignment.
- **`match_lan`** — PVG-only LAN match: window from `Astro.TimeToPlane(...,TargetOrbit.LAN -
  LaunchLANDifference, DesiredInclination)`; uses the *existing* `DesiredInclination`, does not change it.
- **`lan`** — PVG-only manual LAN (no target): window from `Astro.TimeToPlane(..., DesiredLan,
  DesiredInclination)`. Ignores the target entirely.

## 4. param -> field table

| JSON key | Target | Type / units | Set via |
|---|---|---|---|
| `set_target` | `core.Target.Set(ITargetable)` / `Unset()` | object | method invoke; default = read current selection |
| `lan_difference` | `AscentSettings.LaunchLANDifference` | EditableDouble, deg | `.val` |
| `phase_angle` | `AscentSettings.LaunchPhaseAngle` | EditableDouble, deg | `.val` (rendezvous) |
| `warp_countdown` | `AscentSettings.WarpCountDown` | EditableInt, s | `.val` |
| `override_warp` | `AscentSettings.OverrideWarpToPlane` | bool | direct |
| `engage` | `autopilot.Users.Add(sentinel)` | — | method invoke (01 §2) |
| (computed) | `AscentSettings.DesiredInclination` | EditableDouble, deg | `.val` = inc from `MinimumTimeToPlane` (**plane only**) |
| (computed) | `autopilot.StartCountdown(double UT)` | UT seconds | method invoke |
| (read) | `core.Target.TargetOrbit.LAN` / `.inclination` / `.period` | Orbit fields | get |
| (read) | `mainBody.rotationPeriod` | double, s | get |
| (read) | `VesselState.latitude` / `.celestialLongitude` / `.time` | double fields | get |
| (status) | `LaunchingToPlane`/`Rendezvous`/`MatchLan`/`Lan`, `TimedLaunch` | bool | set for read-back |

EditableX `.val` semantics are identical to 00/01 (public `val` field, no `set_val`).

## 5. The reflection recipe

Two equally valid options for the launch-UT math. **Prefer Option A** (reflect MechJeb's own helper) so
the bridge stays bug-for-bug identical to the GUI across MechJeb updates. Option B is the explicit
fallback if reflecting a `static` returning a `ValueTuple<double,double>` proves awkward in your binder.

### Option A — reflect `Astro.MinimumTimeToPlane` (preferred)

```csharp
// cached once: _astroType = Type "MechJebLib.Functions.Astro" from the MechJeb2 assembly;
//   _miMinTimeToPlane = _astroType.GetMethod("MinimumTimeToPlane",
//        BindingFlags.Public|BindingFlags.Static);   // (double,double,double,double,double) -> ValueTuple<double,double>
//   _miTimeToPlane    = _astroType.GetMethod("TimeToPlane", Public|Static);     // -> double  (match_lan / lan)
//   target ctrl: _mSet, _pNormalTargetExists, _pTargetOrbit
//   VesselState fields: _fLat, _fCelLon, _fTime ; autopilot _mStartCountdown ; settings _fDesInc, _fLanDiff ...

void LaunchToPlane(object core, JObject cmd)
{
    object tgt = _pTarget.GetValue(core, null);                 // core.Target  (MechJebModuleTargetController)
    if (!(bool)_pNormalTargetExists.GetValue(tgt, null)) { PublishError("no target"); return; }

    object settings = _pAscentSettings.GetValue(core, null);
    object autopilot = _pAscent.GetValue(core, null);
    object vs = _pVesselState.GetValue(core, null);             // or GetComputerModule<MechJebModuleVesselState>()
    CelestialBody mainBody = FlightGlobals.ActiveVessel.mainBody;

    if (cmd["lan_difference"] != null) SetEditable(settings, _fLanDiff, (double)cmd["lan_difference"]);

    object tOrbit = _pTargetOrbit.GetValue(tgt, null);          // Orbit
    double tLan = (double)_orbitLAN.GetValue(tOrbit);           // Orbit.LAN
    double tInc = (double)_orbitInc.GetValue(tOrbit);           // Orbit.inclination
    double lanDiff = GetEditable(settings, _fLanDiff);
    double rotP = mainBody.rotationPeriod;
    double lat  = (double)_fLat.GetValue(vs);
    double cLon = (double)_fCelLon.GetValue(vs);
    double now  = (double)_fTime.GetValue(vs);

    object boxed = _miMinTimeToPlane.Invoke(null,
        new object[] { rotP, lat, cLon, tLan - lanDiff, tInc });   // ValueTuple<double,double>
    var (dt, inc) = ((double, double))boxed;                       // Item1=time, Item2=signed inclination

    SetEditable(settings, _fDesInc, inc);                          // DesiredInclination.val = inc   (PLANE ONLY)

    if (cmd["override_warp"] != null) _fOverrideWarp.SetValue(settings, (bool)cmd["override_warp"]);
    if (cmd.Value<bool?>("engage") ?? true) _mUsersAdd.Invoke(_users.GetValue(autopilot), new[] { _sentinel });
    _mStartCountdown.Invoke(autopilot, new object[] { now + dt });
    _fLaunchingToPlane.SetValue(settings, true);                   // status parity
}
```

`SetEditable`/`GetEditable` are the `.val`-field helpers from 00-smartass §4. `_mUsersAdd`/`_users`/
`_sentinel` are the engage plumbing from 01-ascent §2 (one stable sentinel for Add/Remove).

The **rendezvous** branch differs only in the UT source — and `TimeToPhaseAngle` is a **private static on
`MechJebModuleAscentMenu`**, not on `Astro`. Reflecting a private method is brittle. **Recommended:
reimplement `TimeToPhaseAngle` bridge-side** (it is self-contained — verbatim port below), or reflect the
menu's private method with `BindingFlags.NonPublic|Static` and accept the version risk.

### Option B — bridge-side math (fallback / rendezvous)

`MinimumTimeToPlane` is `TimeToPlane` evaluated for `+inc` and `-inc`, taking the sooner. Verbatim
`TimeToPlane` (Napier spherical-trig; from `MechJebLib/Functions/Astro.cs` on `master`):

```
TimeToPlane(rotPeriod, latDeg, celLonDeg, lanDeg, incDeg):
  lat,celLon,lan,inc := deg2rad of each
  if |  |lat| - pi/2 | < EPS: return 0          # at a pole
  if |inc|<EPS or | |inc|-pi | < EPS: return 0  # equatorial: longitude irrelevant
  angleEastOfAN = clampedAsin( tan(lat) / tan(|inc|) )
  ... (south-going / quadrant handling; see source lines 422+) ...
  -> seconds until the launch site rotates under the target plane
MinimumTimeToPlane(...): n=TimeToPlane(...,+|inc|); s=TimeToPlane(...,-|inc|);
                         return n<s ? (n,+|inc|) : (s,-|inc|)
```

Rendezvous `TimeToPhaseAngle(phaseAngle, launchBody, launchLongitude, targetOrbit)` — verbatim port of
the menu's private helper (uses `launchBody.rotationPeriod`, `targetOrbit.period`,
`targetOrbit.GetOrbitNormal()`, `targetOrbit.WorldBCIPositionAtUT(now)`, `launchBody.angularVelocity`,
`launchBody.GetSurfaceNVector(0, launchLongitude)` — all confirmed present). It returns
`phaseAngleDifference / phaseAngleRate`. Then `StartCountdown(VesselState.time + that)`.

> **Honesty note:** for `plane`/`match_lan`/`lan`, prefer Option A — the public `Astro` statics are in
> the DLL and reflecting them is clean. For `rendezvous`, MechJeb's helper is private, so that one mode
> is genuinely **bridge-computed** (Option B) unless you reflect a non-public method. Document whichever
> you ship.

## 6. Read-back (telemetry)

On the main-thread tick publish to `ksp/telemetry/mj/ascent` (extends 01 §6):
`autopilot.TimedLaunch`, `autopilot.TMinus` (T- seconds), the active `LaunchingTo*` flag,
`settings.DesiredInclination`, and `core.Target.NormalTargetExists` + target name
(`core.Target.Name`). This lets a dashboard confirm the window was computed and the rocket is warping.

## 7. Remaining VERIFY (resolve during build)

- **`Astro.MinimumTimeToPlane` return shape** — source returns `(double time, double inclination)` i.e.
  `System.ValueTuple<double,double>`; confirm the boxed type your reflection gets is `ValueTuple<,>`
  (Item1=time, Item2=signed inc), not `Tuple<,>`. Unbox accordingly.
- **`Astro` type resolution** — load it by full name `MechJebLib.Functions.Astro` from the MechJeb2
  assembly (namespace string confirmed in DLL). Confirm `GetMethod("MinimumTimeToPlane", Public|Static)`
  is non-null at scene load; if MechJeb ever inlines/renames it, fall back to Option B.
- **`Core.Target` getter shape** — `get_Target` present → it is a property; use `GetProperty`. Same for
  `Core.Ascent` / `Core.AscentSettings` (01 §7).
- **`VesselState.latitude/celestialLongitude/longitude/time` are FIELDS, not properties** (no
  `get_latitude`/`get_celestialLongitude` in the DLL) — use `GetField`. Verify `time` is the field you
  want for "now" (the menu uses `VesselState.time` as the countdown base, not `Planetarium.GetUniversalTime()`).
- **`set_target` ergonomics** — decide whether the bridge resolves a target by name/id (reflect
  `core.Target.Set(ITargetable)` after finding the `Vessel`/`CelestialBody`, or call stock
  `FlightGlobals.fetch.SetVesselTarget`) or whether it only ever reads the player's current selection.
  `Set(...)` also writes `Vessel.targetObject`, so a `Set` is sufficient — no separate stock call needed.
  Simplest v1: **read current selection only**; add by-name later.
- **Rendezvous mode + `TimeToPhaseAngle`** — it is **private static on the menu**. Either reimplement
  bridge-side (Option B, recommended) or reflect with `NonPublic|Static`. Also replicate the GUI guard
  that rendezvous is **CLASSIC-only** (`AscentType != PVG`), or explicitly decide to allow it under PVG.
- **`Orbit.LAN` / `.inclination` / `.period` access** — stock KSP `Orbit` fields/props; confirm whether
  `LAN` is a field or property in 1.12.5 (it is a public field) so the binder picks the right accessor.
- **`OverrideWarpToPlane` interaction** — with `true`, `StartCountdown` launches immediately. Confirm that
  is the intended "launch now into the plane I just computed" behavior vs "warp to the next window".
