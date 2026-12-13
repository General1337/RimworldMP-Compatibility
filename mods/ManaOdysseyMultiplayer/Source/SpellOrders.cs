using System.Reflection;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace ManaOdysseyMultiplayer;

[StaticConstructorOnStartup]
internal static class SpellOrders
{
    private const string Package = "jellycreative.amanaodyssey";
    private const int OrderVersion = 3;
    private const string PatchId = "rimworldmultiplayer.manaodyssey";
    private static readonly HashSet<Guid> SupportedAssemblies = new()
    {
        new("aba3c2e4-bbf7-42d9-9516-79d2a61c2266"), // 1.0.3
        new("7a80e629-2800-41c1-8bc4-8298ee9d06bb"), // 1.0.4
        new("782b25e7-0948-485d-9c50-727f0e8e2f6e"), // 1.0.5
    };

    // The releases from 1.0.4 on keep the visuals and Council state these parts replay.
    private static readonly HashSet<Guid> SameVisualsAndCouncil = new()
    {
        new("7a80e629-2800-41c1-8bc4-8298ee9d06bb"), // 1.0.4
        new("782b25e7-0948-485d-9c50-727f0e8e2f6e"), // 1.0.5
    };

    internal static bool DrawsSameVisuals(Assembly assembly) =>
        SameVisualsAndCouncil.Contains(assembly.ManifestModule.ModuleVersionId);
    private static readonly Bindings? Native;
    private static readonly string? ActionId;
    [ThreadStatic]
    private static bool applyingOrder;

    static SpellOrders()
    {
        if (!Multiplayer.Available ||
            !Multiplayer.Supports(nameof(Multiplayer.RegisterAction)) ||
            !Multiplayer.Supports(nameof(Multiplayer.ControlRefusal)) ||
            // Map targets as action arguments arrive with API 10. On an older host
            // Rimworld Multiplayer's built-in Mana Odyssey support stays in charge.
            Multiplayer.HostApiVersion < 10)
            return;

        var assembly = LoadedModManager.RunningModsListForReading
            .Where(mod => string.Equals(mod.PackageIdPlayerFacing, Package, StringComparison.OrdinalIgnoreCase))
            .SelectMany(mod => mod.assemblies.loadedAssemblies)
            .FirstOrDefault(candidate => SupportedAssemblies.Contains(candidate.ManifestModule.ModuleVersionId));
        if (assembly == null) return;

        Native = Bindings.From(assembly);
        if (Native == null) return;

        ActionId = Multiplayer.RegisterAction(typeof(SpellOrders), nameof(CastSpell), version: OrderVersion,
            policy: ActionPolicy.CancelNullArguments);
        if (string.IsNullOrEmpty(ActionId)) return;

        var harmony = new Harmony(PatchId);
        harmony.Patch(Native.Order,
            prefix: new HarmonyMethod(typeof(SpellOrders), nameof(SendPlayerOrder)));
        var parts = new List<string>();
        // Counts this add-on's own prefixes, postfixes, transpilers and finalizers: two parts can hook one Mana method.
        int Hooks() => harmony.GetPatchedMethods().Sum(method => Harmony.GetPatchInfo(method) is not { } info ? 0 :
            info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers).Count(patch => patch.owner == harmony.Id));
        void Start(string name, Action install)
        {
            int before = Hooks();
            install();
            parts.Add(name + " " + (Hooks() - before));
        }
        Start("held", () => HeldSpells.Install(assembly, harmony, Native.SpellType, Native.ContextFor, Native.CanAim));
        Start("visuals", () => SpellVisuals.Install(assembly, harmony));
        Start("forge", () => ForgeDeletion.Install(assembly, harmony));
        Start("summons", () => SummonSpells.Install(assembly, harmony, Native.SpellType));
        Start("bribes", () => CouncilBribes.Install(assembly, harmony));
        Start("council", () => CouncilColonies.Install(assembly, harmony));
        Start("clocks", () => ColonyClocks.Install(assembly, harmony));
        Start("auras", () => HediffAuras.Install(assembly, harmony));
        Start("orders", () => KeepOrders.Install(assembly, harmony));
        Start("training", () => StrangerTraining.Install(assembly, harmony));
        Start("definitions", () => ForgedDefinitions.Install(assembly, harmony));
        // One line naming each part and how many game methods it hooked: a part with 0 did not start.
        Log.Message("[Mana Odyssey Multiplayer] started on " + assembly.GetName().Version + " (" +
            assembly.ManifestModule.ModuleVersionId + "): " + string.Join(", ", parts));

        // Tell Rimworld Multiplayer that this add-on handles Mana Odyssey itself, so
        // its built-in fallback for Mana Odyssey casts, stranger training and forged
        // definitions on reload stands aside.
        if (Multiplayer.Supports(nameof(Multiplayer.RegisterCompatibilityFor)))
            Multiplayer.RegisterCompatibilityFor(typeof(SpellOrders), Package);
    }

    internal static bool IsLearned(Pawn caster, Def spell) => Native?.IsLearned(caster, spell) == true;
    internal static bool Knows(Pawn caster, Def spell) => Native?.SourceId(caster, spell) is >= 0;

    private static bool SendPlayerOrder(object __0, LocalTargetInfo __1, LocalTargetInfo __2)
    {
        if (!Multiplayer.InSession || applyingOrder || Native is not { } native ||
            !__1.IsValid ||
            native.ContextCaster.GetValue(__0) is not Pawn { Map: { } map } caster ||
            native.ContextSpell.GetValue(__0) is not Def spell ||
            native.AimMode(spell) == null || native.SourceId(caster, spell) is not (>= 0 and var sourceId))
            return true;

        if (Multiplayer.CanControl(Multiplayer.LocalPlayer, caster))
        {
            // The target may be an enemy, a war enemy's pawn or a neutral object.
            // It travels as a map target; the host checks it is on the caster's
            // map and applies the spell's native aim rules.
            Multiplayer.RequestAction(ActionId!, OrderVersion, new object?[]
            {
                caster, map, spell.defName, sourceId, __1, __2,
            });
        }
        // Only the host creates the job and its matching native spell request.
        return false;
    }

    private static bool CastSpell(Pawn caster, Map map, string spellName, int sourceId, LocalTargetInfo aimed, LocalTargetInfo aimedEnd)
    {
        if (Native is not { } native || !Multiplayer.IsHost || !caster.Spawned || caster.Map != map ||
            !Multiplayer.CanControl(Multiplayer.CurrentPlayer, caster) || spellName.Length > 128 || sourceId < 0)
            return false;

        if (GenDefDatabase.GetDefSilentFail(native.SpellType, spellName, false) is not Def spell ||
            native.AimMode(spell) is not string aim || native.SourceId(caster, spell) != sourceId ||
            native.CanCast.Invoke(null, new object?[] { caster, spell, null }) is not true ||
            native.ContextFor.Invoke(null, new object[] { caster, spell }) is not { } context)
            return false;

        if (aim != "Line" && aimedEnd.IsValid)
            return false;

        var start = aimed.Cell;
        var target = aim switch
        {
            "Self" when aimed.Thing == caster => new LocalTargetInfo(caster),
            "Thing" when aimed.HasThing => OnMap(aimed, map),
            "Point" or "Direction" or "Line" when !aimed.HasThing && aimed.IsValid && start.InBounds(map) => new LocalTargetInfo(start),
            _ => LocalTargetInfo.Invalid,
        };
        if (!target.IsValid || (aim != "Self" && native.CanAim.Invoke(null, new[] { context, (object)target }) is not true))
            return false;

        var endTarget = LocalTargetInfo.Invalid;
        if (aim == "Line")
        {
            var end = aimedEnd.Cell;
            if (aimedEnd.HasThing || !aimedEnd.IsValid || !end.InBounds(map) ||
                native.LineFits.Invoke(null, new[] { context, (object)start, new LocalTargetInfo(end) }) is not true)
                return false;
            endTarget = new LocalTargetInfo((IntVec3)native.ClampLine.Invoke(null, new[] { context, (object)start, end })!);
        }
        applyingOrder = true;
        try
        {
            native.Order.Invoke(null, new[] { context, (object)target, endTarget });
        }
        finally
        {
            applyingOrder = false;
        }
        return true;
    }

    // A map target from a player's order: a cell on the map, or a thing that is
    // still there.
    internal static LocalTargetInfo OnMap(LocalTargetInfo target, Map map) =>
        target.HasThing
            ? target.Thing is { Spawned: true, Destroyed: false } thing && thing.Map == map ? target : LocalTargetInfo.Invalid
            : target.IsValid && target.Cell.InBounds(map) ? target : LocalTargetInfo.Invalid;

    private sealed record Bindings(Type SpellType, Type CoreType, FieldInfo ContextCaster, FieldInfo ContextSpell,
        FieldInfo Cast, FieldInfo Aim, MethodInfo LevelOf, MethodInfo CanCast, MethodInfo ContextFor,
        MethodInfo CanAim, MethodInfo LineFits, MethodInfo ClampLine, MethodInfo Order,
        PropertyInfo Forge, MethodInfo RecipeOf, FieldInfo RecipeOwner, MethodInfo ArtefactFor)
    {
        internal string? AimMode(Def spell) =>
            spell.GetType() == SpellType && Cast.GetValue(spell) is { } cast
                ? Aim.GetValue(cast)?.ToString()
                : null;

        internal bool IsLearned(Pawn caster, Def spell) =>
            caster.AllComps.FirstOrDefault(CoreType.IsInstanceOfType) is { } core &&
            LevelOf.Invoke(core, new object[] { spell }) is int level && level > 0;

        // An artefact order identifies the exact equipped or worn item that grants
        // the spell. The host checks that the same native source still grants it.
        internal int SourceId(Pawn caster, Def spell)
        {
            if (spell.defName.StartsWith("MO_Forged_", StringComparison.Ordinal))
            {
                return IsLearned(caster, spell) && Forge.GetValue(null) is { } forge &&
                    RecipeOf.Invoke(forge, new object[] { spell }) is { } recipe &&
                    ReferenceEquals(RecipeOwner.GetValue(recipe), caster) ? 0 : -1;
            }

            if (IsLearned(caster, spell)) return 0;
            return ArtefactFor.Invoke(null, new object[] { caster, spell }) is ThingComp { parent: { Destroyed: false } item }
                && item.thingIDNumber > 0 ? item.thingIDNumber : -1;
        }

        internal static Bindings? From(Assembly assembly)
        {
            var spell = assembly.GetType("ManaOdyssey.SpellDef");
            var core = assembly.GetType("ManaOdyssey.Core.CompManaCore");
            var context = assembly.GetType("ManaOdyssey.SpellContext");
            var aiming = assembly.GetType("ManaOdyssey.ManaAim");
            var utility = assembly.GetType("ManaOdyssey.ManaCastUtility");
            var forge = assembly.GetType("ManaOdyssey.Forge.GameComponent_Spellforge");
            var recipe = assembly.GetType("ManaOdyssey.Forge.SpellRecipe");
            var artefact = assembly.GetType("ManaOdyssey.Artefacts.Artefact");
            if (spell == null || core == null || context == null || aiming == null || utility == null ||
                forge == null || recipe == null || artefact == null)
                return null;

            var contextCaster = AccessTools.DeclaredField(context, "caster");
            var contextSpell = AccessTools.DeclaredField(context, "spell");
            var cast = AccessTools.DeclaredField(spell, "cast");
            var aim = cast == null ? null : AccessTools.DeclaredField(cast.FieldType, "aim");
            var level = AccessTools.DeclaredMethod(core, "LevelOf", new[] { spell });
            var canCast = AccessTools.DeclaredMethod(utility, "CanCast",
                new[] { typeof(Pawn), spell, typeof(string).MakeByRefType() });
            var contextFor = AccessTools.DeclaredMethod(utility, "ContextFor", new[] { typeof(Pawn), spell });
            var canAim = AccessTools.DeclaredMethod(aiming, "CanAim", new[] { context, typeof(LocalTargetInfo) });
            var lineFits = AccessTools.DeclaredMethod(aiming, "LineFits", new[] { context, typeof(IntVec3), typeof(LocalTargetInfo) });
            var clampLine = AccessTools.DeclaredMethod(aiming, "ClampLine", new[] { context, typeof(IntVec3), typeof(IntVec3) });
            var order = AccessTools.DeclaredMethod(aiming, "Order",
                new[] { context, typeof(LocalTargetInfo), typeof(LocalTargetInfo) });
            var forgeGet = AccessTools.DeclaredProperty(forge, "Get");
            var recipeOf = AccessTools.DeclaredMethod(forge, "RecipeOf", new[] { spell });
            var recipeOwner = AccessTools.DeclaredField(recipe, "owner");
            var artefactFor = AccessTools.DeclaredMethod(artefact, "For", new[] { typeof(Pawn), spell });
            if (contextCaster?.FieldType != typeof(Pawn) || contextSpell?.FieldType != spell ||
                cast == null || aim == null || level is not { IsStatic: false } || level.ReturnType != typeof(int) ||
                canCast is not { IsStatic: true } || canCast.ReturnType != typeof(bool) ||
                contextFor is not { IsStatic: true } || contextFor.ReturnType != context ||
                canAim is not { IsStatic: true } || canAim.ReturnType != typeof(bool) ||
                lineFits is not { IsStatic: true } || lineFits.ReturnType != typeof(bool) ||
                clampLine is not { IsStatic: true } || clampLine.ReturnType != typeof(IntVec3) ||
                order is not { IsStatic: true } || order.ReturnType != typeof(void) ||
                forgeGet?.GetMethod is not { IsStatic: true } || forgeGet.PropertyType != forge ||
                recipeOf is not { IsStatic: false } || recipeOf.ReturnType != recipe ||
                recipeOwner?.FieldType != typeof(Pawn) || artefactFor is not { IsStatic: true } ||
                !typeof(ThingComp).IsAssignableFrom(artefactFor.ReturnType))
                return null;

            return new(spell, core, contextCaster, contextSpell, cast, aim, level, canCast, contextFor,
                canAim, lineFits, clampLine, order, forgeGet, recipeOf, recipeOwner, artefactFor);
        }
    }
}
