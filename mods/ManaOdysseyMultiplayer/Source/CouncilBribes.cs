using System.Globalization;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace ManaOdysseyMultiplayer;

internal static class CouncilBribes
{
    private static Bindings? Native;
    private static string? QuoteAction;
    private static string? PayAction;
    private static string? DemandAction;
    private static string? OpenFeeAction;

    [ThreadStatic]
    private static PaymentScope? payment;

    [ThreadStatic] private static bool openingPanel;
    [ThreadStatic] private static int? displayedFee;

    internal static bool Installed => Native != null;

    internal static void Install(Assembly assembly, Harmony harmony)
    {
        if (!Multiplayer.Supports(nameof(Multiplayer.RegisterLocalMethod)) ||
            Bindings.From(assembly) is not { } native ||
            // API 9: the colony that owns each stack and a colony faction scope.
            !Multiplayer.Supports(nameof(Multiplayer.ThingColony)) ||
            !Multiplayer.Supports(nameof(Multiplayer.ColonyScope)) ||
            Multiplayer.RegisterLocalMethod(typeof(Confirmation), nameof(Confirmation.Pay))?
                .StartsWith("installed|", StringComparison.Ordinal) != true)
            return;

        QuoteAction = Multiplayer.RegisterAction(typeof(CouncilBribes), nameof(QuoteBribe),
            policy: ActionPolicy.CancelNullArguments);
        PayAction = Multiplayer.RegisterAction(typeof(CouncilBribes), nameof(PayBribe),
            policy: ActionPolicy.CancelNullArguments);
        if (string.IsNullOrEmpty(QuoteAction) || string.IsNullOrEmpty(PayAction)) return;

        DemandAction = Multiplayer.RegisterAction(typeof(CouncilBribes), nameof(AnswerDemand),
            policy: ActionPolicy.CancelNullArguments);
        Multiplayer.RegisterLocalMethod(typeof(DemandDecision), nameof(DemandDecision.Accept));
        Multiplayer.RegisterLocalMethod(typeof(DemandDecision), nameof(DemandDecision.Decline));
        OpenFeeAction = Multiplayer.RegisterAction(typeof(CouncilBribes), nameof(PanelFee),
            policy: ActionPolicy.CancelNullArguments);
        Native = native;
        harmony.Patch(native.ClickBribe, prefix: new HarmonyMethod(typeof(CouncilBribes), nameof(AskHost)));
        harmony.Patch(native.BribeMap, prefix: new HarmonyMethod(typeof(CouncilBribes), nameof(UseQuotedMap)));
        if (!string.IsNullOrEmpty(OpenFeeAction))
        {
            harmony.Patch(native.WindowOpen, prefix: new HarmonyMethod(typeof(CouncilBribes), nameof(AskPanelFee)));
            harmony.Patch(native.BribeFee, prefix: new HarmonyMethod(typeof(CouncilBribes), nameof(UseDisplayedFee)));
        }
        if (!string.IsNullOrEmpty(DemandAction))
            harmony.Patch(native.DemandChoices, postfix: new HarmonyMethod(typeof(CouncilBribes), nameof(RouteDemandChoices)));
        harmony.Patch(native.Silver, postfix: new HarmonyMethod(typeof(CouncilBribes), nameof(UsePayersSilver)));
    }

    private static bool AskPanelFee()
    {
        if (!CouncilColonies.Separate || openingPanel || Native is not { } native ||
            Current.Game is not { } game || CouncilColonies.HomeMap(Faction.OfPlayer, Find.CurrentMap) is not { } map)
            return true;

        Multiplayer.RequestAction(OpenFeeAction!, 1, new object?[] { map }, (status, result, _) =>
        {
            if (Current.Game != game) return;
            using var local = Multiplayer.LocalScope();
            openingPanel = true;
            displayedFee = status == ActionStatus.Completed && result is int fee && fee >= 0 ? fee : null;
            try
            {
                native.WindowOpen.Invoke(null, null);
            }
            finally
            {
                displayedFee = null;
                openingPanel = false;
            }
        });
        return false;
    }

    private static bool UseDisplayedFee(ref int __result)
    {
        if (displayedFee is not { } fee) return true;
        __result = fee;
        return false;
    }

    private static int PanelFee(Map map)
    {
        if (!TryScope(map, out var scope, out var notoriety) || scope.Faction is not { } owner) return -1;
        using var colony = new CouncilColonies.Scope(owner);
        var previous = payment;
        payment = scope;
        try
        {
            return (int)Native!.BribeFee.Invoke(notoriety, null)!;
        }
        finally
        {
            payment = previous;
        }
    }

    private static bool AskHost(Window __instance)
    {
        if (!Multiplayer.InSession || Native is not { } native) return true;
        var map = CouncilColonies.Separate
            ? CouncilColonies.HomeMap(Faction.OfPlayer, Find.CurrentMap)
            : Find.CurrentMap;
        if (!CouncilColonies.Separate && (map == null || !HasPawn(map, Multiplayer.LocalPlayer)))
            map = Find.Maps.FirstOrDefault(candidate => HasPawn(candidate, Multiplayer.LocalPlayer));
        if (map == null) return false;

        Multiplayer.RequestAction(QuoteAction!, 1, new object?[] { map }, (status, result, _) =>
        {
            if (status != ActionStatus.Completed || result is not string reply ||
                !Find.WindowStack.Windows.Contains(__instance))
                return;
            if (!int.TryParse(reply, NumberStyles.None, CultureInfo.InvariantCulture, out int fee))
            {
                if (reply.Length > 0) Messages.Message(reply, MessageTypeDefOf.RejectInput, false);
                return;
            }

            var days = (float)native.BribeDays.GetValue(null)!;
            var confirmation = new Confirmation(__instance, map, fee);
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("MO_Bribe_Confirm".Translate(
                fee.ToString("N0").Named("FEE"), days.ToString("0").Named("DAYS")), confirmation.Pay));
        });
        return false;
    }

    private static string QuoteBribe(Map map)
    {
        if (!TryScope(map, out var scope, out var notoriety)) return "";
        using var colony = scope.Faction is { } owner ? new CouncilColonies.Scope(owner) : (CouncilColonies.Scope?)null;
        var previous = payment;
        payment = scope;
        try
        {
            return Native!.CannotBribe.Invoke(notoriety, null) as string ??
                ((int)Native.BribeFee.Invoke(notoriety, null)!).ToString(CultureInfo.InvariantCulture);
        }
        finally
        {
            payment = previous;
        }
    }

    private static bool PayBribe(Map map, int quotedFee)
    {
        if (quotedFee < 0 || !TryScope(map, out var scope, out var notoriety)) return false;
        using var colony = scope.Faction is { } owner ? new CouncilColonies.Scope(owner) : (CouncilColonies.Scope?)null;
        var previous = payment;
        payment = scope;
        try
        {
            return Native!.BribeFee.Invoke(notoriety, null) is int fee && fee == quotedFee &&
                Native.Bribe.Invoke(notoriety, null) is true;
        }
        finally
        {
            payment = previous;
        }
    }

    private static bool TryScope(Map map, out PaymentScope scope, out object notoriety)
    {
        scope = null!;
        notoriety = null!;
        int player = Multiplayer.CurrentPlayer;
        if (!Multiplayer.IsHost || !map.IsPlayerHome ||
            Multiplayer.Player(player) is not { Connected: true, IsSpectator: false } member || member.Colony < 0)
            return false;

        Faction? owner = null;
        if (CouncilColonies.Separate)
        {
            owner = map.mapPawns.AllPawnsSpawned.FirstOrDefault(pawn => pawn.Faction?.IsPlayer == true &&
                pawn.RaceProps.Humanlike && !pawn.IsPrisoner && OwnerOf(pawn) == member.Colony &&
                Multiplayer.CanControl(player, pawn))?.Faction;
            if (owner == null || CouncilColonies.ForFaction(owner) is not { } state) return false;
            notoriety = state;
        }
        else
        {
            if (!HasPawn(map, player) || Native?.Notoriety.GetValue(null) is not { } state) return false;
            notoriety = state;
        }

        scope = new PaymentScope(map, member.Colony, owner);
        return true;
    }

    private static bool AnswerDemand(Map map, int id, bool pay)
    {
        if (!CouncilColonies.Separate || !TryScope(map, out var scope, out var notoriety) ||
            scope.Faction is not { } owner || Native!.DemandMap.GetValue(notoriety) != map ||
            Native.Pending.Invoke(notoriety, new object[] { id }) is not true)
            return false;

        using var colony = new CouncilColonies.Scope(owner);
        var previous = payment;
        payment = scope;
        try
        {
            Native.Answer.Invoke(notoriety, new object[] { pay });
            return Native.Pending.Invoke(notoriety, new object[] { id }) is false;
        }
        finally
        {
            payment = previous;
        }
    }

    private static void RouteDemandChoices(Letter __instance, ref IEnumerable<DiaOption> __result)
    {
        if (!CouncilColonies.Separate || Native is not { } native ||
            __instance.lookTargets?.targets.FirstOrDefault().Thing is not Pawn { Faction: { IsPlayer: true } owner } pawn)
            return;
        if (!Multiplayer.IsHost && owner != Faction.OfPlayer)
        {
            __result = new[] { new DiaOption("Close".Translate()) { resolveTree = true } };
            return;
        }
        if (CouncilColonies.ForFaction(owner) is not { } state ||
            native.DemandMap.GetValue(state) is not Map map ||
            native.LetterId.GetValue(__instance) is not int id ||
            OwnerOf(pawn) is not (> 0 and var colony))
            return;

        using var view = new CouncilColonies.Scope(owner);
        var previous = payment;
        payment = new PaymentScope(map, colony, owner);
        DiaOption[] options;
        try
        {
            options = __result.ToArray();
        }
        finally
        {
            payment = previous;
        }

        if (options.Length == 3)
        {
            var decision = new DemandDecision(map, id);
            options[0].action = decision.Accept;
            options[1].action = decision.Decline;
        }
        __result = options;
    }

    internal static IDisposable EnterEventColony(Faction owner) => Multiplayer.ColonyScope(owner);

    internal static int OwnerOf(Thing thing) => Multiplayer.ThingColony(thing);

    private static bool HasPawn(Map map, int player) => map.IsPlayerHome &&
        map.mapPawns.AllPawnsSpawned.Any(pawn => pawn.RaceProps.Humanlike && !pawn.IsPrisoner &&
            pawn.Faction?.IsPlayer == true && Multiplayer.CanControl(player, pawn));

    private static bool UseQuotedMap(ref Map? __result)
    {
        if (payment is { } scope)
        {
            __result = scope.Map;
            return false;
        }
        if (!CouncilColonies.Separate) return true;
        __result = CouncilColonies.HomeMap(CouncilColonies.ViewFaction, Find.CurrentMap);
        return false;
    }

    private static void UsePayersSilver(ref IEnumerable<Thing> __result, Map __0)
    {
        if (payment is { Colony: > 0 } scope && scope.Map == __0)
            __result = __result.Where(thing => OwnerOf(thing) == scope.Colony);
    }

    private sealed record PaymentScope(Map Map, int Colony, Faction? Faction);

    private sealed record DemandDecision(Map Map, int Id)
    {
        internal void Accept() => Send(true);
        internal void Decline() => Send(false);
        private void Send(bool pay)
        {
            // Workshop 0.54 replays a native choice on the host while the
            // original player is the active member. Keep that sender.
            if (Multiplayer.IsHost)
                AnswerDemand(Map, Id, pay);
            else
                Multiplayer.RequestAction(DemandAction!, 1, new object?[] { Map, Id, pay });
        }
    }

    private sealed record Confirmation(Window Window, Map Map, int Fee)
    {
        internal void Pay()
        {
            if (!Find.WindowStack.Windows.Contains(Window)) return;
            Multiplayer.RequestAction(PayAction!, 1, new object?[] { Map, Fee }, (status, result, _) =>
            {
                if (status == ActionStatus.Completed && result is true && Find.WindowStack.Windows.Contains(Window))
                    Window.Close();
            });
        }
    }

    private sealed record Bindings(PropertyInfo Notoriety, PropertyInfo BribeDays, MethodInfo BribeMap,
        MethodInfo ClickBribe, MethodInfo CannotBribe, MethodInfo BribeFee, MethodInfo Bribe, MethodInfo Silver,
        PropertyInfo DemandMap, MethodInfo Pending, MethodInfo Answer, MethodInfo DemandChoices, FieldInfo LetterId,
        MethodInfo WindowOpen)
    {
        internal static Bindings? From(Assembly assembly)
        {
            var notoriety = assembly.GetType("ManaOdyssey.Council.GameComponent_Notoriety");
            var events = assembly.GetType("ManaOdyssey.Council.CouncilEvents");
            var window = assembly.GetType("ManaOdyssey.Hud.Window_CouncilLetter");
            var letter = assembly.GetType("ManaOdyssey.Council.ChoiceLetter_CouncilDemand");
            if (notoriety == null || events == null || window == null || letter == null) return null;

            var singleton = AccessTools.DeclaredProperty(notoriety, "Self");
            var days = AccessTools.DeclaredProperty(notoriety, "BribeDays");
            var map = AccessTools.DeclaredPropertyGetter(notoriety, "BribeMap");
            var click = AccessTools.DeclaredMethod(window, "ClickBribe", Type.EmptyTypes);
            var open = AccessTools.DeclaredMethod(window, "Open", Type.EmptyTypes);
            var refuse = AccessTools.DeclaredMethod(notoriety, "CannotBribe", Type.EmptyTypes);
            var fee = AccessTools.DeclaredMethod(notoriety, "BribeFee", Type.EmptyTypes);
            var bribe = AccessTools.DeclaredMethod(notoriety, "Bribe", Type.EmptyTypes);
            var silver = AccessTools.DeclaredMethod(events, "Silver", new[] { typeof(Map) });
            var demandMap = AccessTools.DeclaredProperty(notoriety, "DemandMap");
            var pending = AccessTools.DeclaredMethod(notoriety, "Pending", new[] { typeof(int) });
            var answer = AccessTools.DeclaredMethod(notoriety, "Answer", new[] { typeof(bool) });
            var choices = AccessTools.DeclaredPropertyGetter(letter, "Choices");
            var letterId = AccessTools.DeclaredField(letter, "id");
            if (demandMap?.PropertyType != typeof(Map) || pending?.ReturnType != typeof(bool) ||
                answer?.ReturnType != typeof(void) || choices?.ReturnType != typeof(IEnumerable<DiaOption>) ||
                letterId?.FieldType != typeof(int) || open is not { IsStatic: true } ||
                open.ReturnType != typeof(void)) return null;
            if (singleton?.PropertyType != notoriety || days?.PropertyType != typeof(float) ||
                map?.ReturnType != typeof(Map) || click?.ReturnType != typeof(void) ||
                refuse?.ReturnType != typeof(string) || fee?.ReturnType != typeof(int) ||
                bribe?.ReturnType != typeof(bool) || silver?.ReturnType != typeof(IEnumerable<Thing>))
                return null;
            return new(singleton, days, map, click, refuse, fee, bribe, silver, demandMap, pending, answer, choices, letterId, open);
        }
    }
}
