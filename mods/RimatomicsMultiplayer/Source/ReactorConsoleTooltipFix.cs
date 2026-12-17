using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace RimatomicsMultiplayer;

/// <summary>
/// Rimatomics 1.7 passes five arguments to the "SlotBreakdown" tooltip, while several
/// translations (Chinese, French, Polish, Russian, Spanish...) still contain a sixth
/// placeholder {5}. RimWorld's formatter logs "Could not resolve symbol 5" on every hover
/// of a fuel slot. This transpiler only replaces that one call in Dialog_ReactorConsole.drawSlot:
/// when the active translation still has a {5} line it is dropped, then the remaining five
/// arguments are formatted exactly as before. No save or gameplay data is touched.
/// </summary>
[StaticConstructorOnStartup]
internal static class ReactorConsoleTooltipFix
{
    private const string Tag = "[Rimatomics Multiplayer] ";

    private static readonly Type? DialogType = AccessTools.TypeByName("Rimatomics.Dialog_ReactorConsole");
    private static readonly MethodInfo? FiveArgTranslate = AccessTools.DeclaredMethod(
        typeof(TranslatorFormattedStringExtensions), nameof(TranslatorFormattedStringExtensions.Translate),
        new[] { typeof(string), typeof(NamedArgument), typeof(NamedArgument), typeof(NamedArgument), typeof(NamedArgument), typeof(NamedArgument) });
    private static readonly MethodInfo Replacement = AccessTools.DeclaredMethod(
        typeof(ReactorConsoleTooltipFix), nameof(SlotBreakdown))!;

    static ReactorConsoleTooltipFix()
    {
        if (!Multiplayer.Available)
            return;

        var drawSlot = DialogType == null ? null
            : AccessTools.DeclaredMethod(DialogType, "drawSlot", new[] { typeof(Rect), typeof(int) });
        if (drawSlot == null || FiveArgTranslate == null)
        {
            Log.Warning(Tag + "SlotBreakdown tooltip fix skipped: Rimatomics members missing.");
            return;
        }

        try
        {
            var harmony = new Harmony("rimworldmultiplayer.rimatomics.tooltip");
            harmony.Patch(drawSlot, transpiler: new HarmonyMethod(typeof(ReactorConsoleTooltipFix), nameof(Transpiler)));
            Log.Message(Tag + "SlotBreakdown tooltip argument fix installed.");
        }
        catch (Exception e)
        {
            Log.Warning(Tag + "failed to install SlotBreakdown tooltip fix: " + e.Message);
        }
    }

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        bool replaced = false;
        foreach (var instruction in instructions)
        {
            if (!replaced && instruction.Calls(FiveArgTranslate!))
            {
                replaced = true;
                instruction.opcode = System.Reflection.Emit.OpCodes.Call;
                instruction.operand = Replacement;
            }
            yield return instruction;
        }
        if (!replaced)
            Log.Warning(Tag + "SlotBreakdown tooltip call not found; translation mismatch left as is.");
    }

    /// <summary>Replacement for Translate("SlotBreakdown", five NamedArguments).</summary>
    private static TaggedString SlotBreakdown(string key, NamedArgument arg1, NamedArgument arg2,
        NamedArgument arg3, NamedArgument arg4, NamedArgument arg5)
    {
        string template = Translator.Translate(key);
        if (template.Contains("{5}", StringComparison.Ordinal))
        {
            var kept = new List<string>();
            foreach (string line in template.Split('\n'))
                if (!line.Contains("{5}", StringComparison.Ordinal))
                    kept.Add(line);
            template = string.Join("\n", kept);
        }
        return GrammarResolverSimpleStringExtensions.Formatted(template, arg1, arg2, arg3, arg4, arg5);
    }
}
