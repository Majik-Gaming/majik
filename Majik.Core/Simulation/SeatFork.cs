using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.Zones;

namespace Majik.Core.Simulation;

/// <summary>One assigned print per card whose face the viewer cannot know (CR 400.2, 401.2, 406.3, 708.5).</summary>
public sealed record SeatForkPlan(Player Viewer, IReadOnlyDictionary<ICard, string> Assigned);

[Flags]
public enum SeatForkRefusal
{
    None = 0,
    StackEntry = 1,
    CopyEffect = 2,
    /// <summary>Something public refers to a card the seat cannot place, and the copy has nothing to put there: the
    /// assigned print is another kind of card, or no record names what the card was.</summary>
    ReferenceType = 4,
    /// <summary>Something in the game holds a player's agent, which may remember what only that player has seen.</summary>
    PlayerAgent = 8,
    /// <summary>A card all had seen was lost sight of, and one of the same print has been seen since
    /// (<see cref="SeatFork.MayHaveComeBack"/>).</summary>
    ReturnedCard = 16,
}

/// <summary>Something met while the copy was made that no seat may have: the copy is refused.</summary>
internal sealed class SeatForkRefusedException(SeatForkRefusal refusal, string message) : InvalidOperationException(message)
{
    internal SeatForkRefusal Refusal { get; } = refusal;
}

/// <summary>
/// The source operands of a seat copy. Kept only while the copy is assembled.
///
/// <para>A card whose face the seat cannot know is built anew from its assigned print. What else in the copy
/// refers to a card of the game refers to one object of it (CR 400.7), and gets: the copy's card, when the
/// seat knows that object to be the card where it is now (<see cref="SeatLives"/>); a <em>departed</em> card,
/// built from the public record of that object and in no zone, when it does not. So a record of a Wurmcoil
/// Engine that was shuffled away names the Wurmcoil Engine all have seen, and nothing in the copy tells which
/// of the hidden cards it is, or that a card seen later is the same one.</para>
/// </summary>
internal sealed class SeatFork
{
    private readonly Dictionary<Card, string> _assignments = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Guid> _concealed = [];
    private readonly Dictionary<Permanent, List<IAbility>> _layerGrants = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<IAbility> _publicGrants = new(ReferenceEqualityComparer.Instance);
    private readonly List<Card> _substitutes = [];
    private readonly HashSet<Card> _assigned = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ObjectRef, Card> _departed = [];
    private readonly Dictionary<Card, ObjectRef> _departedNames = new(ReferenceEqualityComparer.Instance);

    /// <summary>The copy.</summary>
    internal Game.Game Game { get; set; } = null!;

    internal SeatLives Lives { get; }

    private readonly IReadOnlyList<Player> _players;
    private readonly int _viewerSeat;

    /// <summary>The viewer in the copy.</summary>
    internal Player Viewer => Game.Players[_viewerSeat];

    internal SeatFork(IReadOnlyList<Player> players, SeatForkPlan plan)
    {
        _players = players;
        _viewerSeat = players.ToList().IndexOf(plan.Viewer);
        if (_viewerSeat < 0) throw new ArgumentException("The viewer must be seated.", nameof(plan));
        using var scope = plan.Viewer.Game?.EnterRegistryScope();
        foreach (var player in players)
        foreach (var zone in GameStateCloner.ZoneTypes)
        foreach (Card card in player.Zones.GetZone(zone).CardsView)
        {
            if (SeatCardView.Of(plan.Viewer, card).MayKnowFace) continue;
            if (!plan.Assigned.TryGetValue(card, out var print))
                throw new ArgumentException("A concealed card has no assigned print.", nameof(plan));
            _assignments.Add(card, print);
            _concealed.Add(card.InstanceId);
            if (ZoneService.StandsFor(card) is { } physical) _concealed.Add(physical.InstanceId);
            if (card is Permanent { Zone: ZoneType.Battlefield } permanent)
                _publicGrants.UnionWith(permanent.AbilitiesPublicWhileFaceDown);
        }
        if (_assignments.Count != plan.Assigned.Count)
            throw new ArgumentException("Only concealed cards can have assigned prints.", nameof(plan));
        Lives = new(players, plan.Viewer, _assignments.ContainsKey);
    }

    /// <summary>Whether <paramref name="card"/> is one of the unseen cards of a hand or a library, of which
    /// nothing may tell which it is (CR 400.2, 401.2, 402.3).</summary>
    internal bool HidesWhich(Card card) => Replaces(card) && card.Zone is ZoneType.Hand or ZoneType.Library or ZoneType.Sideboard;

    /// <summary>The cards of a zone in the order the copy has them. Which cards of another player's hand are the
    /// ones a seat has seen is known, but where they are in it tells when they were drawn (CR 402.3): they come
    /// first, by name.</summary>
    internal IReadOnlyList<ICard> InOrder(IReadOnlyList<ICard> cards, ZoneType zone) =>
        zone == ZoneType.Hand && cards.Any(card => !Replaces((Card)card) && card.Owner != _players[_viewerSeat])
            ? [.. cards.OrderBy(card => Replaces((Card)card)).ThenBy(card => Replaces((Card)card) ? "" : card.Name, StringComparer.Ordinal)] : cards;

    /// <summary>
    /// What a store of the game holds, in the order the copy's store has it: by the card it belongs to, in the order
    /// the seat sees the cards, each card's in the order they are given; then what belongs to none it can place. The
    /// game registers most when it builds a card, which is the order of a deck list and of the cards nobody has
    /// seen (CR 400.2).
    /// </summary>
    internal IEnumerable<T> InOrder<T>(IEnumerable<T> entries, Func<T, object?> owner)
    {
        var order = _order ??= SeenOrder();
        return entries.OrderBy(entry => owner(entry) is Card card && order.TryGetValue(card, out var at) ? at : int.MaxValue);
    }

    private Dictionary<Card, int>? _order;

    private Dictionary<Card, int> SeenOrder()
    {
        Dictionary<Card, int> order = new(ReferenceEqualityComparer.Instance);
        foreach (var player in _players)
        foreach (var zone in GameStateCloner.ZoneTypes)
        foreach (Card card in InOrder(player.Zones.GetZone(zone).CardsView, zone))
        {
            if (HidesWhich(card)) continue;
            order.Add(card, order.Count);
            if (ZoneService.StandsFor(card) is Card physical) order.TryAdd(physical, order.Count);
        }
        return order;
    }

    /// <summary>The copy's card for <paramref name="live"/> as the object <paramref name="life"/>; as what it most
    /// likely is meant as when the holder does not say: the card as it is now when the seat can place it, what it
    /// was when all saw it if it is face down since.</summary>
    internal Card CopyOf(Card live, ObjectRef? life, SimRebinder rebinder)
    {
        if (live.Owner?.Game == Game) return live;
        var id = live.Ref.CardId;
        // A card of no zone: a token that has ceased to exist, a pattern an effect keeps.
        if (Lives.Of(id) is not { } now) return rebinder.CopyOfACardInNoZone(live);
        var isNow = life is { } named && named.CardId == id ? Lives.IsNow(named)
            : !now.Hidden && (ReferenceEquals(live, now.Card) && !(now.Concealed && live is not ManifestedCreature && Lives.LastPast(id) is not null) || !now.Concealed && ReferenceEquals(live, ZoneService.StandsFor(now.Card))
                || live is ManifestedCreature && now.Card is not ManifestedCreature && now.Card.Zone == ZoneType.Battlefield);
        if (isNow)
            return rebinder.CardOf(live.InstanceId)
                ?? (now.Concealed ? rebinder.CardOf(id) : null)
                ?? rebinder.CopyOfACardInNoZone(live);
        return Departed(live, life is { } object1 && object1.CardId == id ? object1 : Lives.LastPast(id));
    }

    private Card Departed(Card live, ObjectRef? life)
    {
        if (life is not { } one || Lives.LastOf(one) is not { } record)
            throw new SeatForkRefusedException(SeatForkRefusal.ReferenceType, "Something refers to a card the seat cannot place.");
        var first = Lives.ThreadOf(one);
        if (!_departed.TryGetValue(first, out var made))
        {
            var print = record.Card is ManifestedCreature faceDown ? (Card)faceDown.UnderlyingCard : record.Card;
            var owner = Game.Players.First(player => player.Id == print.Owner!.Id);
            made = (Card)Game.CreateCard(owner, print.SplitSpec?.Name ?? print.PrintedName);
            made.StandInHiddenZone(ZoneType.None);
            (made as Permanent)?.TakeSeatPast(record.Zone == ZoneType.Battlefield || Lives.HasLeftTheBattlefield(record.Ref));
            _departed.Add(first, made);
            _departedNames.Add(made, record.Ref);
        }
        if (live is not ManifestedCreature standIn) return made;
        // CR 708.9. The face-down object the card was, which is in no zone any more either.
        var stands = new ObjectRef(standIn.InstanceId, 0);
        if (_departed.TryGetValue(stands, out var wrapper)) return wrapper;
        var faceDownObject = new ManifestedCreature(made);
        faceDownObject.TakeSeatPast(leftTheBattlefield: true);
        wrapper = faceDownObject;
        wrapper.TakeForkIdentity(standIn, ZoneType.None);
        wrapper.ChangeOwner(made.Owner!);
        _departed.Add(stands, wrapper);
        return wrapper;
    }

    /// <summary>The last object a departed card was; null for every other card of the copy.</summary>
    internal ObjectRef? DepartedAs(Card card) => _departedNames.TryGetValue(card, out var last) ? last : null;

    /// <summary>Give the copy its own names for everything (<see cref="SeatCanonicalForm"/>), and the caller what
    /// each stands for.</summary>
    internal SeatForkHandles TakeCanonicalForm(ClonedGame state, SeatCanonicalForm form, IReadOnlyList<Player> players)
    {
        // What the copy was made with is no part of it, the game's card ids above all.
        var inZones = state.CardMap.Count;
        state.DropSeatCopyInputs(new Dictionary<Guid, ICard>());
        Game.Memory.DropIndex();
        form.Apply(Game, state);
        Game.Memory.Reindex();
        // CR 903.3 — where a commander no one can see is, is hidden. In the copy it is the card assigned that
        // commander's name, if any.
        Game.Commanders.Redesignate(info =>
            Lives.Of(info.Card) is { Concealed: false } seen ? form.NameOf(seen.Object)
                : _substitutes.Find(card => card.Owner?.Id == info.Owner && card.Name == info.Name)?.Ref
                    ?? new(DeterministicIdScope.NewId(), 0), form.NameOf);

        var handles = new SeatForkHandles();
        foreach (var (live, copy) in form.Ids) handles.Add(live, copy);
        Dictionary<Guid, ICard> cards = new(inZones);
        for (var i = 0; i < players.Count; i++)
        foreach (var zone in GameStateCloner.ZoneTypes)
        {
            var (live, copies) = (InOrder(players[i].Zones.GetZone(zone).CardsView, zone), Game.Players[i].Zones.GetZone(zone).CardsView);
            for (var at = 0; at < copies.Count; at++)
            {
                Add(live[at], copies[at]);
                if (ZoneService.StandsFor(live[at]) is { } was && ZoneService.StandsFor(copies[at]) is { } real) Add(was, real);
                else if (ZoneService.StandsFor(copies[at]) is { } assigned) cards[assigned.InstanceId] = assigned;
            }
        }
        state.DropSeatCopyInputs(cards);
        return handles;

        void Add(ICard live, ICard copy)
        {
            handles.Add(live, copy);
            cards[copy.InstanceId] = copy;
        }
    }

    internal SeatForkRefusal Refusal(Player viewer, Stack.Stack? stack)
    {
        using var scope = viewer.Game?.EnterRegistryScope();
        var result = SeatForkRefusal.None;
        if (stack is not null && (stack.ObjectsTopFirst.Any(HiddenSpell) || HiddenSpell(stack.CurrentlyResolving)
                || stack.BeingCast.Any(cast => cast.Caster != viewer && SeatCardView.Of(viewer, cast.Card).IsFaceDown)))
            result |= SeatForkRefusal.StackEntry;
        if (InSight().Concat(stack is null ? [] : stack.ObjectsTopFirst.Append(stack.CurrentlyResolving).OfType<ISpell>().Select(spell => spell.Card))
                .OfType<Card>().Any(card => MayHaveComeBack(card, viewer)))
            result |= SeatForkRefusal.ReturnedCard;
        var services = _assignments.Keys.OfType<Permanent>().Where(p => p.Zone == ZoneType.Battlefield)
            .Select(p => p.ActiveEffects).OfType<ContinuousEffectsService>().Distinct();
        foreach (var service in services)
        foreach (var effect in service.RegisteredEffects)
        {
            if (effect is DefinedEffect { Layer: Layer.Copy, Anchor: { } target } && Conceals(target) && effect.IsLive())
                result |= SeatForkRefusal.CopyEffect;
            if (Drops(effect) || DefinedEffects.GrantOf(effect) is not { IsCopiedValue: false } grant) continue;
            foreach (var bearer in grant.Bearers)
            {
                if (!Replaces(bearer)) continue;
                if (!_layerGrants.TryGetValue(bearer, out var abilities))
                    _layerGrants.Add(bearer, abilities = []);
                var granted = grant.On(bearer);
                abilities.AddRange(granted);
                _publicGrants.UnionWith(granted);
            }
        }
        return result;

        bool HiddenSpell(Stack.IStackObject? entry) =>
            entry is ISpell spell && !SeatCardView.Of(viewer, spell).MayKnowFace;
    }

    private IEnumerable<ICard> InSight() => _players
        .SelectMany(player => GameStateCloner.ZoneTypes.ToArray().SelectMany(zone => player.Zones.GetZone(zone).CardsView))
        .Where(card => !_assignments.ContainsKey((Card)card));

    /// <summary>
    /// CR 400.7 — whether <paramref name="card"/>, which the seat sees, may be one that was lost sight of before. It
    /// is a new object, but in the game it is the same <see cref="Card"/>: its abilities, and the closures of what it
    /// did before, still hold what that left on them, and another card of its print does not. A copy would tell the
    /// seat which of the two it is. So none is made, whichever it is: the seat knows the print, the owner and when
    /// one went and this one came, and nothing else is asked here.
    /// </summary>
    private bool MayHaveComeBack(Card card, Player viewer)
    {
        if ((ZoneService.StandsFor(card) as Card ?? card) is not { Owner: { } owner } physical
            || card is Permanent { IsToken: true }
            || physical.Memory?.LostSightOf(owner, physical.PrintedName)?.First(own: owner == viewer) is not { } lost) return false;
        // When a card seen in a hand or a library came there is not known.
        if (card.Zone == ZoneType.Library || card.Zone == ZoneType.Hand && owner != viewer) return true;
        return lost < (card.InSightSince != default ? card.InSightSince : card.Timestamp);
    }

    internal bool Conceals(ICard? card) => card is not null && _concealed.Contains(card.InstanceId);
    internal bool Replaces(Card card) => _assignments.ContainsKey(card);
    internal bool Conceals(Guid id) => _concealed.Contains(id);
    internal bool Keeps(IAbility ability) => _publicGrants.Contains(ability);

    internal bool Drops(ContinuousEffect effect) =>
        effect is StaticAbilityEffect own && Conceals(own.StaticSource) && !effect.Given
        && (effect.RequiredAbility is not { } required || !Keeps(required.Ability));

    /// <summary>The assigned card for <paramref name="source"/>, with what everyone sees of the object it is;
    /// null when the seat knows the card.</summary>
    internal Card? Build(Card source, Player owner, Dictionary<Guid, ICard> cards)
    {
        if (!_assignments.TryGetValue(source, out var print)) return null;
        var assigned = (Card)Game.CreateCard(owner, print);
        _substitutes.Add(assigned);
        _assigned.Add(assigned);
        if (HidesWhich(source))
        {
            assigned.StandInHiddenZone(source.Zone);
            return assigned;
        }
        if (source is not Permanent { Zone: ZoneType.Battlefield } permanent)
        {
            assigned.TakeForkState(source, source.Zone);
            return assigned;
        }

        var physical = ZoneService.StandsFor(source) ?? source;
        // CR 613.7 — when the card it stands for was last stamped is not seen.
        assigned.TakeForkIdentity(physical, ZoneType.Exile, stampedAs: source);
        var wrapper = new ManifestedCreature(assigned);
        wrapper.TakeForkState(permanent, ZoneType.Battlefield);
        _assigned.Add(wrapper);
        if (physical != source) cards.Add(physical.InstanceId, assigned);
        else wrapper.UseForkAlias(permanent.FaceDownId!.Value);
        return wrapper;
    }

    /// <summary>Whether <paramref name="card"/>, of the copy, was built from an assigned print.</summary>
    internal bool IsAssigned(Card card) => _assigned.Contains(card);

    internal void RestorePublicState(ManifestedCreature wrapper, Permanent live, SimRebinder rebinder)
    {
        foreach (var ability in live.AbilitiesPublicWhileFaceDown)
        {
            var grant = (IAbility)rebinder.Rebind(ability)!;
            wrapper.AddAbility(grant);
            wrapper.MarkFaceDownIntrinsicAbility(grant);
        }
        if (_layerGrants.TryGetValue(live, out var grants))
            foreach (var ability in grants)
                wrapper.AddAbility((IAbility)rebinder.Rebind(ability)!);
        wrapper.LiveState.ReturnsOnDeparture =
            (List<Primitives.DepartureHold>?)rebinder.Rebind(wrapper.LiveState.ReturnsOnDeparture);
    }

    internal void Redeal(Player viewer)
    {
        foreach (var seat in Game.Players)
        {
            var guessed = seat.Zones.Hand.CardsView.Concat(seat.Zones.Library.CardsView)
                .Concat(seat.Zones.Sideboard.CardsView)
                .Concat(seat.Zones.Exile.CardsView.Where(c => !SeatCardView.Of(viewer, c).MayKnowFace))
                .Concat(Game.Players.SelectMany(p => p.Zones.Battlefield.CardsView)
                    .OfType<ManifestedCreature>().Where(c => c.Owner == seat && !SeatCardView.Of(viewer, c).MayKnowFace)
                    .Select(c => c.UnderlyingCard));
            SeatLibrary.Redeal(viewer, seat, guessed);
        }
    }
}
