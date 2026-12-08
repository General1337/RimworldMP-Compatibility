using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace ManaOdysseyMultiplayer;

// Mana Odyssey code that runs on a game or map clock, outside any one pawn's
// turn, asks whether a mage is "the player's". With separate colonies the host
// answers for its own colony there, so other colonies' mages were treated as
// strangers. Each of these runs the native code for the colony it is about.
internal static class ColonyClocks
{
    [ThreadStatic] private static Stack<IDisposable?>? scopes;

    internal static void Install(Assembly assembly, Harmony harmony)
    {
        if (!Multiplayer.Supports(nameof(Multiplayer.ColonyScope))) return;

        // A summon goes to its mage when its map closes or the mage leaves.
        // The map clock or the world's map removal ran it as the host's colony,
        // which dropped another colony's summon.
        if (assembly.GetType("ManaOdyssey.HediffComp_Summoned") is { } summoned &&
            AccessTools.DeclaredMethod(summoned, "Follow", Type.EmptyTypes) is { } follow)
            harmony.Patch(follow, prefix: Patch(nameof(EnterSummonColony)), finalizer: Patch(nameof(Leave)));

        // Hourly reminder of an unchosen affinity slot: only the host's
        // colonists were counted.
        if (assembly.GetType("ManaOdyssey.Core.GameComponent_MagicTraits") is { } traits &&
            assembly.GetType("ManaOdyssey.Core.CompManaCore") is { } core &&
            AccessTools.DeclaredMethod(core, "RemindFreeSlot", Type.EmptyTypes) is { } remind &&
            AccessTools.DeclaredMethod(traits, nameof(GameComponent.GameComponentTick)) is { } tick)
        {
            coreType = core;
            remindFreeSlot = remind;
            harmony.Patch(tick, prefix: Patch(nameof(RemindEveryColony)));
        }

        // A mage's first spawn hands strangers a staff, robe, potions, a
        // grimoire and sometimes an artefact. Another colony's new pawn,
        // spawned outside that colony's turn, was given the strangers' kit.
        if (assembly.GetType("ManaOdyssey.Core.CompManaCore") is { } spawnCore &&
            AccessTools.DeclaredMethod(spawnCore, nameof(ThingComp.PostSpawnSetup), new[] { typeof(bool) }) is { } spawn)
            harmony.Patch(spawn, prefix: Patch(nameof(EnterPawnColony)), finalizer: Patch(nameof(Leave)));

        // The legendary mage letter: another colony's mage is not a stranger.
        if (assembly.GetType("ManaOdyssey.MapComponent_LegendaryMages") is { } legends &&
            AccessTools.DeclaredMethod(legends, nameof(MapComponent.MapComponentTick)) is { } legendTick)
            harmony.Patch(legendTick, transpiler: Patch(nameof(AnyColonyIsNotAStranger)));
    }

    private static Type? coreType;
    private static MethodInfo? remindFreeSlot;

    private static HarmonyMethod Patch(string name) => new(typeof(ColonyClocks), name);

    private static bool Separate => Multiplayer.InSession && Find.FactionManager is { } factions &&
        factions.AllFactionsListForReading.Count(faction => faction.IsPlayer) > 1;

    private static void Enter(Faction? owner)
    {
        scopes ??= new Stack<IDisposable?>();
        scopes.Push(owner is { IsPlayer: true } && owner != Faction.OfPlayer && Separate
            ? Multiplayer.ColonyScope(owner)
            : null);
    }

    private static void EnterSummonColony(HediffComp __instance) => Enter(__instance.Pawn?.Faction);

    private static void EnterPawnColony(ThingComp __instance) => Enter((__instance.parent as Pawn)?.Faction);

    private static Exception? Leave(Exception? __exception)
    {
        if (scopes is { Count: > 0 }) scopes.Pop()?.Dispose();
        return __exception;
    }

    private static bool RemindEveryColony()
    {
        if (!Separate || remindFreeSlot == null || coreType == null) return true;
        if (!Multiplayer.IsHost || Find.TickManager.TicksGame % GenDate.TicksPerHour != 0) return false;
        foreach (var map in Find.Maps.ToList())
        foreach (var pawn in map.mapPawns.AllPawnsSpawned.ToList())
        {
            if (pawn.Faction is not { IsPlayer: true } owner || !pawn.RaceProps.Humanlike) continue;
            var core = pawn.AllComps.FirstOrDefault(comp => coreType.IsInstanceOfType(comp));
            if (core == null) continue;
            using (Multiplayer.ColonyScope(owner))
                if (pawn.IsFreeColonist) remindFreeSlot.Invoke(core, null);
        }
        return false;
    }

    // `p.Faction == Faction.OfPlayer` becomes true for a pawn of any colony.
    private static IEnumerable<CodeInstruction> AnyColonyIsNotAStranger(IEnumerable<CodeInstruction> source)
    {
        var faction = AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.Faction));
        var player = AccessTools.PropertyGetter(typeof(Faction), nameof(Faction.OfPlayer));
        var code = source.ToList();
        for (int i = 0; i < code.Count; i++)
        {
            if (i > 0 && code[i].Calls(player) && code[i - 1].Calls(faction))
            {
                yield return new CodeInstruction(OpCodes.Dup).MoveLabelsFrom(code[i]).MoveBlocksFrom(code[i]);
                yield return CodeInstruction.Call(typeof(ColonyClocks), nameof(ColonyOrPlayer));
                continue;
            }
            yield return code[i];
        }
    }

    private static Faction ColonyOrPlayer(Faction? owner) =>
        owner is { IsPlayer: true } && Separate ? owner : Faction.OfPlayer;
}
