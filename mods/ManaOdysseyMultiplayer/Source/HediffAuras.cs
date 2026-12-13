using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace ManaOdysseyMultiplayer;

// A buff spell's aura (HediffComp_SpellFx: Body Reinforcement, Ward, Weave and
// forged auras) is started from the hediff's tick. A joined game leaves hediff
// ticks to the host, so nobody on a joined game saw any aura, the buffed pawn's
// own player included. The joined game runs the same native Ensure from the
// effect renderer's update instead. It only draws: Ensure plays and releases
// the picture and touches nothing saved.
internal static class HediffAuras
{
    static Type? comp;
    static MethodInfo? ensure;
    static FieldInfo? handle, sounded;
    static MethodInfo? release;
    // The comp last seen for each pawn and hediff. The core can load a pawn
    // again with new hediff objects; the aura already shown moves to the new
    // comp instead of a second one starting, and an aura whose hediff is gone
    // is let go here (the joined game's removal does not always call the comp).
    static readonly ConditionalWeakTable<MapComponent, Dictionary<(int, int), object>> seen = new();
    static bool warned;

    internal static void Install(Assembly assembly, Harmony harmony)
    {
        comp = assembly.GetType("ManaOdyssey.HediffComp_SpellFx");
        var renderer = assembly.GetType("ManaOdyssey.Vfx.MapComponent_Vfx");
        if (comp == null || renderer == null) return;
        ensure = AccessTools.Method(comp, "Ensure");
        handle = AccessTools.Field(comp, "handle");
        sounded = AccessTools.Field(comp, "sounded");
        release = handle == null ? null : AccessTools.Method(handle.FieldType, "Release");
        if (ensure == null || handle == null || sounded == null || release == null) return;
        harmony.Patch(AccessTools.DeclaredMethod(renderer, "MapComponentUpdate"),
            postfix: new HarmonyMethod(typeof(HediffAuras), nameof(Update)));
    }

    static void Update(MapComponent __instance)
    {
        if (!Multiplayer.InSession || Multiplayer.IsHost || Time.frameCount % 15 != 0) return;
        try
        {
            var known = seen.GetOrCreateValue(__instance);
            var present = new HashSet<(int, int)>();
            foreach (var pawn in __instance.map.mapPawns.AllPawnsSpawned)
            {
                if (!pawn.RaceProps.Humanlike) continue;
                foreach (var hediff in pawn.health.hediffSet.hediffs)
                {
                    if (hediff is not HediffWithComps with) continue;
                    foreach (var c in with.comps)
                    {
                        if (!comp!.IsInstanceOfType(c)) continue;
                        var key = (pawn.thingIDNumber, hediff.loadID);
                        present.Add(key);
                        if (known.TryGetValue(key, out var before) && !ReferenceEquals(before, c))
                        {
                            handle!.SetValue(c, handle.GetValue(before));
                            sounded!.SetValue(c, sounded.GetValue(before));
                        }
                        known[key] = c;
                        ensure!.Invoke(c, null);
                    }
                }
            }
            foreach (var key in known.Keys.Where(k => !present.Contains(k)).ToList())
            {
                release!.Invoke(handle!.GetValue(known[key]), new object[] { false });
                known.Remove(key);
            }
        }
        catch (Exception e)
        {
            if (warned) return;
            warned = true;
            Log.Warning("[Mana Odyssey Multiplayer] buff auras on this game stopped: " + (e.InnerException ?? e).Message);
        }
    }
}
