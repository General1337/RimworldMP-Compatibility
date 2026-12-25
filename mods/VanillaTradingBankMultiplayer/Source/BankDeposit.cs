using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Globalization;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace VanillaTradingBankMultiplayer;

[StaticConstructorOnStartup]
internal static class BankDeposit
{
    private const string Package = "vanillaexpanded.vanillatradingexpanded";
    private static readonly MethodInfo? AvailableSilver;
    private static readonly FieldInfo? Negotiator;
    private static readonly FieldInfo? CachedSilver;
    private static readonly FieldInfo? Amount;
    private static readonly FieldInfo? ConfirmationWindow;
    private static readonly FieldInfo? ConfirmedSilver;
    private sealed record QuoteOwner(int Slot);
    private static readonly ConditionalWeakTable<Window, QuoteOwner> HostQuoteOwners = new();
    private static readonly ConditionalWeakTable<Window, HashSet<int>> GuestQuotes = new();

    static BankDeposit()
    {
        if (!Multiplayer.Supports(nameof(Multiplayer.ControlRefusal)) || !Multiplayer.Supports(nameof(Multiplayer.UseRefusal)))
            return;

        var assembly = LoadedModManager.RunningModsListForReading
            .FirstOrDefault(mod => mod.PackageIdPlayerFacing.Equals(Package, StringComparison.OrdinalIgnoreCase))
            ?.assemblies.loadedAssemblies.FirstOrDefault(loaded => loaded.GetName().Name == "VanillaTradingExpanded");
        if (assembly == null) return;

        var window = assembly.GetType("VanillaTradingExpanded.Window_Bank");
        var bank = assembly.GetType("VanillaTradingExpanded.Bank");
        var harmony = new Harmony("rimworldmultiplayer.vanillatradingbank.deposit");
        try
        {
            if (window == null || !typeof(Window).IsAssignableFrom(window) || bank == null)
                throw new InvalidOperationException("The bank window or bank changed.");
            AvailableSilver = AccessTools.DeclaredPropertyGetter(window, "AvailableSilver");
            Negotiator = AccessTools.DeclaredField(window, "negotiator");
            CachedSilver = AccessTools.DeclaredField(window, "cachedThings");
            Amount = AccessTools.DeclaredField(window, "amountToDepositOrWithdraw");
            var draw = AccessTools.DeclaredMethod(window, "DrawDepositAndWithdrawInfo");
            var deposit = AccessTools.DeclaredMethod(bank, "DepositSilver", new[] { typeof(List<Thing>), typeof(int) });
            if (AvailableSilver?.ReturnType != typeof(List<Thing>) || Negotiator?.FieldType != typeof(Pawn)
                || CachedSilver?.FieldType != typeof(List<Thing>) || Amount?.FieldType != typeof(int)
                || draw == null || deposit?.ReturnType != typeof(void))
                throw new InvalidOperationException("The bank deposit members changed.");

            var drawBody = PatchProcessor.GetOriginalInstructions(draw);
            var confirm = drawBody.Where(instruction => instruction.opcode == OpCodes.Ldftn)
                .Select(instruction => instruction.operand).OfType<MethodInfo>()
                .Where(method => method.DeclaringType?.DeclaringType == window && !method.IsStatic
                    && method.ReturnType == typeof(void) && method.GetParameters().Length == 0
                    && PatchProcessor.GetOriginalInstructions(method).Count(instruction => instruction.Calls(deposit)) == 1)
                .SingleOrDefault();
            if (confirm?.DeclaringType is not { } closure || drawBody.Count(instruction => instruction.Calls(AvailableSilver)) != 1)
                throw new InvalidOperationException("The bank confirmation callback changed.");
            ConfirmationWindow = AccessTools.DeclaredField(closure, "<>4__this");
            ConfirmedSilver = AccessTools.DeclaredField(closure, "silverThings");
            if (ConfirmationWindow?.FieldType != window || ConfirmedSilver?.FieldType != typeof(List<Thing>)
                || PatchProcessor.GetOriginalInstructions(confirm).Count(instruction => instruction.LoadsField(ConfirmedSilver)) != 1)
                throw new InvalidOperationException("The bank confirmation no longer uses the quoted silver.");

            var rule = Multiplayer.RegisterWindowRule(window, "player");
            if (rule == null || rule.StartsWith("refused|", StringComparison.Ordinal))
                throw new InvalidOperationException("The bank window could not register player routing.");

            var state = Multiplayer.RegisterWindowState(window, DescribeQuote, ApplyQuote);
            if (state == null || state.StartsWith("refused|", StringComparison.Ordinal))
                throw new InvalidOperationException("The authorized bank quote could not register.");

            harmony.Patch(AvailableSilver, postfix: new HarmonyMethod(typeof(BankDeposit), nameof(FilterQuote)));
            harmony.Patch(confirm, prefix: new HarmonyMethod(typeof(BankDeposit), nameof(RecheckConfirmation)));
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(harmony.Id);
            Log.Warning("[Vanilla Trading Bank Multiplayer] Bank deposit support was skipped. " + error.Message);
        }
        if (window != null && bank != null)
            GuestBankDefinitions.Install(assembly, window, bank);
    }

    private static bool AuthorityBank(Window window) => Multiplayer.IsHost
        && (Multiplayer.CurrentPlayer != Multiplayer.LocalPlayer || Find.WindowStack.IsOpen(window));

    private static string DescribeQuote(object window)
    {
        if (!Multiplayer.IsHost || window is not Window bankWindow) return "";
        var slot = Multiplayer.CurrentPlayer;
        if (slot != Multiplayer.LocalPlayer) HostQuoteOwners.GetValue(bankWindow, _ => new QuoteOwner(slot));
        if (!HostQuoteOwners.TryGetValue(bankWindow, out _) && !AuthorityBank(bankWindow)) return "";
        CachedSilver!.SetValue(window, null);
        var funds = (List<Thing>)AvailableSilver!.Invoke(window, null)!;
        return string.Join(",", funds.Select(thing => thing.thingIDNumber.ToString(CultureInfo.InvariantCulture)));
    }

    private static void ApplyQuote(object window, string quote)
    {
        var view = (Window)window;
        var ids = GuestQuotes.GetOrCreateValue(view);
        ids.Clear();
        foreach (var entry in quote.Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (int.TryParse(entry, NumberStyles.None, CultureInfo.InvariantCulture, out int id) && id > 0) ids.Add(id);
        CachedSilver!.SetValue(view, null);
    }

    private static void FilterQuote(Window __instance, ref List<Thing> __result)
    {
        if (!Multiplayer.InSession) return;
        if (!Multiplayer.IsHost)
        {
            __result = GuestQuotes.TryGetValue(__instance, out var allowed)
                ? __result.Where(thing => thing.Spawned && thing.stackCount > 0 && allowed.Contains(thing.thingIDNumber)).ToList()
                : new List<Thing>();
            return;
        }
        var pawn = Negotiator!.GetValue(__instance) as Pawn;
        var slot = HostQuoteOwners.TryGetValue(__instance, out var owner) ? owner.Slot : Multiplayer.CurrentPlayer;
        if (pawn?.Map is not { } map || Multiplayer.Player(slot) is not { Connected: true, IsSpectator: false }
            || !Multiplayer.CanControl(slot, pawn))
        {
            __result = new List<Thing>();
            return;
        }
        __result = __result.Where(silver => silver.Spawned && silver.Map == map && silver.stackCount > 0
            && Multiplayer.UseRefusal(slot, silver).Length == 0).ToList();
    }

    private static void RecheckConfirmation(object __instance)
    {
        if (!Multiplayer.InSession || ConfirmationWindow!.GetValue(__instance) is not Window window
            || Amount!.GetValue(window) is not int amount || amount <= 0)
            return;
        if (!AuthorityBank(window))
        {
            Amount.SetValue(window, 0);
            return;
        }

        var quoted = (List<Thing>)ConfirmedSilver!.GetValue(__instance)!;
        CachedSilver!.SetValue(window, null);
        if (Negotiator!.GetValue(window) is not Pawn { Map: not null })
        {
            Amount.SetValue(window, 0);
            return;
        }
        var available = (List<Thing>)AvailableSilver!.Invoke(window, null)!;
        var stillAvailable = quoted.Intersect(available).ToList();
        if (stillAvailable.Sum(silver => (long)silver.stackCount) >= amount)
            ConfirmedSilver.SetValue(__instance, stillAvailable);
        else
            Amount.SetValue(window, 0);
        // The original callback still clears its amount/cache. A zero amount skips both writes.
    }
}
