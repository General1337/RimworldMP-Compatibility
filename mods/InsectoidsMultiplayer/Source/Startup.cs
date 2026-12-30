using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace InsectoidsMultiplayer;

[StaticConstructorOnStartup]
internal static class Startup
{
    private static readonly HediffDef? hunter;
    private static readonly HediffDef? defender;

    static Startup()
    {
        if (!Multiplayer.Available || !ModsConfig.IsActive("OskarPotocki.VFE.Insectoid2")) return;

        hunter = DefDatabase<HediffDef>.GetNamed("VFEI_HunterInsectType");
        defender = DefDatabase<HediffDef>.GetNamed("VFEI_DefenderInsectType");
        if (hunter == null || defender == null) return;

        new Harmony("rimworldmultiplayer.insectoids").Patch(
            AccessTools.PropertyGetter(typeof(Pawn), nameof(Pawn.IsColonistPlayerControlled)),
            postfix: new HarmonyMethod(typeof(Startup), nameof(RestoreControl)));
    }

    // VEF rebuilds its unsaved draftableAnimal flag on health ticks that guests never run.
    // Read the replicated role instead: losing it immediately removes the extra eligibility.
    private static void RestoreControl(Pawn __instance, ref bool __result)
    {
        if (__result || __instance.drafter == null || !__instance.RaceProps.Animal ||
            !__instance.Spawned || __instance.HostFaction != null || __instance.Faction != Faction.OfPlayer)
            return;

        var health = __instance.health.hediffSet;
        if ((health.HasHediff(hunter) || health.HasHediff(defender)) && Multiplayer.InSession && !Multiplayer.IsHost)
            __result = true;
    }
}
