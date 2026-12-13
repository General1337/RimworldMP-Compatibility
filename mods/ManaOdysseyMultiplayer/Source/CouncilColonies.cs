using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

namespace ManaOdysseyMultiplayer;

internal static class CouncilColonies
{
    private static Type? native;
    private static MethodInfo? tick;
    private static MethodInfo? disband;
    private static FieldInfo? shares;
    private static FieldInfo? registered;
    private static FieldInfo? demand;
    private static FieldInfo? demandId;
    private static FieldInfo? demandMages;
    private static FieldInfo[] demandFields = Array.Empty<FieldInfo>();
    private static FieldInfo? starLetter;
    private static PropertyInfo? stars;
    private static PropertyInfo? demandMap;
    private static Type? demandLetterType;

    [ThreadStatic] private static Faction? faction;
    [ThreadStatic] private static int eventDepth;

    internal static bool Separate => native != null && Multiplayer.InSession &&
        (Find.FactionManager?.AllFactionsListForReading.Count(owner => owner.IsPlayer) > 1 ||
         Multiplayer.IsHost && Multiplayer.Players.Any(player => player.Colony > 0 && !player.IsSpectator));
    internal static Faction ViewFaction => faction ?? Faction.OfPlayer;
    private static ColonyCouncilState? Saved => Current.Game?.GetComponent<ColonyCouncilState>();
    private static GameComponent? Root => Current.Game?.components.FirstOrDefault(state => state.GetType() == native);

    internal static void Install(Assembly assembly, Harmony harmony)
    {
        // Only the 1.0.4 and later releases have the Council state layout replayed by this add-on.
        if (!CouncilBribes.Installed || !SpellOrders.DrawsSameVisuals(assembly)) return;
        var type = assembly.GetType("ManaOdyssey.Council.GameComponent_Notoriety")!;
        var events = assembly.GetType("ManaOdyssey.Council.CouncilEvents")!;
        var council = assembly.GetType("ManaOdyssey.Council.GameComponent_MagicCouncil")!;
        demandLetterType = assembly.GetType("ManaOdyssey.Council.ChoiceLetter_CouncilDemand")!;
        shares = AccessTools.DeclaredField(type, "shares");
        registered = AccessTools.DeclaredField(type, "registered");
        demand = AccessTools.DeclaredField(type, "demand");
        demandMap = AccessTools.DeclaredProperty(type, "DemandMap");
        demandId = AccessTools.DeclaredField(type, "demandId");
        demandMages = AccessTools.DeclaredField(type, "demandMages");
        demandFields = new[] { "demand", "demandFee", "demandUntil", "demandId", "demandLord", "demandMages" }
            .Select(name => AccessTools.DeclaredField(type, name)).ToArray();
        starLetter = AccessTools.DeclaredField(type, "letter");
        stars = AccessTools.DeclaredProperty(type, "Stars");
        tick = AccessTools.DeclaredMethod(type, nameof(GameComponent.GameComponentTick));
        disband = AccessTools.DeclaredMethod(type, "Disband");
        native = type;

        harmony.Patch(AccessTools.DeclaredPropertyGetter(type, "Self"), postfix: Patch(nameof(SelectState)));
        harmony.Patch(tick, prefix: Patch(nameof(TickColonies)));
        harmony.Patch(disband, prefix: Patch(nameof(DisbandColonies)));
        harmony.Patch(AccessTools.DeclaredMethod(type, "Cast"), prefix: Patch(nameof(ForPawn)),
            transpiler: Patch(nameof(ScopeFactionAndPawns)), finalizer: Patch(nameof(Restore)));
        harmony.Patch(AccessTools.DeclaredMethod(type, "Killed"), prefix: Patch(nameof(ForKiller)),
            transpiler: Patch(nameof(ScopeFactionAndPawns)), finalizer: Patch(nameof(Restore)));
        harmony.Patch(AccessTools.DeclaredMethod(type, "Raise"), prefix: Patch(nameof(ForPawn)),
            finalizer: Patch(nameof(Restore)));
        foreach (var name in new[] { "Blamed", "Prune", "StrongMages", "Answer", "TickEvents" })
            harmony.Patch(AccessTools.DeclaredMethod(type, name), transpiler: Patch(nameof(ScopeFactionAndPawns)));
        harmony.Patch(AccessTools.DeclaredPropertyGetter(type, "AtWar"),
            transpiler: Patch(nameof(ScopeFactionAndPawns)));
        harmony.Patch(AccessTools.DeclaredPropertyGetter(type, "WarFloorHolds"),
            transpiler: Patch(nameof(ScopeFactionAndPawns)));
        harmony.Patch(AccessTools.DeclaredMethod(council, "FollowEmpire"),
            transpiler: Patch(nameof(ScopeFactionAndPawns)));
        harmony.Patch(AccessTools.DeclaredMethod(type, "SyncLetter"), prefix: Patch(nameof(ShowCouncilNotice)));
        harmony.Patch(AccessTools.DeclaredMethod(type, "Demand"), postfix: Patch(nameof(IdentifyDemand)));
        harmony.Patch(AccessTools.DeclaredMethod(type, "Changed"),
            transpiler: Patch(nameof(ScopeFactionAndPawns)));

        // 1.0.5: the Council's trade caravan comes to each colony in good standing.
        if (AccessTools.DeclaredMethod(type, "TickCaravan") is { } caravanTick)
        {
            foreach (var method in new[] { caravanTick, AccessTools.DeclaredMethod(type, "AtCaravan"),
                AccessTools.DeclaredPropertyGetter(type, "GoodStanding") })
                if (method != null) harmony.Patch(method, transpiler: Patch(nameof(ScopeFactionAndPawns)));
            if (AccessTools.DeclaredMethod(type, "Hurt") is { } hurt)
                harmony.Patch(hurt, prefix: Patch(nameof(ForStriker)),
                    transpiler: Patch(nameof(ScopeFactionAndPawns)), finalizer: Patch(nameof(Restore)));
            if (assembly.GetType("ManaOdyssey.Council.CouncilCaravan") is { } trade &&
                AccessTools.DeclaredMethod(trade, "Send") is { } sendTrade)
                harmony.Patch(sendTrade, prefix: Patch(nameof(ForCouncilEvent)),
                    finalizer: Patch(nameof(RestoreEventColony)));
        }

        foreach (var method in new[] { "Send", "Assault" })
            harmony.Patch(AccessTools.DeclaredMethod(events, method), prefix: Patch(nameof(ForCouncilEvent)),
                finalizer: Patch(nameof(RestoreEventColony)));
        harmony.Patch(AccessTools.DeclaredMethod(events, "Spare"), prefix: Patch(nameof(ForPawn)),
            transpiler: Patch(nameof(ScopeFactionAndPawns)), finalizer: Patch(nameof(Restore)));
        foreach (var nested in events.GetNestedTypes(BindingFlags.NonPublic))
        foreach (var method in nested.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic))
        {
            if (method.Name.StartsWith("<Warrant>", StringComparison.Ordinal) ||
                method.Name.StartsWith("<Silver>", StringComparison.Ordinal))
                harmony.Patch(method, transpiler: Patch(nameof(ScopeFactionAndPawns)));
        }

        var receive = AccessTools.DeclaredMethod(typeof(LetterStack), nameof(LetterStack.ReceiveLetter),
            new[] { typeof(Letter), typeof(string), typeof(int), typeof(bool) });
        var audience = Patch(nameof(TargetDemandToColony));
        audience.priority = Priority.First + 1;
        harmony.Patch(receive, prefix: audience);
    }

    private static HarmonyMethod Patch(string name) => new(typeof(CouncilColonies), name);

    internal static GameComponent? ForFaction(Faction owner)
    {
        if (Saved is not { } saved || Root is not { } root) return null;
        if (Multiplayer.IsHost && saved.HomeFaction < 0)
            Migrate(saved, root, LegacyHomeFaction());
        if (saved.HomeFaction == owner.loadID) return root;
        return saved.Find(owner.loadID, Multiplayer.IsHost ? native : null);
    }

    private static Faction LegacyHomeFaction()
    {
        int group = Multiplayer.Player(Multiplayer.LocalPlayer)?.Colony ?? -1;
        if (group > 0)
        {
            var pawn = PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive
                .FirstOrDefault(candidate => candidate.Faction?.IsPlayer == true && candidate.RaceProps.Humanlike &&
                    CouncilBribes.OwnerOf(candidate) == group);
            if (pawn?.Faction is { } owner) return owner;
        }
        return Find.Maps.FirstOrDefault(map => map.IsPlayerHome && map.ParentFaction?.IsPlayer == true)?.ParentFaction
            ?? Faction.OfPlayer;
    }

    private static void Migrate(ColonyCouncilState saved, GameComponent root, Faction home)
    {
        var oldShares = (Dictionary<Pawn, float>)shares!.GetValue(root)!;
        var oldRegistered = (List<Pawn>)registered!.GetValue(root)!;
        foreach (var entry in oldShares.ToArray())
        {
            var owner = entry.Key.Faction;
            if (owner is not { IsPlayer: true } || owner == home) continue;
            var state = saved.Find(owner.loadID, native)!;
            ((Dictionary<Pawn, float>)shares.GetValue(state)!)[entry.Key] = entry.Value;
            oldShares.Remove(entry.Key);
        }

        foreach (var mage in oldRegistered.ToArray())
        {
            var owner = mage?.Faction;
            if (owner is not { IsPlayer: true } || owner == home) continue;
            var state = saved.Find(owner.loadID, native)!;
            ((List<Pawn>)registered.GetValue(state)!).Add(mage!);
            oldRegistered.Remove(mage!);
        }

        if (Convert.ToInt32(demand!.GetValue(root)) != 0)
        {
            var named = (demandMages!.GetValue(root) as List<Pawn>)?
                .Select(pawn => pawn?.Faction).OfType<Faction>().Where(owner => owner.IsPlayer).Distinct().ToArray();
            var owner = named is { Length: 1 } ? named[0] : (demandMap!.GetValue(root) as Map)?.ParentFaction;
            int id = (int)demandId!.GetValue(root)!;
            int deadline = (int)demandFields[2].GetValue(root)!;
            saved.LastDemand = Math.Max(saved.LastDemand, id);
            if (owner is { IsPlayer: true } && owner != home)
            {
                var state = saved.Find(owner.loadID, native)!;
                foreach (var field in demandFields)
                {
                    field.SetValue(state, field.GetValue(root));
                    field.SetValue(root, field.FieldType.IsValueType ? Activator.CreateInstance(field.FieldType) : null);
                }
            }
            ReassignLegacyDemand(id, owner?.IsPlayer == true ? owner : home, deadline);
        }

        // The old journal, cooldown, and next incident are kept once, with the
        // host's original faction. Individual shares and registrations retain their pawn.
        saved.HomeFaction = home.loadID;
        if (Find.LetterStack is { } stack)
        {
            foreach (var notice in stack.LettersListForReading.Where(letter => letter.def.defName == "MO_CouncilStars").ToArray())
                stack.RemoveLetter(notice);
            starLetter!.SetValue(root, null);
            foreach (var owner in PlayerFactions())
            {
                if (ForFaction(owner) is not { } state) continue;
                using var scope = new Scope(owner);
                ShowCouncilNotice(state, (int)stars!.GetValue(state)!);
            }
        }
    }

    private static void ReassignLegacyDemand(int id, Faction owner, int deadline)
    {
        // The old audience was already attached to the old letter. Replace
        // the active letter, retaining the same demand and remaining time.
        if (Find.LetterStack is not { } stack || Anchor(owner) is not { } pawn) return;
        var field = AccessTools.DeclaredField(demandLetterType, "id");
        if (stack.LettersListForReading.OfType<ChoiceLetter>().FirstOrDefault(
            letter => letter.GetType() == demandLetterType && (int)field.GetValue(letter)! == id) is not { } old)
            return;
        int remaining = deadline - Find.TickManager.TicksGame;
        if (remaining <= 0) return;
        var replacement = (LetterWithTimeout)LetterMaker.MakeLetter(old.Label, old.Text, old.def,
            old.lookTargets, old.relatedFaction);
        field.SetValue(replacement, id);
        replacement.StartTimeout(remaining);
        SetTargets(replacement, pawn);
        stack.RemoveLetter(old);
        using var scope = new Scope(owner);
        stack.ReceiveLetter(replacement, playSound: false);
    }

    private static void SelectState(ref object? __result)
    {
        if (Separate) __result = ForFaction(ViewFaction);
    }

    internal readonly struct Scope : IDisposable
    {
        private readonly Faction? previous;
        internal Scope(Faction owner)
        {
            previous = faction;
            faction = owner;
        }
        public void Dispose() => faction = previous;
    }

    private static bool ForPawn(Pawn? __0, out Scope? __state) => ForActor(__0, out __state);
    private static bool ForKiller(DamageInfo? __1, out Scope? __state) => ForActor(__1?.Instigator, out __state);
    private static bool ForStriker(DamageInfo __1, out Scope? __state) => ForActor(__1.Instigator, out __state);

    private static bool ForActor(Thing? actor, out Scope? state)
    {
        state = null;
        if (!Separate) return true;
        if (!Multiplayer.IsHost || actor?.Faction is not { IsPlayer: true } owner) return false;
        state = new Scope(owner);
        return true;
    }

    private static void Restore(Scope? __state) => __state?.Dispose();

    private static void ForCouncilEvent(out IDisposable? __state)
    {
        __state = Separate && Multiplayer.IsHost ? CouncilBribes.EnterEventColony(ViewFaction) : null;
        if (__state != null) eventDepth++;
    }

    private static void RestoreEventColony(IDisposable? __state)
    {
        if (__state == null) return;
        eventDepth--;
        __state.Dispose();
    }

    private static bool TickColonies(GameComponent __instance)
    {
        if (!Separate || faction != null) return true;
        if (!Multiplayer.IsHost || Find.TickManager.TicksGame % 2500 != 77) return false;
        foreach (var owner in PlayerFactions())
        {
            if (ForFaction(owner) is not { } state) continue;
            using var scope = new Scope(owner);
            tick!.Invoke(state, null);
        }
        return false;
    }

    private static bool DisbandColonies(GameComponent __instance)
    {
        if (!Separate || faction != null) return true;
        if (!Multiplayer.IsHost) return false;
        foreach (var owner in PlayerFactions())
        {
            if (ForFaction(owner) is not { } state) continue;
            using var scope = new Scope(owner);
            disband!.Invoke(state, null);
        }
        return false;
    }

    private static IEnumerable<Faction> PlayerFactions() =>
        Find.FactionManager.AllFactionsListForReading.Where(owner => owner.IsPlayer).OrderBy(owner => owner.loadID);

    private static IEnumerable<CodeInstruction> ScopeFactionAndPawns(IEnumerable<CodeInstruction> instructions)
    {
        var player = AccessTools.PropertyGetter(typeof(Faction), nameof(Faction.OfPlayer));
        var home = AccessTools.PropertyGetter(typeof(Find), nameof(Find.AnyPlayerHomeMap));
        var pawns = AccessTools.PropertyGetter(typeof(PawnsFinder),
            nameof(PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists));
        var message = AccessTools.Method(typeof(Messages), nameof(Messages.Message),
            new[] { typeof(string), typeof(MessageTypeDef), typeof(bool) });
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(player)) instruction.operand = AccessTools.DeclaredPropertyGetter(typeof(CouncilColonies), nameof(ViewFaction));
            if (instruction.Calls(home)) instruction.operand = AccessTools.DeclaredMethod(typeof(CouncilColonies), nameof(EventMap));
            if (instruction.Calls(pawns)) instruction.operand = AccessTools.DeclaredMethod(typeof(CouncilColonies), nameof(ColonyPawns));
            if (instruction.Calls(message)) instruction.operand = AccessTools.DeclaredMethod(typeof(CouncilColonies), nameof(ColonyMessage));
            yield return instruction;
        }
    }

    private static List<Pawn> ColonyPawns()
    {
        if (!Separate) return PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists.ToList();
        var owner = ViewFaction;
        return PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive
            .Where(pawn => pawn.Faction == owner && pawn.RaceProps.Humanlike && !pawn.IsPrisoner && !pawn.IsSlave)
            .ToList();
    }

    internal static Map? HomeMap(Faction owner, Map? preferred = null)
    {
        var maps = Find.Maps.Where(map => map.IsPlayerHome).OrderBy(map => map.uniqueID);
        bool HasColony(Map map) => map.IsPlayerHome && (map.ParentFaction == owner ||
            map.mapPawns.AllPawnsSpawned.Any(pawn => pawn.Faction == owner && pawn.RaceProps.Humanlike && !pawn.IsPrisoner));
        if (preferred != null && HasColony(preferred)) return preferred;
        return maps.FirstOrDefault(map => map.ParentFaction == owner) ?? maps.FirstOrDefault(HasColony);
    }

    private static Map? EventMap() => Separate ? HomeMap(ViewFaction) : Find.AnyPlayerHomeMap;

    internal static Pawn? Anchor(Faction owner) => PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive
        .Where(pawn => pawn.Faction == owner && pawn.RaceProps.Humanlike && !pawn.IsPrisoner)
        .OrderByDescending(pawn => pawn.Spawned).ThenBy(pawn => pawn.thingIDNumber).FirstOrDefault();

    private static void ColonyMessage(string message, MessageTypeDef kind, bool historical)
    {
        if (!Separate)
        {
            Messages.Message(message, kind, historical);
            return;
        }
        if (Anchor(ViewFaction) is not { } pawn) return;
        int owner = CouncilBribes.OwnerOf(pawn);
        if (owner <= 0) return;
        foreach (var player in Multiplayer.Players.Where(player => player.Connected && !player.IsSpectator && player.Colony == owner))
        {
            using var recipient = Multiplayer.MessagesFor(player.Slot);
            Messages.Message(message, kind, historical);
        }
    }

    private static bool ShowCouncilNotice(GameComponent __instance, int __0)
    {
        if (!Separate) return true;
        if (!Multiplayer.IsHost || Find.LetterStack is not { } stack) return false;
        var owner = ViewFaction;
        var def = DefDatabase<LetterDef>.GetNamed("MO_CouncilStars");
        var saved = Saved!;
        var letter = saved.NoticeIds.TryGetValue(owner.loadID, out int noticeId)
            ? stack.LettersListForReading.FirstOrDefault(candidate => candidate.def == def && candidate.ID == noticeId)
            : null;
        if (__0 == 0)
        {
            if (letter != null) stack.RemoveLetter(letter);
            saved.NoticeIds.Remove(owner.loadID);
            starLetter!.SetValue(__instance, null);
            return false;
        }
        if (letter == null && Anchor(owner) is { } pawn)
        {
            letter = LetterMaker.MakeLetter(def);
            letter.Label = "MO_Stars_Label".Translate();
            SetTargets(letter, pawn);
            stack.ReceiveLetter(letter);
            saved.NoticeIds[owner.loadID] = letter.ID;
        }
        starLetter!.SetValue(__instance, letter);
        return false;
    }

    private static void IdentifyDemand(GameComponent __instance, ref int __result)
    {
        if (!Separate || !Multiplayer.IsHost || Saved is not { } saved) return;
        saved.LastDemand = Math.Max(saved.LastDemand + 1, __result);
        __result = saved.LastDemand;
        demandId!.SetValue(__instance, __result);
    }

    // Demand letters and every letter a Council event sends (squad arrivals, the census) point at the
    // colony the event is about. Otherwise they point only at Council pawns and no player is shown them.
    private static void TargetDemandToColony(Letter let)
    {
        if (Separate && Multiplayer.IsHost && (eventDepth > 0 || let.GetType() == demandLetterType) &&
            Anchor(ViewFaction) is { } pawn)
            SetTargets(let, pawn);
    }

    private static void SetTargets(Letter letter, Pawn pawn)
    {
        var current = letter.lookTargets?.targets.ToList() ?? new List<GlobalTargetInfo>();
        current.RemoveAll(target => target.Thing == pawn);
        current.Insert(0, new GlobalTargetInfo(pawn));
        letter.lookTargets = new LookTargets(current);
    }
}

public sealed class ColonyCouncilState : GameComponent
{
    private readonly Game game;
    private List<ColonyEntry> colonies = new();
    internal int HomeFaction = -1;
    internal int LastDemand;
    internal Dictionary<int, int> NoticeIds = new();

    public ColonyCouncilState(Game game) => this.game = game;

    internal GameComponent? Find(int factionId, Type? create)
    {
        var existing = colonies.FirstOrDefault(entry => entry.FactionId == factionId);
        if (existing != null || create == null) return existing?.Notoriety;
        var state = (GameComponent)Activator.CreateInstance(create, game)!;
        colonies.Add(new ColonyEntry { FactionId = factionId, Notoriety = state });
        return state;
    }

    public override void ExposeData()
    {
        Scribe_Values.Look(ref HomeFaction, "manaOdysseyHomeFaction", -1);
        Scribe_Values.Look(ref LastDemand, "manaOdysseyLastDemand");
        Scribe_Collections.Look(ref colonies, "manaOdysseyColonyCouncil", LookMode.Deep);
        Scribe_Collections.Look(ref NoticeIds, "manaOdysseyCouncilNotices", LookMode.Value, LookMode.Value);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            colonies ??= new List<ColonyEntry>();
            NoticeIds ??= new Dictionary<int, int>();
        }
    }

    public sealed class ColonyEntry : IExposable
    {
        internal int FactionId;
        internal GameComponent? Notoriety;

        public void ExposeData()
        {
            Scribe_Values.Look(ref FactionId, "faction");
            Scribe_Deep.Look(ref Notoriety, "council", Current.Game);
        }
    }
}
