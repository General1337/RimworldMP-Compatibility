using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace ManaOdysseyMultiplayer;

// Mana Odyssey trains the mages of other factions on its own: CompManaCore.TrainAsNpc
// spends a stranger mage's saved points and teaches it spells for good. It decides who
// is a stranger by comparing the pawn's faction with the game's player faction.
//
// In multiplayer every player can have their own colony, and while the world loads the
// game's player faction can briefly be the host's. Another player's mage then looks like
// a stranger and would be trained without its owner choosing anything. So this patch
// skips that training for any humanlike pawn of a player colony other than this game's
// own. Real strangers (traders, raiders, visitors) are trained as before.
internal static class StrangerTraining
{
    internal static void Install(Assembly assembly, Harmony harmony)
    {
        var core = assembly.GetType("ManaOdyssey.Core.CompManaCore");
        var train = core == null ? null : AccessTools.DeclaredMethod(core, "TrainAsNpc", Type.EmptyTypes);
        if (core == null || !typeof(ThingComp).IsAssignableFrom(core) ||
            train is not { IsStatic: false } || train.ReturnType != typeof(void))
            return;
        harmony.Patch(train, prefix: new HarmonyMethod(typeof(StrangerTraining), nameof(OnlyRealStrangers)));
    }

    // Returning false skips Mana Odyssey's training for this pawn. There is no
    // "in a multiplayer game" check on purpose: a player's world load runs before the
    // session counts as started, and that load is exactly when the mix-up happens. In
    // single player no other player colony exists, so the check changes nothing there.
    private static bool OnlyRealStrangers(ThingComp __instance) =>
        __instance.parent is not Pawn { RaceProps.Humanlike: true, Faction: { } faction } ||
        !faction.def.isPlayer || faction == Faction.OfPlayer;
}
