// MechJebReflectionDump.cs
// -------------------------------------------------------------------------
// THROWAWAY Phase-0 debug addon for the MechJeb control bridge.
//
// Purpose: resolve the last "VERIFY" items in the exposure spec against the
// ACTUAL loaded MechJeb2 assembly in YOUR running game (more authoritative than
// any offline DLL read) - exact enum member spellings/values, real public
// field/method names per module, and the live list of maneuver Operations.
//
// Usage: build (see build notes at bottom), drop the DLL in
//   GameData/MechJebReflectionDump/Plugins/, launch a flight with a vessel that
//   has a MechJeb part, and press  LEFT-ALT + M.  Everything is written to the
//   KSP log with the [MJDUMP] prefix:
//     <KSP>/KSP.log         (or Logs/.../Player.log on some setups)
//   Grep it:  grep "\[MJDUMP\]" KSP.log
//
// Pure reflection - references ONLY Assembly-CSharp + UnityEngine, never
// MechJeb2. Delete this addon once the spec's VERIFY items are confirmed.
// Target: KSP 1.12.5, .NET Framework 4.7.1.
// -------------------------------------------------------------------------
using System;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace MechJebReflectionDump
{
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class MechJebReflectionDump : MonoBehaviour
    {
        private const string Tag = "[MJDUMP]";

        // Enums we still want exact member names/values for (full reflection names).
        private static readonly string[] EnumNames =
        {
            "MuMech.MechJebModuleSmartASS+Target",
            "MuMech.AttitudeReference",
            "Vector6+Direction",
            "MuMech.AscentType",
            "MuMech.MechJebModuleThrustController+TMode",
            "MuMech.MechJebModuleThrustController+LimitMode",
            "MuMech.MechJebModuleSpaceplaneAutopilot+AutolandApproachState",
            "MuMech.TimeReference",
        };

        // Types we want the public instance field + public method names of.
        private static readonly string[] TypeNames =
        {
            "MuMech.MechJebCore",
            "MuMech.MechJebModuleSmartASS",
            "MuMech.MechJebModuleAscentSettings",
            "MuMech.MechJebModuleAscentBaseAutopilot",
            "MuMech.MechJebModuleRendezvousAutopilot",
            "MuMech.MechJebModuleNodeExecutor",
            "MuMech.MechJebModuleLandingAutopilot",
            "MuMech.MechJebModuleDockingAutopilot",
            "MuMech.VesselState",
        };

        public void Update()
        {
            if (Input.GetKeyDown(KeyCode.M) &&
                (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)))
            {
                Dump();
            }
        }

        private void Dump()
        {
            Assembly mj = AssemblyLoader.loadedAssemblies
                .FirstOrDefault(a => a.name == "MechJeb2")?.assembly;
            if (mj == null) { Debug.Log($"{Tag} MechJeb2 assembly not loaded - is MechJeb installed?"); return; }

            Debug.Log($"{Tag} ===== MechJeb reflection dump start (assembly: {mj.FullName}) =====");

            // 1) Enums: GetNames + underlying values.
            foreach (string en in EnumNames)
            {
                try
                {
                    Type t = mj.GetType(en, false);
                    if (t == null || !t.IsEnum) { Debug.Log($"{Tag} ENUM {en}: NOT FOUND"); continue; }
                    var sb = new StringBuilder($"{Tag} ENUM {en}: ");
                    foreach (var v in Enum.GetValues(t))
                        sb.Append($"{v}={Convert.ToInt64(v)}  ");
                    Debug.Log(sb.ToString());
                }
                catch (Exception e) { Debug.Log($"{Tag} ENUM {en}: ERROR {e.Message}"); }
            }

            // 2) Types: public instance fields + public methods.
            foreach (string tn in TypeNames)
            {
                try
                {
                    Type t = mj.GetType(tn, false);
                    if (t == null) { Debug.Log($"{Tag} TYPE {tn}: NOT FOUND"); continue; }

                    var fields = t.GetFields(BindingFlags.Public | BindingFlags.Instance)
                                  .Select(f => f.Name + ":" + Short(f.FieldType)).OrderBy(s => s);
                    Debug.Log($"{Tag} TYPE {tn} FIELDS: " + string.Join(", ", fields));

                    var methods = t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                                   .Where(m => !m.IsSpecialName)
                                   .Select(m => m.Name).Distinct().OrderBy(s => s);
                    Debug.Log($"{Tag} TYPE {tn} METHODS: " + string.Join(", ", methods));
                }
                catch (Exception e) { Debug.Log($"{Tag} TYPE {tn}: ERROR {e.Message}"); }
            }

            // 3) Live maneuver Operations (names + param fields), via Operation.GetAvailableOperations().
            try
            {
                Type opType = mj.GetType("MuMech.Operation", false) ?? mj.GetType("Operation", false);
                MethodInfo getAvail = opType?.GetMethod("GetAvailableOperations",
                    BindingFlags.Public | BindingFlags.Static);
                if (getAvail != null)
                {
                    var ops = getAvail.Invoke(null, null) as System.Collections.IEnumerable;
                    foreach (var op in ops)
                    {
                        Type ot = op.GetType();
                        string title = "";
                        try { title = ot.GetMethod("GetName", Type.EmptyTypes)?.Invoke(op, null) as string ?? ""; } catch { }
                        var pflds = ot.GetFields(BindingFlags.Public | BindingFlags.Instance)
                                      .Select(f => f.Name).OrderBy(s => s);
                        Debug.Log($"{Tag} OP {ot.Name} \"{title}\": " + string.Join(", ", pflds));
                    }
                }
                else Debug.Log($"{Tag} Operation.GetAvailableOperations not found");
            }
            catch (Exception e) { Debug.Log($"{Tag} OPERATIONS: ERROR {e.Message}"); }

            // 4) EditableDouble accessor shape (Val property vs val field) - settle the setter.
            try
            {
                Type ed = mj.GetType("MuMech.EditableDouble", false) ?? mj.GetType("EditableDouble", false);
                if (ed != null)
                {
                    Debug.Log($"{Tag} EditableDouble: Val property={(ed.GetProperty("Val") != null)}, " +
                              $"val field={(ed.GetField("val") != null)}, multiplier field on Mult={(mj.GetType("EditableDoubleMult", false)?.GetField("multiplier") != null)}");
                }
            }
            catch (Exception e) { Debug.Log($"{Tag} EditableDouble: ERROR {e.Message}"); }

            Debug.Log($"{Tag} ===== MechJeb reflection dump end =====");
            ScreenMessages.PostScreenMessage("MJDUMP written to KSP.log", 5f, ScreenMessageStyle.UPPER_CENTER);
        }

        private static string Short(Type t) => t == null ? "?" : t.Name;
    }
}

// -------------------------------------------------------------------------
// BUILD NOTES
// - New C# class library, target .NET Framework 4.7.1 (same as KSPBridge).
// - References (Copy Local = False), from <KSP>\KSP_x64_Data\Managed\:
//     Assembly-CSharp.dll, UnityEngine.dll, UnityEngine.CoreModule.dll,
//     UnityEngine.IMGUIModule.dll  (for Input/ScreenMessages).
// - NO MechJeb2 reference - this is pure reflection on purpose.
// - Output: GameData/MechJebReflectionDump/Plugins/MechJebReflectionDump.dll
// - Run a flight with a MechJeb-equipped vessel, press LEFT-ALT+M, then read
//   the [MJDUMP] lines from KSP.log. Paste them back and they lock every
//   remaining VERIFY in the exposure spec against your real 2.15.2.0.
// - Delete the folder when done.
// -------------------------------------------------------------------------
