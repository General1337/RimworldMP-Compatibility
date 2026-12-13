using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace ManaOdysseyMultiplayer;

// Mana Odyssey's Spellforge makes spell definitions while the game runs: each forged
// spell becomes a new Def through GameComponent_Spellforge.Register(recipe). Saved pawns
// name those definitions in their spellbooks and spell cooldowns.
//
// In multiplayer a player's game loads the host's copy of the Spellforge again whenever
// the host sends it. That load reads every recipe and calls Register for each one, which
// would make a brand-new Def every time. Spells the pawns had already learned would then
// point at the old object and stop working. So while a save is being read in a
// multiplayer game, this patch hands back the Def that already exists for an identical
// recipe.
//
// RegisterDefinitionProvider tells Rimworld Multiplayer that other records name the
// Spellforge's definitions. Players then load the Spellforge before those records, a
// player's Spellforge edit reaches the host before the orders that use its spells, and
// the Spellforge's own loading code runs on every reload.
//
// When a new spell is forged, Multiplayer.SendNow asks the host to send the Spellforge to
// players on the next frame, so a pawn told to cast the new spell on a player's game
// already knows its definition.
internal static class ForgedDefinitions
{
    // The recipe each forged Def was made from, to compare against a reloaded recipe.
    private static readonly ConditionalWeakTable<Def, object> Recipes = new();
    private static Type? forge;
    private static Type? spellDef;
    private static MethodInfo? sameAs;
    private static PropertyInfo? defName;

    internal static void Install(Assembly assembly, Harmony harmony)
    {
        forge = assembly.GetType("ManaOdyssey.Forge.GameComponent_Spellforge");
        var recipe = assembly.GetType("ManaOdyssey.Forge.SpellRecipe");
        if (forge == null || recipe == null) return;
        Multiplayer.RegisterDefinitionProvider(forge);
        var register = AccessTools.DeclaredMethod(forge, "Register", new[] { recipe });
        sameAs = AccessTools.DeclaredMethod(recipe, "SameAs", new[] { recipe });
        defName = AccessTools.DeclaredProperty(recipe, "DefName");
        if (register is not { IsStatic: true } || !typeof(Def).IsAssignableFrom(register.ReturnType) ||
            sameAs?.ReturnType != typeof(bool) || defName?.PropertyType != typeof(string))
            return;
        spellDef = register.ReturnType;
        harmony.Patch(register,
            prefix: new HarmonyMethod(typeof(ForgedDefinitions), nameof(KeepExisting)),
            postfix: new HarmonyMethod(typeof(ForgedDefinitions), nameof(Remember)));
    }

    // Returning false skips Register and returns the existing Def instead.
    private static bool KeepExisting(object __0, ref object __result, out bool __state)
    {
        __state = false;
        if (Scribe.mode != LoadSaveMode.LoadingVars || !Multiplayer.InSession ||
            defName!.GetValue(__0) is not string name ||
            GenDefDatabase.GetDefSilentFail(spellDef!, name, false) is not { } existing ||
            !Recipes.TryGetValue(existing, out var saved) ||
            sameAs!.Invoke(saved, new[] { __0 }) is not true)
            return true;
        __result = existing;
        __state = true;
        return false;
    }

    private static void Remember(object __0, Def? __result, bool __state)
    {
        if (__state || __result == null) return;
        Recipes.AddOrUpdate(__result, __0);
        // A brand-new spell: players need the Spellforge now. Does nothing on a
        // player's game, in single player or while a save loads.
        if (Current.Game?.components.FirstOrDefault(component => component.GetType() == forge) is { } spellforge)
            Multiplayer.SendNow(spellforge);
    }
}
