using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace MiliraBeamVisuals;

// Milira-family laser beams are not drawn by the projectile. The mod spawns a MoteDualAttached
// joining shooter and bullet, with a huge solidTime, and ends it only by writing
// mote.solidTimeOverride = 0.01 from the projectile's Impact or Destroy override.
//
// In multiplayer the host decides when a projectile disappears. On a guest, the relay removes
// the bullet without running the mod's Destroy override, so the override is never written: the
// bullet goes away but the mote stays, drawing a beam to the bullet's last position forever.
// The shot already resolved on the host, so what is left behind is presentation only.
//
// Two hooks, both on the game holding the mote and neither reading shared state:
//   * after a projectile leaves the map, end the mote it still owns (covers relay removal);
//   * after the mod's own Destroy ran, end the mote at once instead of waiting one frame
//     (covers a client that does not advance the timer).
//
// Every beam bullet of this mod family is listed. They differ only in the private mote field
// name, so both names are tried. Fields are read by reflection because the target assemblies
// are not referenced here; the result is cached per concrete bullet type. A bullet with no beam
// mote, or whose mote is already gone, costs a single null check.
[StaticConstructorOnStartup]
internal static class BeamVisuals
{
    private const string PatchId = "rimworldmultiplayer.milirabeamvisuals";

    // Name of the private mote field, as each class declares it.
    private static readonly string[] MoteFields = { "mote", "beamMote" };

    // Every Ancot Library, Ariandel Library, Milira Imperium and PLA Milira bullet that spawns
    // a beam mote and keeps it in a private field. The two PLA Milira beams replace the def's
    // mote with a fixed one but still skip the whole beam when def.projectile.beamMoteDef is
    // unset, so the same guard holds for all of them.
    private static readonly string[] BeamTypes =
    {
        "AncotLibrary.Beam",
        "AncotLibrary.Bullet_PierceBeam",
        "AriandelLibrary.Projectile_TrackingBullet",
        "MiliraImperium.Ariandel_Beam",
        "MiliraImperium.MI_Beam_Corrected",
        "MiliraImperium.Projectile_ParallelLaser",
        "MiliraImperium.Projectile_TrackingBulletCrit",
        "MiliraImperium.Projectile_TrackingBullet_Orbital",
        "PLAMilira.Bullet_Gungnir",
        "PLAMilira.PLA_Beam",
        "PLAMilira.PLA_Link_Beam",
    };

    private static readonly Dictionary<Type, FieldInfo?> Fields = new Dictionary<Type, FieldInfo?>();

    static BeamVisuals()
    {
        if (!Multiplayer.Available) return;

        // DeSpawn is virtual: every class that redeclares it must be patched, since a patch on
        // the base never reaches a bullet that overrides it.
        List<MethodInfo> despawns = new List<MethodInfo>();
        for (Type? type = typeof(Projectile); type != null; type = type.BaseType)
        {
            MethodInfo? despawn = null;
            try
            {
                despawn = type.GetMethod(nameof(Thing.DeSpawn),
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                    null, new[] { typeof(DestroyMode) }, null);
            }
            catch { }
            // Entity declares DeSpawn abstract; Harmony cannot prepare it, and letting it in
            // used to throw on the first patch and skip the Destroy hooks entirely.
            if (despawn != null && !despawn.IsAbstract) despawns.Add(despawn);
        }
        if (despawns.Count == 0)
            Log.Warning("[MiliraBeamVisuals] no DeSpawn was found on the projectile chain; a beam left behind by the relay is not cleared.");

        List<MethodInfo> destroy = new List<MethodInfo>();
        foreach (string typeName in BeamTypes)
        {
            Type? type = Lookup(typeName);
            if (type == null) continue;

            MethodInfo? method = null;
            try { method = AccessTools.Method(type, nameof(Thing.Destroy), new[] { typeof(DestroyMode) }); }
            catch (Exception error)
            {
                Log.Error($"[MiliraBeamVisuals] could not read {type.Name}.Destroy: {error}");
            }

            // Only the mod's own override is worth patching; a base method found instead would
            // patch every thing in the game.
            if (method == null || method.DeclaringType != type)
            {
                Log.Warning($"[MiliraBeamVisuals] {type.Name} no longer overrides Destroy; its beam mote is cleared only when the bullet leaves the map.");
                continue;
            }
            destroy.Add(method);
        }

        if (despawns.Count == 0 && destroy.Count == 0) return;

        Harmony harmony = new Harmony(PatchId);
        // The two chains are independent: a method that refuses a patch must not take the other
        // chain down with it.
        try
        {
            foreach (MethodInfo method in despawns)
                harmony.Patch(method, postfix: new HarmonyMethod(typeof(BeamVisuals), nameof(AfterDeSpawn)));
            if (Prefs.DevMode)
                Log.Message($"[MiliraBeamVisuals] DeSpawn patched on {despawns.Count} methods of the projectile chain");
        }
        catch (Exception error)
        {
            Log.Error($"[MiliraBeamVisuals] DeSpawn beam patch failed: {error}");
        }
        try
        {
            // The postfix on a base DeSpawn already ran for a type that called base.DeSpawn, so a
            // single bullet can reach End twice; End leaves an ended mote alone.
            foreach (MethodInfo method in destroy)
                harmony.Patch(method, postfix: new HarmonyMethod(typeof(BeamVisuals), nameof(AfterDestroy)));
            if (Prefs.DevMode)
                Log.Message($"[MiliraBeamVisuals] beam visuals ended with the bullet on {destroy.Count} of {BeamTypes.Length} beam bullet types");
        }
        catch (Exception error)
        {
            Log.Error($"[MiliraBeamVisuals] Destroy beam patch failed: {error}");
        }
    }

    private static void AfterDeSpawn(Thing __instance)
    {
        if (__instance is Projectile projectile) End(projectile);
    }

    private static void AfterDestroy(Thing __instance)
    {
        if (__instance is Projectile projectile) End(projectile);
    }

    // The mote belongs to the bullet it was spawned for, so it is ended with it. A bullet that
    // was never given one, one whose mote the mod already ended, and every call made while a
    // save is being read or written all pass straight through.
    private static void End(Projectile projectile)
    {
        if (!Multiplayer.InSession) return; // single player keeps the mod's own fade
        if (Scribe.mode != LoadSaveMode.Inactive) return;
        if (projectile.def?.projectile?.beamMoteDef == null) return;

        Mote? mote = Mote(projectile);
        if (mote == null || !mote.Spawned || mote.Destroyed) return;

        try { mote.Destroy(DestroyMode.Vanish); }
        catch (Exception error)
        {
            Log.ErrorOnce($"[MiliraBeamVisuals] could not end the beam mote of {projectile.def.defName}: {error}",
                error.Message.GetHashCode() ^ projectile.def.shortHash);
        }
    }

    // The mote field sits on the mod's own class, is named differently from one bullet to the
    // next, and the bullet may subclass the class declaring it, so the hierarchy is walked once
    // per concrete type and the result kept.
    private static Mote? Mote(Projectile projectile)
    {
        Type type = projectile.GetType();
        if (!Fields.TryGetValue(type, out FieldInfo? field))
        {
            field = null;
            for (Type? current = type; current != null && field == null; current = current.BaseType)
            {
                foreach (string name in MoteFields)
                {
                    try
                    {
                        FieldInfo? found = current.GetField(name,
                            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                        if (found != null && typeof(Mote).IsAssignableFrom(found.FieldType))
                        {
                            field = found;
                            break;
                        }
                    }
                    catch { }
                }
            }
            Fields[type] = field;
        }
        if (field == null) return null;

        try { return field.GetValue(projectile) as Mote; }
        catch (Exception error)
        {
            Log.ErrorOnce($"[MiliraBeamVisuals] could not read the beam mote of {type.Name}: {error}",
                error.Message.GetHashCode() ^ type.Name.GetHashCode());
            return null;
        }
    }

    // The Milira-family assemblies are obfuscated and not referenced here, so target types are
    // resolved by full name. The explicit lookup is tried first, then a scan of loaded assemblies.
    private static Type? Lookup(string fullName)
    {
        Type? found = GenTypes.GetTypeInAnyAssembly(fullName);
        if (found != null) return found;
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try { found = assembly.GetType(fullName, false); }
            catch { found = null; }
            if (found != null) return found;
        }
        return null;
    }
}
