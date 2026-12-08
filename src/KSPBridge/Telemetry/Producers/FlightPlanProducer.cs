using System;
using System.Collections.Generic;

namespace KSPBridge.Telemetry.Producers
{
    /// <summary>
    /// Publishes the <c>{prefix}/flight_plan</c> topic at 2 Hz.
    ///
    /// Emits the patched-conic chain as Keplerian elements per patch,
    /// plus every maneuver node with its ΔV split into the node frame,
    /// so a consumer can draw the planned trajectory (post-burn orbits,
    /// SOI encounters, escapes) without running its own solver.
    ///
    /// Source of the chain, verified against KSP 1.12.5's
    /// Assembly-CSharp.dll:
    ///   * With maneuver nodes: <c>PatchedConicSolver.flightPlan</c>.
    ///     <c>UpdateFlightPlan()</c> rebuilds it from the vessel's own
    ///     patches up to the first node, then each node's post-burn
    ///     chain (<c>CheckNextManeuver</c>). It is NOT cleared when the
    ///     last node is deleted, so it is only trusted while
    ///     <c>maneuverNodes.Count &gt; 0</c>.
    ///   * Without nodes: <c>vessel.orbit</c> → <c>nextPatch</c> ….
    ///     KSP pools Orbit objects, so a stale patch can still be linked;
    ///     <c>activePatch == false</c> marks it and ends the walk.
    ///
    /// <c>ManeuverNode.DeltaV</c> is in the node frame: the map gizmo
    /// adds <c>Vector3d.right</c> for radial-out, <c>.up</c> for normal
    /// and <c>.forward</c> for prograde (ManeuverGizmoBase), so
    /// x = radial, y = normal, z = prograde.
    ///
    /// Read-only and allocation-light: no solver calls, no Update(), so
    /// it costs nothing on the main thread beyond walking two short lists.
    /// </summary>
    public class FlightPlanProducer : ITelemetryProducer
    {
        public string TopicSuffix => "flight_plan";

        // 2 Hz, matching maneuver / encounter / orbit. The plan only
        // changes when the player edits a node or crosses a patch.
        public int RateDivisor => 5;

        // Hard cap on patches emitted. KSP's own maxTotalPatches is 150;
        // CONIC_PATCH_LIMIT defaults to 3. 64 bounds a runaway chain.
        private const int MaxPatches = 64;

        private const double Deg2Rad = Math.PI / 180.0;

        public object Build(Vessel vessel)
        {
            if (vessel == null || vessel.orbit == null) return null;

            var msg = new FlightPlanTelemetry
            {
                id = vessel.id.ToString(),
                persistentId = vessel.persistentId,
                ut = SafeDouble(Planetarium.GetUniversalTime()),
            };

            var solver = vessel.patchedConicSolver;
            bool hasNodes = solver != null
                && solver.maneuverNodes != null
                && solver.maneuverNodes.Count > 0;

            // --- patches -------------------------------------------------
            var chain = new List<Orbit>();
            if (hasNodes && solver.flightPlan != null && solver.flightPlan.Count > 0)
            {
                foreach (var o in solver.flightPlan)
                {
                    if (o == null || chain.Count >= MaxPatches) break;
                    if (chain.Count > 0 && !o.activePatch) continue;
                    if (chain.Contains(o)) continue;
                    chain.Add(o);
                }
            }
            else
            {
                Orbit o = vessel.orbit;
                while (o != null && chain.Count < MaxPatches)
                {
                    if (chain.Count > 0 && !o.activePatch) break;
                    if (chain.Contains(o)) break;
                    chain.Add(o);
                    // A patch ending FINAL / IMPACT has no successor even
                    // if a pooled Orbit is still linked.
                    if (o.patchEndTransition == Orbit.PatchTransitionType.FINAL
                        || o.patchEndTransition == Orbit.PatchTransitionType.IMPACT)
                        break;
                    o = o.nextPatch;
                }
            }

            foreach (var o in chain)
                msg.patches.Add(ToPatch(o));

            // --- nodes ---------------------------------------------------
            if (hasNodes)
            {
                foreach (var node in solver.maneuverNodes)
                {
                    if (node == null) continue;
                    Vector3d dv = node.DeltaV;
                    int idx = node.nextPatch != null ? chain.IndexOf(node.nextPatch) : -1;

                    msg.nodes.Add(new FlightPlanNode
                    {
                        ut = SafeDouble(node.UT),
                        dvRadial = SafeDouble(dv.x),
                        dvNormal = SafeDouble(dv.y),
                        dvPrograde = SafeDouble(dv.z),
                        dv = SafeDouble(dv.magnitude),
                        patchIndex = idx,
                    });

                    // KSP leaves the first node's pre-burn patch (the
                    // vessel's real orbit) marked with its natural end -
                    // FINAL or the SOI change it would have had - and its
                    // natural EndUT. Only later nodes get MANEUVER
                    // stamped on. Correct the emitted copy so every
                    // pre-burn patch ends at its node, consistently.
                    int preIdx = node.patch != null ? chain.IndexOf(node.patch) : -1;
                    if (idx >= 0 && preIdx >= 0)
                    {
                        var pre = msg.patches[preIdx];
                        pre.endTransition = Orbit.PatchTransitionType.MANEUVER.ToString();
                        pre.endUT = SafeDouble(node.UT);
                    }
                }
            }

            return msg;
        }

        private static FlightPlanPatch ToPatch(Orbit o)
        {
            double endUT = o.EndUT;
            // CheckNextManeuver sets a hyperbolic post-burn patch's EndUT
            // to its (NaN / meaningless) period rather than a UT; an end
            // before the start is never a real UT, so report 0 = open.
            if (!(endUT > o.StartUT)) endUT = 0.0;

            return new FlightPlanPatch
            {
                body = o.referenceBody != null ? o.referenceBody.bodyName : "",
                startUT = SafeDouble(o.StartUT),
                endUT = SafeDouble(endUT),
                sma = SafeDouble(o.semiMajorAxis),
                ecc = SafeDouble(o.eccentricity),
                inc = SafeDouble(o.inclination * Deg2Rad),
                lan = SafeDouble(o.LAN * Deg2Rad),
                argPe = SafeDouble(o.argumentOfPeriapsis * Deg2Rad),
                epoch = SafeDouble(o.epoch),
                meanAnomalyAtEpoch = SafeDouble(o.meanAnomalyAtEpoch),
                startTransition = o.patchStartTransition.ToString(),
                endTransition = o.patchEndTransition.ToString(),
            };
        }

        // Replace NaN / ±∞ with 0 — JsonUtility emits non-finite
        // doubles as literal "NaN" / "Infinity" tokens, which are
        // not valid JSON and break strict parsers.
        private static double SafeDouble(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return 0.0;
            return v;
        }
    }
}
