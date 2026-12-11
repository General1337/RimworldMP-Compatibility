using HarmonyLib;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace ApexMechanoidsMultiplayer;

// The casket's ability panel (CommandCasketAbilityGizmo) is a custom Gizmo
// that draws its own Eject mechanitor button and reads mouse events for the
// ability slots. Rimworld Multiplayer's generic handling of such gizmos
// replays a captured widget click on the host by redrawing the gizmo there,
// and that replay is refused ("This changed before your choice reached the
// host") for this panel. Its clicks already end in Finish,
// EndActionWithSound and StartTo*, which Casket sends as checked host
// actions, so on a joined game the panel is shown through a plain Command
// that draws the original unchanged. The selected thing then offers no
// gizmo of the panel's own type, and the generic replay leaves it alone.
internal static class CasketButtons
{
    static Type panel = null!;

    internal static void Install(System.Reflection.Assembly apex, Harmony harmony, Type compType)
    {
        panel = apex.GetType("ApexMechanoids.CommandCasketAbilityGizmo", true)!;
        if (!typeof(Gizmo).IsAssignableFrom(panel) || typeof(Command).IsAssignableFrom(panel))
            throw new InvalidOperationException("The casket ability panel changed.");
        // Both the casket's comp gizmos and the mechanitor's own gizmos come from here.
        var gizmos = Net.Method(compType, "GetGizmos");
        if (gizmos.ReturnType != typeof(IEnumerable<Gizmo>)) throw new MissingMethodException(compType.FullName, "GetGizmos");
        harmony.Patch(gizmos, postfix: new HarmonyMethod(typeof(CasketButtons), nameof(AfterGizmos)));
    }

    static void AfterGizmos(ThingComp __instance, ref IEnumerable<Gizmo> __result)
    {
        if (!Multiplayer.InSession) return;
        // The host's own clicks run the native callbacks directly (only a
        // joined player's are sent and re-checked on the host), so another
        // colony's casket must not offer them on any game, the host's included.
        string refusal = Refusal(__instance.parent);
        if (refusal.Length != 0) __result = Block(__result, refusal);
        else if (!Multiplayer.IsHost) __result = Wrap(__result);
    }

    // Why this game's player may not work this casket, or "" when they may.
    // God mode and dev mode do not lift this: another player's casket is
    // never theirs to eject or command.
    static string Refusal(Thing casket) =>
        Multiplayer.ControlRefusal(Multiplayer.LocalPlayer, casket);

    // The panel draws and runs its own buttons (Eject mechanitor, ability
    // slots) with no way to disable them, so it is left out. Plain commands
    // stay visible but disabled with the reason; any other custom gizmo is left out.
    static IEnumerable<Gizmo> Block(IEnumerable<Gizmo> gizmos, string refusal)
    {
        foreach (Gizmo? gizmo in gizmos)
        {
            if (gizmo is not Command command || gizmo.GetType() == panel) continue;
            command.Disable(refusal);
            yield return command;
        }
    }

    static IEnumerable<Gizmo> Wrap(IEnumerable<Gizmo> gizmos)
    {
        foreach (Gizmo? gizmo in gizmos)
            if (gizmo != null)
                yield return gizmo.GetType() == panel ? new Panel(gizmo) : gizmo;
    }

    // Only draws the original; it has no action of its own to send.
    sealed class Panel : Command
    {
        readonly Gizmo inner;

        internal Panel(Gizmo inner)
        {
            this.inner = inner;
            Order = inner.Order;
        }

        public override bool Visible => inner.Visible;
        public override float GetWidth(float maxWidth) => inner.GetWidth(maxWidth);
        public override bool GroupsWith(Gizmo other) => false;
        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms) =>
            inner.GizmoOnGUI(topLeft, maxWidth, parms);
    }
}
