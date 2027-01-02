using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

/// <summary>
/// The one thing an effect node sees while it resolves: the slot contract of a
/// definition. It is a read-only view over the <see cref="ResolutionContext"/>
/// and copies no state: the controller ("you", CR 109.5), the source and its
/// last-known information (CR 113.7a), the chosen targets by slot (CR 115),
/// the announced X (CR 107.3), the chosen modes (CR 700.2) and the values of the
/// source's links (CR 607.2d). A node captures nothing else.
/// </summary>
public partial class EffectContext
{
    private readonly ResolutionContext _resolution;
    private readonly ICard? _card;

    internal ResolutionContext Resolution => _resolution;

    internal EffectContext(ResolutionContext resolution, ICard? card, int? discoveredManaValue = null)
        : this(resolution, card, discoveredManaValue, votes: null, chosenPlayer: null)
    {
    }

    private EffectContext(ResolutionContext resolution, ICard? card, int? discoveredManaValue,
        VoteTally? votes, Player? chosenPlayer)
    {
        _resolution = resolution ?? throw new ArgumentNullException(nameof(resolution));
        _card = card;
        DiscoveredManaValue = discoveredManaValue;
        Votes = votes;
        ChosenPlayer = chosenPlayer;
    }

    /// <summary>CR 701.57c, 608.2h. The mana value fixed after discovery for its follow-up instruction.</summary>
    internal int? DiscoveredManaValue { get; }

    /// <summary>CR 701.38a. The ballots of the vote whose outcome is being applied; null outside one.</summary>
    internal VoteTally? Votes { get; }

    /// <summary>"That player": the one an earlier instruction of this resolution chose; null outside one.</summary>
    internal Player? ChosenPlayer { get; }

    /// <summary>CR 608.2h. The frozen facts of the enclosing reveal, shared only by its child instructions.</summary>
    internal ImmutableArray<RevealedTopCard> RevealedTopCards =>
        this is WithCardResults result ? result.Revealed : [];

    /// <summary>CR 608.2h, 614.6. The types of the cards the enclosing graveyard instruction actually exiled.</summary>
    internal ReadOnlyMemory<uint> ExiledGraveyardTypes =>
        this is WithCardResults result ? result.Exiled : default;

    internal int ExiledFromHand => this is WithCardResults result ? result.FromHand : 0;

    // Store results only on the contexts of instructions that set them.
    private class WithCardResults(ResolutionContext resolution, ICard? card, int? discoveredManaValue,
        VoteTally? votes, Player? chosenPlayer, ImmutableArray<RevealedTopCard> revealed, ReadOnlyMemory<uint> exiled, int fromHand)
        : EffectContext(resolution, card, discoveredManaValue, votes, chosenPlayer)
    {
        internal ImmutableArray<RevealedTopCard> Revealed { get; } = revealed;
        internal ReadOnlyMemory<uint> Exiled { get; } = exiled;
        internal int FromHand { get; } = fromHand;
    }

    private EffectContext Derive(ResolutionContext resolution, int? discoveredManaValue, VoteTally? votes,
        Player? chosenPlayer, ImmutableArray<RevealedTopCard> revealed, ReadOnlyMemory<uint> exiled, int? fromHand = null) =>
        revealed.IsDefaultOrEmpty && exiled.IsEmpty && (fromHand ?? ExiledFromHand) == 0
        ? new EffectContext(resolution, _card, discoveredManaValue, votes, chosenPlayer)
        : new WithCardResults(resolution, _card, discoveredManaValue, votes, chosenPlayer, revealed, exiled, fromHand ?? ExiledFromHand);

    internal EffectContext WithRevealedTopCards(ImmutableArray<RevealedTopCard> cards) =>
        cards.IsDefaultOrEmpty && RevealedTopCards.IsEmpty ? this
            : Derive(_resolution, DiscoveredManaValue, Votes, ChosenPlayer, cards, ExiledGraveyardTypes);

    internal EffectContext WithExiledGraveyard(ReadOnlyMemory<uint> types) =>
        types.IsEmpty && ExiledGraveyardTypes.IsEmpty ? this
            : Derive(_resolution, DiscoveredManaValue, Votes, ChosenPlayer, RevealedTopCards, types);

    internal EffectContext WithExiledFromHand(int count) =>
        count == ExiledFromHand ? this
            : Derive(_resolution, DiscoveredManaValue, Votes, ChosenPlayer, RevealedTopCards, ExiledGraveyardTypes, count);

    /// <summary>This context reading <paramref name="resolution"/>, keeping what an earlier instruction fixed.</summary>
    private EffectContext With(ResolutionContext resolution) =>
        Derive(resolution, DiscoveredManaValue, Votes, ChosenPlayer, RevealedTopCards, ExiledGraveyardTypes);

    internal EffectContext WithChosenPlayer(Player player) =>
        Derive(_resolution, DiscoveredManaValue, Votes, player, RevealedTopCards, ExiledGraveyardTypes);

    /// <summary>"You" (CR 109.5): the controller of the resolving spell or ability.</summary>
    public Player Controller => _resolution.YouOf((_card?.Controller ?? _card?.Owner)!);

    /// <summary>The source permanent, read off the resolving context so a
    /// re-sourced ability (CR 707.2) acts on its new bearer; the card the
    /// ability was built on when the context names none.</summary>
    public Permanent? Source => _resolution.Source ?? _card as Permanent;

    /// <summary>The bearer of a card's ability, including sources outside the battlefield (CR 113.7).</summary>
    internal Card? SourceCard => (Source ?? _resolution.SourceCard ?? _card) as Card;

    /// <summary>The first graveyard object the departing source became (CR 400.7e, 603.6c).</summary>
    internal Card? DepartedSourceInGraveyard() =>
        SourceCard is { Zone: Zones.ZoneType.Graveyard, HasLeftTheGame: false } card && card is not Permanent { IsToken: true }
        && _resolution.SourceObject is { } departed && card.Ref.CardId == departed.CardId
        && card.Ref.Incarnation - departed.Incarnation == 1 ? card : null;

    internal Permanent? CurrentSource => SourceHasLeft ? null : Source;

    /// <summary>CR 400.7 — the source has left the battlefield since the ability
    /// was put on the stack: it is a new object now, and "this creature" is none
    /// of it. Last-known information (<see cref="SourceView"/>) is for reading.</summary>
    public bool SourceHasLeft => Source is { } source && _resolution.SourceHasLeft(source);

    /// <summary>CR 113.7a — the source as it last existed on the battlefield
    /// once it has left (a permanent sacrificed as a cost).</summary>
    internal IObjectView SourceView =>
        _resolution.SourceView((Card?)(Source ?? _card ?? _resolution.SourceCard)
            ?? throw new InvalidOperationException("An effect with no source card has no last-known information."));

    /// <summary>The first object chosen for target slot <paramref name="slot"/>
    /// when the spell or ability was put on the stack, or null (CR 608.2b).</summary>
    public object? Target(int slot)
    {
        var picks = Targets(slot);
        return picks.Count == 0 ? null : picks[0];
    }

    /// <summary>Every still-legal object chosen for one occurrence of "target" (CR 608.2b).</summary>
    public IReadOnlyList<object> Targets(int slot) =>
        slot >= 0 && slot < _resolution.ChosenTargets.Count ? _resolution.ChosenTargets[slot] : [];

    /// <summary>CR 107.3 — the X announced for the ability; zero when there is none.</summary>
    public int X => _resolution.ChosenX ?? 0;

    /// <summary>CR 700.2 — the modes chosen for the spell, in the order chosen.</summary>
    public IReadOnlyList<int> ChosenModes => _resolution.ChosenModes ?? Array.Empty<int>();

    /// <summary>The name of the card the spell or ability is of, for what the game reports about it.</summary>
    internal string SourceName => (Source ?? _card ?? _resolution.SourceCard)?.Name ?? "";

    /// <summary>The permanents chosen targets are read against: the game the
    /// ability resolves in, as the live definition reads it.</summary>
    internal LiveScope Scope => new(Source, Controller, Source?.ActiveEffects);

    /// <summary>The live group scope includes the source's last attachments and names (CR 608.2h).</summary>
    internal LiveScope PermanentScope
    {
        get
        {
            var sourceView = Source is null ? null : SourceView;
            return Scope with
            {
                AttachmentState = sourceView?.Status,
                LastNames = (sourceView as ObjectSnapshot)?.Names,
                SourceHasLeft = SourceHasLeft,
                SourceObject = _resolution.SourceObject,
                Entering = _resolution.SourceIsEntering ? SourceCard : null,
            };
        }
    }

    internal EffectContext WithTargets(IReadOnlyList<IReadOnlyList<object>> targets) =>
        With(_resolution with { ChosenTargets = targets });

    /// <summary>A locally defined X for the inner instruction (CR 107.3c, 611.2d).</summary>
    internal EffectContext WithX(int value) => With(_resolution with { ChosenX = value });

    // CR 118.12, 608.2h: only the paid instruction sees this cost's receipt.
    internal EffectContext WithPaidObjects(ImmutableArray<Costs.PaidObjectCost> paid) =>
        With(_resolution with { PaidObjects = paid });

    internal EffectContext WithDiscoveredManaValue(int? value) =>
        Derive(_resolution, value, Votes, ChosenPlayer, RevealedTopCards, ExiledGraveyardTypes);

    internal EffectContext WithVotes(VoteTally votes) =>
        Derive(_resolution, DiscoveredManaValue, votes, ChosenPlayer, RevealedTopCards, ExiledGraveyardTypes);

    internal EffectContext ForTargetlessPlayer(Player player) => With(_resolution.ForTargetlessPlayer(player));

    /// <summary>This context for the effect of one mode of a modal spell: a mode's
    /// targets are its own (CR 700.2c), so its slot 0 is the first of the
    /// <paramref name="count"/> slots from <paramref name="offset"/> that the spell's
    /// targets hold for it.</summary>
    internal EffectContext ForMode(int mode, int offset, int count)
    {
        var all = _resolution.ChosenTargets;
        var own = new List<IReadOnlyList<object>>(count);
        for (var i = 0; i < count; i++)
            own.Add(offset + i < all.Count ? all[offset + i] : Array.Empty<object>());
        return With(_resolution with { ChosenModes = new[] { mode }, ChosenTargets = own });
    }
}
