using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Simulation;

/// <summary>
/// Deep-clones live game runtime state for sandbox simulation. Static card
/// DEFINITION data (oracle text, abilities, base mana cost, types) is shared
/// by reference — only per-game runtime state is copied. Two passes:
///   1. value-clone players + every card they own (no cross-references yet);
///   2. re-link reference fields (controller, attachments, stack targets)
///      through the InstanceId / player remap tables.
/// </summary>
public static class GameStateCloner
{
    /// <summary>All ZoneType values — used to walk every zone on each player.</summary>
    // ZoneType.None is no zone (#3933): a player has no list for it.
    private static readonly ZoneType[] AllZoneTypes = Enum.GetValues<ZoneType>().Where(z => z != ZoneType.None).ToArray();

    internal static ReadOnlySpan<ZoneType> ZoneTypes => AllZoneTypes;

    /// <summary>
    /// A copy of the players only: <see cref="Clone(IReadOnlyList{Player}, Majik.Core.Stack.Stack?, TurnState?)"/>
    /// with no stack and no turn-state.
    /// </summary>
    public static ClonedGame Clone(IReadOnlyList<Player> players)
        => Clone(players, liveStack: null, liveTurnState: null);

    /// <summary>
    /// Clone players, optionally the live stack, and optionally the live
    /// per-turn tally, into a simulated copy of their game
    /// (<see cref="GameBuilder.BuildCopy"/>): the copied players are seated in
    /// it and their behaviour reaches its services only.
    ///
    /// <para><b>Stack cloning scope:</b> spells keep their targets and announced X.
    /// Supported programs rebuild effects locally. Inherent rules triggers carry their firing. Card abilities
    /// already on the stack need reconstruction (#5533).</para>
    ///
    /// <para><b>TurnState Guid keys:</b> <see cref="Player.Id"/> is NOT preserved
    /// by <see cref="Player.CloneEmpty"/> (the clone gets a fresh Guid); therefore
    /// all Guid-keyed dictionaries in TurnState are remapped via playerMap so the
    /// cloned TurnState is keyed on the clone players' Ids.</para>
    /// </summary>
    public static ClonedGame Clone(
        IReadOnlyList<Player> players,
        Majik.Core.Stack.Stack? liveStack = null,
        TurnState? liveTurnState = null)
        => GameBuilder.BuildCopy(players, liveStack, liveTurnState).State;

    /// <summary>
    /// The copying itself, for <see cref="GameBuilder.BuildCopy"/>: every
    /// service the copied behaviour reaches becomes the one of
    /// <paramref name="services"/>, the copy's own (#4148).
    /// </summary>
    internal static ClonedGame Clone(
        IReadOnlyList<Player> players,
        Majik.Core.Stack.Stack? liveStack,
        TurnState? liveTurnState,
        SimServices services,
        Majik.Core.Rules.CastingRestrictions.Store? running = null,
        SeatFork? seat = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Pre-size the remap tables to the exact card count — this method runs
        // up to 3× per MCTS iteration, and growing the dictionaries from the
        // default capacity re-allocates the entry/bucket arrays ~7 times each
        // (measured ~4% of all per-iteration allocations).
        var totalCards = 0;
        foreach (var p in players)
        {
            foreach (var zoneType in AllZoneTypes)
            {
                totalCards += p.Zones.GetZone(zoneType).Count;
            }
        }

        var playerMap = new Dictionary<Player, Player>(players.Count);
        var cardMap = new Dictionary<Guid, ICard>(totalCards);
        var originalById = new Dictionary<Guid, Card>(totalCards);   // InstanceId → original Card (for Pass 2c)

        // Pass 1: empty player shells (life/name copied; zones empty).
        for (var i = 0; i < players.Count; i++)
            playerMap[players[i]] = seat?.Game.Players[i] ?? players[i].CloneEmpty();

        // Pass 2a: clone cards into zones, preserving InstanceId and order.
        // Build originalById in parallel so Pass 2c can look up originals cheaply.
        // CardsView (no-copy) instead of GetCards (defensive copy per zone per
        // clone): safe here — nothing mutates the SOURCE zones during the walk
        // (clones are added to the CLONE player's zones).
        foreach (var p in ApnapOrdering.Players(players, activePlayer: null))
        {
            var clonePlayer = playerMap[p];
            foreach (var zoneType in AllZoneTypes)
            {
                var zoneCards = p.Zones.GetZone(zoneType).CardsView;
                if (seat is not null) zoneCards = seat.InOrder(zoneCards, zoneType);
                for (var i = 0; i < zoneCards.Count; i++)
                {
                    var src = (Card)zoneCards[i];
                    if (seat?.Build(src, playerMap.GetValueOrDefault(src.Owner ?? p, clonePlayer), cardMap) is { } assigned)
                    {
                        // An unseen card of a hand or library takes no one's place: nothing may say which it is.
                        var place = seat.HidesWhich(src) ? assigned.InstanceId : src.InstanceId;
                        originalById[place] = src;
                        cardMap[place] = assigned;
                        ZoneService.InstallCopiedCard(assigned, (Zone)clonePlayer.Zones.GetZone(zoneType));
                        continue;
                    }
                    // A copy's library card that was never needed is bound
                    // before it is copied again, so the new copy is made from
                    // the copy's objects, not the live ones (#4148).
                    src.MaterializeBehaviour();
                    originalById[src.InstanceId] = src;
                    var cc = src.CloneForSim();
                    if (seat is not null) cc.ForgetBlankRecords();
                    cardMap[cc.InstanceId] = cc;
                    ZoneService.InstallCopiedCard(cc, (Zone)clonePlayer.Zones.GetZone(zoneType));
                    // CR 708.9 / 712.8a — the card a face-down or back-face
                    // object stands for is in no zone list; it is copied too,
                    // so a move in the copy moves the copy's card.
                    if (Services.ZoneService.StandsFor(src) is { } real)
                    {
                        real.MaterializeBehaviour();
                        originalById[real.InstanceId] = real;
                        cardMap[real.InstanceId] = real.CloneForSim();
                    }
                }
            }
        }

        // Pass 2c: re-link reference fields (Owner, Controller, AttachedTo,
        // _attachments) through the remap tables — so every reference on a
        // cloned object points at the CLONE, never the original.
        List<(Card Card, Cards.BattlefieldRegistrations.Entry Entry)> registrations = [];
        foreach (var (instanceId, clonedCard) in cardMap)
        {
            if (!originalById.TryGetValue(instanceId, out var src)) continue;
            var card = (Card)clonedCard;
            var replaced = seat?.Replaces(src) == true;
            if (!replaced) card.RelinkReferences(src, cardMap, playerMap);
            else
            {
                card.RelinkPublicReferences(src, playerMap, hiddenInHandOrLibrary: seat!.HidesWhich(src));
                if (card is ManifestedCreature wrapper)
                    wrapper.RelinkAttachments((Permanent)src, cardMap, playerMap);
            }
            // #5822 — every registration it makes while on the battlefield. A copy
            // effect gives its own again (CopyGifts).
            var entries = src.BattlefieldRegistrationsMade;
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry.FromCopy is not null || replaced && !entry.Given) continue;
                // The library card's deferred binding owns its inactive registrations.
                // Every other card's are bound once the services' registrations are
                // carried (StandingRegistrations), so the undo refers to those.
                if (card.Zone == ZoneType.Library) card.ImportBattlefieldRegistration(entry);
                else registrations.Add((card, entry));
            }
        }

        // Pass 2d (#4148): every copied card and player gets its own
        // behaviour — abilities, costs, effects and the closures inside them —
        // bound to the copy's cards and players. One rebinder for the whole
        // copy so objects shared between cards stay shared within the copy.
        // Services reached become the copy's own.
        var rebinder = new SimRebinder(cardMap, playerMap, services, seat: seat);
        // A card in a library is bound when first needed (see
        // Card.RebindBehaviourWhenNeeded): most of a copy's cards are in
        // libraries, and a simulation draws few of them.
        foreach (var (id, clonedCard) in cardMap)
        {
            var card = (Card)clonedCard;
            if (seat is null && card.Zone == ZoneType.Library) card.RebindBehaviourWhenNeeded(rebinder);
            else if (seat?.IsAssigned(card) != true) card.RebindBehaviour(rebinder);
            else if (card is ManifestedCreature wrapper && originalById.TryGetValue(id, out var original))
                seat.RestorePublicState(wrapper, (Permanent)original, rebinder);
        }
        foreach (var p in players)
            playerMap[p].RebindBehaviour(rebinder);
        // #4441 — casting restrictions travel with the copy (CR 601.3), bound
        // by the same rebinder as the cards whose registrations made them. A
        // copy of a copy starts from the copy's own.
        var restrictions = Majik.Core.Rules.CastingRestrictions.CopyForSimulation(
            (players.Count > 0 ? players[0].SimCastingRestrictions : null) ?? running, rebinder);
        foreach (var p in players)
            playerMap[p].SimCastingRestrictions = restrictions;
        services.Services.Registries.Casting = restrictions;

        // Pass 4 (optional): clone the per-turn tally, remapping Guid keys.
        TurnState? clonedTurnState = null;
        if (liveTurnState != null)
        {
            // Into the copy's own service: its driver and the behaviour that
            // captured the live tally read this one (one tally per game).
            clonedTurnState = services.Services.TurnState;
            clonedTurnState.CopyFrom(liveTurnState, cardMap, playerMap, seat);
        }

        var clonedPlayers = players.Select(p => playerMap[p]).ToList();

        return new ClonedGame
        {
            Players = clonedPlayers,
            PlayerMap = playerMap,
            CardMap = cardMap,
            Rebinder = rebinder,
            Stack = liveStack is null ? null : services.Services.Stack,
            TurnState = clonedTurnState,
            PendingRegistrations = registrations,
        };
    }
}
