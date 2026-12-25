using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace VanillaTradingBankMultiplayer;

internal static class GuestBankDefinitions
{
    private static FieldInfo? Instance;
    private static FieldInfo? Banks;
    private static FieldInfo? Parent;
    private static FieldInfo? Extension;
    private static MethodInfo? Definition;
    private static FieldInfo? WindowBank;
    private static FieldInfo? WindowFaction;

    internal static void Install(Assembly assembly, Type window, Type bank)
    {
        if (!Multiplayer.Supports(nameof(Multiplayer.LocalPlayer)) || !Multiplayer.Supports(nameof(Multiplayer.Players)))
            return;
        var harmony = new Harmony("rimworldmultiplayer.vanillatradingbank.guestdefinitions");
        try
        {
            var manager = assembly.GetType("VanillaTradingExpanded.TradingManager");
            var terminal = assembly.GetType("VanillaTradingExpanded.Building_TradingTerminal");
            var extension = assembly.GetType("VanillaTradingExpanded.BankExtension");
            var utilities = assembly.GetType("VanillaTradingExpanded.Utils");
            if (manager == null || terminal == null || extension == null || utilities == null
                || !typeof(DefModExtension).IsAssignableFrom(extension))
                throw new InvalidOperationException("The bank definition types changed.");

            Instance = AccessTools.DeclaredField(manager, "Instance");
            Banks = AccessTools.DeclaredField(manager, "banksByFaction");
            Parent = AccessTools.DeclaredField(bank, "parentFaction");
            Extension = AccessTools.DeclaredField(bank, "bankExtension");
            var menu = AccessTools.DeclaredMethod(terminal, "GetBankOptions", new[] { typeof(Pawn) });
            var stateMachine = menu?.GetCustomAttribute<IteratorStateMachineAttribute>()?.StateMachineType;
            var iterator = stateMachine == null ? null : AccessTools.DeclaredMethod(stateMachine, "MoveNext", Type.EmptyTypes);
            var constructor = AccessTools.DeclaredConstructor(window, new[] { typeof(Pawn), typeof(Faction) });
            WindowBank = AccessTools.DeclaredField(window, "bank");
            WindowFaction = AccessTools.DeclaredField(window, "faction");
            var draw = AccessTools.DeclaredMethod(window, "DoWindowContents", new[] { typeof(UnityEngine.Rect) });
            var getBank = AccessTools.DeclaredMethod(utilities, "GetBank", new[] { typeof(Faction) });
            var startup = AccessTools.DeclaredMethod(manager, "GenerateAllStartingBanks", Type.EmptyTypes);
            Definition = typeof(Def).GetMethods(BindingFlags.Public | BindingFlags.Instance).Single(method =>
                method.Name == nameof(Def.GetModExtension) && method.IsGenericMethodDefinition && method.GetParameters().Length == 0)
                .MakeGenericMethod(extension);

            if (Instance?.FieldType != manager || !Instance.IsStatic || Banks == null || !typeof(IDictionary).IsAssignableFrom(Banks.FieldType)
                || Parent?.FieldType != typeof(Faction) || Extension?.FieldType != extension || Extension.IsInitOnly
                || menu?.ReturnType != typeof(IEnumerable<FloatMenuOption>) || iterator == null || constructor == null
                || getBank?.ReturnType != bank || startup == null
                || WindowBank?.FieldType != bank || WindowFaction?.FieldType != typeof(Faction) || draw == null
                || !PatchProcessor.GetOriginalInstructions(iterator).Any(instruction => instruction.LoadsField(Extension))
                || !PatchProcessor.GetOriginalInstructions(constructor).Any(instruction => instruction.Calls(getBank))
                || !PatchProcessor.GetOriginalInstructions(startup).Any(instruction => instruction.Calls(Definition)))
                throw new InvalidOperationException("The native bank menu, window, or definition lookup changed.");

            harmony.Patch(menu, prefix: new HarmonyMethod(typeof(GuestBankDefinitions), nameof(BeforeMenu)));
            harmony.Patch(constructor, prefix: new HarmonyMethod(typeof(GuestBankDefinitions), nameof(BeforeWindow)));
            harmony.Patch(draw, prefix: new HarmonyMethod(typeof(GuestBankDefinitions), nameof(BeforeDraw)));
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(harmony.Id);
            Log.Warning("[Vanilla Trading Bank Multiplayer] Guest bank definitions were skipped. " + error.Message);
        }
    }

    private static IDictionary? GuestBanks(Pawn pawn)
    {
        if (!Multiplayer.InSession || Multiplayer.IsHost || !pawn.Spawned || pawn.Faction != Faction.OfPlayer)
            return null;
        int slot = Multiplayer.LocalPlayer;
        if (Multiplayer.CurrentPlayer != slot || Multiplayer.Player(slot) is not { Connected: true, IsHost: false, IsSpectator: false })
            return null;
        return Instance!.GetValue(null) is { } manager ? Banks!.GetValue(manager) as IDictionary : null;
    }

    private static void RestoreDefinition(Faction faction, object bank)
    {
        // Only the original configured faction bank. Vanilla Trading Expanded
        // can choose fallbacks during startup, outside this guest view.
        if (!ReferenceEquals(Parent!.GetValue(bank), faction) || Extension!.GetValue(bank) != null) return;
        if (Definition!.Invoke(faction.def, null) is { } extension)
            Extension.SetValue(bank, extension);
    }

    private static void BeforeMenu(Pawn __0)
    {
        if (GuestBanks(__0) is not { } banks) return;
        foreach (DictionaryEntry entry in banks)
            if (entry.Key is Faction faction && entry.Value is { } bank)
                RestoreDefinition(faction, bank);
    }

    // The host's newer bank record replaces the one an open window shows, and
    // arrives without its definition.
    private static void BeforeDraw(object __instance)
    {
        if (!Multiplayer.InSession || Multiplayer.IsHost) return;
        if (WindowBank!.GetValue(__instance) is { } bank && WindowFaction!.GetValue(__instance) is Faction faction)
            RestoreDefinition(faction, bank);
    }

    private static void BeforeWindow(Pawn __0, Faction __1)
    {
        if (__1 != null && GuestBanks(__0) is { } banks && banks[__1] is { } bank)
            RestoreDefinition(__1, bank);
    }
}
