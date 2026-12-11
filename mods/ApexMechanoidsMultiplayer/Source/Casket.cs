using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;
using Verse.Sound;

namespace ApexMechanoidsMultiplayer;

// Mech command casket remote abilities. Every UI path (the casket ability
// gizmo, the per-mech gizmo, Reconnect and stasis-container float menus, and
// the targeter callbacks they open) ends in one of these comp methods:
// StartTo*, AddQuedAction*, EndActionWithSound, or the casket's Finish.
internal static class Casket
{
    // Native queue codes: 1 connect, 2 disconnect, 3 repair, 4 shield, 5 open stasis container.
    const int Queued = 10;
    static Type casketType = null!, compType = null!;
    static FieldInfo user = null!, cooldown = null!;
    static PropertyInfo canUse = null!;
    static MethodInfo addQueued = null!, endAction = null!, finish = null!, hasRepair = null!, hasShield = null!;
    static readonly MethodInfo[] start = new MethodInfo[6], check = new MethodInfo[6];
    static readonly Dictionary<MethodBase, int> ops = new();
    static string? orderAction, stopAction;

    internal static void Install(Assembly apex, Harmony harmony)
    {
        casketType = apex.GetType("ApexMechanoids.Building_MechCommandCasket", true)!;
        compType = apex.GetType("ApexMechanoids.CompRemoteMechCasketAbilities", true)!;
        var target = typeof(LocalTargetInfo);
        user = Net.Field(compType, "User", typeof(Pawn));
        cooldown = Net.Field(compType, "TicksForShieldcooldown", typeof(float));
        canUse = Net.Property(compType, "CanUseAbilities", typeof(bool));
        string[] names = { "", "Connect", "Disconnect", "Repair", "Shield", "HackStasisContainer" };
        string[] checks = { "", "CanRemoteConnect", "CanRemoteDisconnect", "CanRemoteRepair", "CanRemoteShield", "IsStasisContainerWithContent" };
        for (int op = 1; op <= 5; op++)
        {
            start[op] = Net.Method(compType, "StartTo" + names[op], target);
            check[op] = Net.Method(compType, checks[op], target);
            if (check[op].ReturnType != typeof(bool)) throw new MissingMethodException(compType.FullName, checks[op]);
            ops[start[op]] = op;
        }
        string[] queued = { "", "Connect", "Disconnect", "Repair", "Shield", "OpenStasisContainer" };
        for (int op = 1; op <= 5; op++)
            ops[Net.Method(compType, "AddQuedAction" + queued[op], target)] = Queued + op;
        addQueued = Net.Method(compType, "AddQuedAction", target, typeof(int));
        endAction = Net.Method(compType, "EndAction");
        var endWithSound = Net.Method(compType, "EndActionWithSound");
        finish = Net.Method(casketType, "Finish");
        hasRepair = Net.Method(compType, "HasImplantRepair");
        hasShield = Net.Method(compType, "HasImplantShield");
        var setPawn = Net.Method(compType, "ForceSetTargetPawn", typeof(Pawn), target.MakeByRefType());
        var setThing = Net.Method(compType, "ForceSetTargetThing", typeof(Thing), target.MakeByRefType());

        orderAction = Multiplayer.RegisterAction(typeof(Casket), nameof(CasketOrder));
        stopAction = Multiplayer.RegisterAction(typeof(Casket), nameof(CasketStop));
        if (string.IsNullOrEmpty(orderAction) || string.IsNullOrEmpty(stopAction))
            throw new InvalidOperationException("Casket host actions were not registered.");

        var order = new HarmonyMethod(typeof(Casket), nameof(BeforeOrder));
        foreach (var method in ops.Keys) harmony.Patch(method, prefix: order);
        harmony.Patch(addQueued, prefix: new HarmonyMethod(typeof(Casket), nameof(BeforeAddQueued)));
        harmony.Patch(endWithSound, prefix: new HarmonyMethod(typeof(Casket), nameof(BeforeEnd)));
        harmony.Patch(finish, prefix: new HarmonyMethod(typeof(Casket), nameof(BeforeFinish)));
        // The UI sets the comp's current target before StartTo*. On a joined
        // game only return the target; the host sets it in StartTo*.
        var set = new HarmonyMethod(typeof(Casket), nameof(BeforeSetTarget));
        harmony.Patch(setPawn, prefix: set);
        harmony.Patch(setThing, prefix: set);
        CasketButtons.Install(apex, harmony, compType);
    }

    static Thing Owner(ThingComp comp) => comp.parent;

    static bool BeforeOrder(ThingComp __instance, LocalTargetInfo __0, MethodBase __originalMethod)
    {
        if (!Net.Intercept) return true;
        if (__0.Thing != null) Net.Send(orderAction, Owner(__instance), Owner(__instance), ops[__originalMethod], Net.Id(__0));
        return false;
    }

    static bool BeforeAddQueued(ThingComp __instance, LocalTargetInfo __0, int __1)
    {
        if (!Net.Intercept) return true;
        if (__0.Thing != null && __1 is >= 1 and <= 5) Net.Send(orderAction, Owner(__instance), Owner(__instance), Queued + __1, Net.Id(__0));
        return false;
    }

    static bool BeforeEnd(ThingComp __instance)
    {
        if (!Net.Intercept) return true;
        SoundDefOf.Tick_High.PlayOneShotOnCamera();
        Net.Send(stopAction, Owner(__instance), Owner(__instance), 0);
        return false;
    }

    static bool BeforeFinish(Thing __instance)
    {
        if (!Net.Intercept) return true;
        Net.Send(stopAction, __instance, __instance, 1);
        return false;
    }

    static bool BeforeSetTarget(Thing __0, ref LocalTargetInfo __1)
    {
        if (!Net.Intercept) return true;
        __1 = new LocalTargetInfo(__0);
        return false;
    }

    static ThingComp Abilities(Thing casket)
    {
        if (!casketType.IsInstanceOfType(casket) || !casket.Spawned) throw new InvalidOperationException("Not a command casket.");
        Net.Require(casket);
        var comp = Net.Comp<ThingComp>(casket, compType);
        var mechanitor = user.GetValue(comp) as Pawn;
        if (mechanitor == null || canUse.GetValue(comp) is not true) throw new InvalidOperationException("No mechanitor is linked through this casket.");
        // The mechanitor is held inside the casket, not spawned, so colony
        // ownership rules cannot judge it; control of the casket covers it.
        // Only require that it really is this casket's occupant.
        if (casket is not IThingHolder holder || !holder.GetDirectlyHeldThings().Contains(mechanitor))
            throw new InvalidOperationException("The linked mechanitor is not inside this casket.");
        return comp;
    }

    public static void CasketOrder(Thing casket, int op, int targetId)
    {
        bool queued = op > Queued;
        int kind = queued ? op - Queued : op;
        if (kind is < 1 or > 5) throw new ArgumentException("Unknown casket order.");
        var comp = Abilities(casket);
        var thing = Net.SpawnedAnywhere(targetId) ?? throw new InvalidOperationException("The target no longer exists.");
        if (kind == 5) Net.RequireUse(thing);
        else Net.Require(thing);
        var target = new LocalTargetInfo(thing);
        if (Net.Invoke(check[kind], comp, target) is not true) throw new InvalidOperationException("The casket cannot do that to this target.");
        if (kind == 3 && Net.Invoke(hasRepair, comp) is not true) throw new InvalidOperationException("The mechanitor has no remote repair implant.");
        if (kind == 4 && (Net.Invoke(hasShield, comp) is not true || (float)cooldown.GetValue(comp)! != 0f))
            throw new InvalidOperationException("Remote shielding is unavailable or on cooldown.");
        if (queued) Net.Invoke(addQueued, comp, target, kind);
        else Net.Invoke(start[kind], comp, target);
    }

    // 0: cancel the current remote action (right-click). 1: end the link
    // (the casket's cancel button, which then also cancels the action, so
    // neither requires a linked mechanitor any more).
    public static void CasketStop(Thing casket, int op)
    {
        if (op is not (0 or 1)) throw new ArgumentException("Unknown casket stop.");
        if (!casketType.IsInstanceOfType(casket) || !casket.Spawned) throw new InvalidOperationException("Not a command casket.");
        Net.Require(casket);
        if (op == 1) Net.Invoke(finish, casket);
        else Net.Invoke(endAction, Net.Comp<ThingComp>(casket, compType));
    }
}
