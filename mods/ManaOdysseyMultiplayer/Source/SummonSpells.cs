using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace ManaOdysseyMultiplayer;

internal static class SummonSpells
{
    private static Bindings? Native;
    private static string? CastAction;
    private static string? AutoAction;
    [ThreadStatic]
    private static bool applyingCast;

    internal static void Install(Assembly assembly, Harmony harmony, Type spellType)
    {
        if (Bindings.From(assembly, spellType) is not { } native) return;
        CastAction = Multiplayer.RegisterAction(typeof(SummonSpells), nameof(Cast), version: 2,
            policy: ActionPolicy.CancelNullArguments);
        AutoAction = Multiplayer.RegisterAction(typeof(SummonSpells), nameof(SetAuto),
            policy: ActionPolicy.CancelNullArguments);
        if (string.IsNullOrEmpty(CastAction) || string.IsNullOrEmpty(AutoAction)) return;
        Native = native;
        harmony.Patch(native.CastAt, prefix: new HarmonyMethod(typeof(SummonSpells), nameof(SendCast)));
        harmony.Patch(native.GizmoOnGui,
            prefix: new HarmonyMethod(typeof(SummonSpells), nameof(ReadAutoBeforeClick)),
            postfix: new HarmonyMethod(typeof(SummonSpells), nameof(ForwardAutoChange)));

        var tick = AccessTools.DeclaredMethod(native.SummonType, "CompPostTickInterval",
            new[] { typeof(float).MakeByRefType(), typeof(int) });
        var follow = AccessTools.DeclaredMethod(native.SummonType, "Follow", Type.EmptyTypes);
        if (tick != null && follow != null)
        {
            var bindFaction = new HarmonyMethod(typeof(SummonSpells), nameof(UseMastersFaction));
            harmony.Patch(tick, transpiler: bindFaction);
            harmony.Patch(follow, transpiler: bindFaction);
        }
    }

    private static IEnumerable<CodeInstruction> UseMastersFaction(IEnumerable<CodeInstruction> instructions)
    {
        var ofPlayer = AccessTools.PropertyGetter(typeof(Faction), nameof(Faction.OfPlayer));
        var ownFaction = AccessTools.DeclaredMethod(typeof(SummonSpells), nameof(FactionForTravel));
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(ofPlayer))
            {
                yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                instruction.operand = ownFaction;
            }
            yield return instruction;
        }
    }

    private static Faction FactionForTravel(HediffComp summon)
    {
        // Native travel checks OfPlayer before letting a summon follow. The
        // authoritative world can tick a guest's summon in the host's faction
        // context. Use its own mage, then let stock Follow move it into Pocket.
        if (Multiplayer.InSession && Multiplayer.IsHost && Native?.Master.GetValue(summon) is Pawn master &&
            master.Faction is { IsPlayer: true } faction && faction == summon.Pawn.Faction)
            return faction;
        return Faction.OfPlayer;
    }

    private static bool SendCast(HediffComp __instance, Pawn __0, object __1, LocalTargetInfo __2)
    {
        if (!Multiplayer.InSession || applyingCast || Native is not { } native) return true;
        if (__2.IsValid && __0.Map is { } map && native.Spell.GetValue(__1) is Def spell &&
            CanCommand(native, Multiplayer.LocalPlayer, __instance, __0))
        {
            Multiplayer.RequestAction(CastAction!, 2, new object?[]
            {
                __0, map, spell.defName, __2,
            });
        }
        return false;
    }

    private sealed record AutoClick(HediffComp Summon, Pawn Pawn, object Entry, Def Spell, bool Before);

    private static void ReadAutoBeforeClick(Command __instance, out AutoClick? __state)
    {
        __state = null;
        if (!Multiplayer.InSession || Native is not { } native || Event.current is not { } input ||
            input.type != EventType.MouseDown || input.button != 1 ||
            native.CommandSummon.GetValue(__instance) is not HediffComp { Pawn: { } pawn } summon ||
            native.CommandEntry.GetValue(__instance) is not { } entry ||
            native.Spell.GetValue(entry) is not Def spell)
            return;
        __state = new AutoClick(summon, pawn, entry, spell, (bool)native.Auto.GetValue(entry)!);
    }

    private static void ForwardAutoChange(AutoClick? __state)
    {
        if (__state is not { } click || Native is not { } native ||
            native.Auto.GetValue(click.Entry) is not bool enabled || enabled == click.Before)
            return;

        // Let the original control perform its hit test and sound. Shared state
        // changes only when the host accepts the same toggle for this summon.
        native.Auto.SetValue(click.Entry, click.Before);
        if (CanCommand(native, Multiplayer.LocalPlayer, click.Summon, click.Pawn))
            Multiplayer.RequestAction(AutoAction!, 1, new object?[] { click.Pawn, click.Spell.defName, enabled });
    }

    private static bool Cast(Pawn pawn, Map map, string spellName, LocalTargetInfo aimed)
    {
        if (Native is not { } native || pawn.Map != map ||
            !TryGetEntry(native, pawn, spellName, out var summon, out var entry) ||
            native.Casting.GetValue(entry) is true ||
            (int)native.NextShot.GetValue(entry)! > Find.TickManager.TicksGame)
            return false;

        var target = SpellOrders.OnMap(aimed, map);
        if (!target.IsValid || !target.Cell.InBounds(map) ||
            !target.Cell.InHorDistOf(pawn.Position, native.Reach(summon, entry)) ||
            !GenSight.LineOfSight(pawn.Position, target.Cell, map, true) ||
            (native.Allies.GetValue(entry) is true &&
                (target.Thing is not Pawn ally || ally.HostileTo(pawn))))
            return false;

        applyingCast = true;
        try
        {
            native.CastAt.Invoke(summon, new[] { (object)pawn, entry, target });
            return native.Casting.GetValue(entry) is true;
        }
        finally
        {
            applyingCast = false;
        }
    }

    private static bool SetAuto(Pawn pawn, string spellName, bool enabled)
    {
        if (Native is not { } native || !TryGetEntry(native, pawn, spellName, out _, out var entry))
            return false;
        native.Auto.SetValue(entry, enabled);
        return true;
    }

    private static bool TryGetEntry(Bindings native, Pawn pawn, string spellName,
        out HediffComp summon, out object entry)
    {
        summon = null!;
        entry = null!;
        if (!Multiplayer.IsHost || !pawn.Spawned || pawn.Dead || pawn.Downed || spellName.Length > 128)
            return false;
        foreach (var hediff in pawn.health.hediffSet.hediffs.OfType<HediffWithComps>())
        {
            if (hediff.comps?.FirstOrDefault(native.SummonType.IsInstanceOfType) is not { } candidate ||
                !CanCommand(native, Multiplayer.CurrentPlayer, candidate, pawn) ||
                native.TimeUp.GetValue(candidate) is true ||
                native.Spells.GetValue(candidate) is not IList spells)
                continue;
            foreach (var spell in spells)
            {
                if (spell == null || native.Spell.GetValue(spell) is not Def definition ||
                    !string.Equals(definition.defName, spellName, StringComparison.Ordinal))
                    continue;
                summon = candidate;
                entry = spell;
                return true;
            }
        }
        return false;
    }

    private static bool CanCommand(Bindings native, int player, HediffComp summon, Pawn pawn) =>
        summon.Pawn == pawn && pawn.Spawned && native.Master.GetValue(summon) is Pawn { Dead: false, Destroyed: false } master &&
        master.Faction != null && master.Faction == pawn.Faction && Multiplayer.CanControl(player, master) &&
        Multiplayer.CanControl(player, pawn);

    private sealed record Bindings(Type SummonType, MethodInfo CastAt, MethodInfo GizmoOnGui,
        FieldInfo Master, FieldInfo Spells, FieldInfo Detect, PropertyInfo TimeUp,
        FieldInfo Spell, FieldInfo Range, FieldInfo Allies, FieldInfo NextShot, FieldInfo Auto, PropertyInfo Casting,
        FieldInfo CommandSummon, FieldInfo CommandEntry)
    {
        internal float Reach(HediffComp summon, object entry) =>
            Math.Max((float)Detect.GetValue(summon)!, (float)Range.GetValue(Spell.GetValue(entry))!);

        internal static Bindings? From(Assembly assembly, Type spellType)
        {
            var summon = assembly.GetType("ManaOdyssey.HediffComp_Summoned");
            var entry = assembly.GetType("ManaOdyssey.SummonSpell");
            var command = assembly.GetType("ManaOdyssey.Command_SummonSpell");
            if (summon == null || entry == null || command == null) return null;
            var castAt = AccessTools.DeclaredMethod(summon, "CastAt", new[] { typeof(Pawn), entry, typeof(LocalTargetInfo) });
            var gizmo = AccessTools.DeclaredMethod(command, "GizmoOnGUI",
                new[] { typeof(Vector2), typeof(float), typeof(GizmoRenderParms) });
            var master = AccessTools.DeclaredField(summon, "master");
            var spells = AccessTools.DeclaredField(summon, "spells");
            var detect = AccessTools.DeclaredField(summon, "detect");
            var timeUp = AccessTools.DeclaredProperty(summon, "TimeUp");
            var spell = AccessTools.DeclaredField(entry, "spell");
            var range = AccessTools.DeclaredField(spellType, "range");
            var allies = AccessTools.DeclaredField(entry, "allies");
            var nextShot = AccessTools.DeclaredField(entry, "nextShot");
            var auto = AccessTools.DeclaredField(entry, "auto");
            var casting = AccessTools.DeclaredProperty(entry, "Casting");
            var commandSummon = AccessTools.DeclaredField(command, "summon");
            var commandEntry = AccessTools.DeclaredField(command, "entry");
            if (castAt?.ReturnType != typeof(void) || gizmo?.ReturnType != typeof(GizmoResult) ||
                master?.FieldType != typeof(Pawn) || spells?.FieldType != typeof(List<>).MakeGenericType(entry) ||
                detect?.FieldType != typeof(float) || timeUp?.PropertyType != typeof(bool) ||
                spell?.FieldType != spellType || range?.FieldType != typeof(float) || allies?.FieldType != typeof(bool) ||
                nextShot?.FieldType != typeof(int) || auto?.FieldType != typeof(bool) || casting?.PropertyType != typeof(bool) ||
                commandSummon?.FieldType != summon || commandEntry?.FieldType != entry)
                return null;
            return new(summon, castAt, gizmo, master, spells, detect, timeUp, spell, range,
                allies, nextShot, auto, casting, commandSummon, commandEntry);
        }
    }
}
