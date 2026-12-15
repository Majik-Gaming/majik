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
    ReferenceType = 4,
    /// <summary>Something in the game holds a player's agent, which may remember what only that player has seen.</summary>
    PlayerAgent = 8,
    /// <summary>A face-down object's owner has a public record that could identify it.</summary>
    PublicPast = 16,
}

/// <summary>Something met while the copy was made that no seat may have: the copy is refused.</summary>
internal sealed class SeatForkRefusedException(SeatForkRefusal refusal, string message) : InvalidOperationException(message)
{
    internal SeatForkRefusal Refusal { get; } = refusal;
}

/// <summary>The source operands of a seat copy. Kept only while the copy is assembled.</summary>
internal sealed class SeatFork
{
    private readonly Dictionary<Card, string> _assignments = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Guid> _concealed = [];
    private readonly Dictionary<Permanent, List<IAbility>> _layerGrants = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<IAbility> _publicGrants = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Card, Guid> _handles = new(ReferenceEqualityComparer.Instance);
    private readonly List<Card> _substitutes = [];

    // Given to each card of a hidden hand or library: no fewer moves than any of them has made.
    private readonly int _movesOfAHiddenCard;

    internal Game.Game Game { get; set; } = null!;

    internal SeatFork(IReadOnlyList<Player> players, SeatForkPlan plan)
    {
        if (!players.Contains(plan.Viewer)) throw new ArgumentException("The viewer must be seated.", nameof(plan));
        using var scope = plan.Viewer.Game?.EnterRegistryScope();
        // How often the cards of the game have moved, together: everyone sees every move.
        var moves = 0L;
        foreach (var player in players)
        foreach (var zone in GameStateCloner.ZoneTypes)
        foreach (Card card in player.Zones.GetZone(zone).CardsView)
        {
            moves += card.Ref.Incarnation;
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
        foreach (var player in players) HideWhichCardIsWhich(player);
        _movesOfAHiddenCard = (int)Math.Min(moves, int.MaxValue / 2);
    }

    // CR 400.2, 401.2, 402.3: a seat sees that cards are in a hand or a library, not which one is
    // where. A card's id, how often it has moved and its timestamp say so: the stamps of a deck are
    // in the order of its list, and the last known information of a card all have seen names its id.
    // The substitutes there take their owner's hidden ids in the order of the ids themselves.
    private void HideWhichCardIsWhich(Player player)
    {
        var unordered = _assignments.Keys
            .Where(card => card.Zone is ZoneType.Hand or ZoneType.Library && card.HeldBy is { } zone
                && (zone == player.Zones.Hand || zone == player.Zones.Library)).ToArray();
        var handles = unordered.Select(card => card.InstanceId).Order().ToArray();
        for (var i = 0; i < unordered.Length; i++) _handles.Add(unordered[i], handles[i]);
    }

    // CR 400.2, 406.3, 708.5: do not ask which hidden card a public record names. A look at
    // one of two identical cards after a shuffle must not tell the viewer which copy they saw.
    // A known move to hand or library is enough, even if a card has since become visible.
    private bool MayBeACardAllHaveSeen(Player viewer)
    {
        if (!_assignments.Keys.Any(card => card.Zone is ZoneType.Battlefield or ZoneType.Exile)) return false;
        var owners = _assignments.Keys.Where(card => card.Zone is ZoneType.Battlefield or ZoneType.Exile)
            .Select(card => card.Owner).OfType<Player>().ToHashSet();
        var publicIds = new HashSet<Guid>();
        foreach (var player in viewer.Game?.Players ?? [viewer])
        foreach (var zone in GameStateCloner.ZoneTypes)
        {
            if (zone is ZoneType.Hand or ZoneType.Library or ZoneType.Sideboard) continue;
            foreach (var card in player.Zones.GetZone(zone).CardsView)
            {
                var view = SeatCardView.Of(viewer, card);
                if (!view.IsFaceDown && view.MayKnowFace) publicIds.Add(view.Key);
            }
        }
        return owners.Any(player => player.Memory.Any(past => past.Owner == player && !past.Status.IsFaceDown
            && past.Zone is ZoneType.Battlefield or ZoneType.Stack or ZoneType.Graveyard
            && (past.MovedTo is ZoneType.Hand or ZoneType.Library || !publicIds.Contains(past.Ref.CardId))));
    }

    /// <summary>The id the copy's card for <paramref name="card"/> is found by.</summary>
    internal Guid HandleOf(Card card) => _handles.GetValueOrDefault(card, card.InstanceId);

    /// <summary>Whether <paramref name="card"/> is one of a hidden hand or library, of which nothing may tell which it is.</summary>
    internal bool HidesWhich(Card card) => _handles.ContainsKey(card);

    /// <summary>Whether a record of the object's public past is kept out of the copy.</summary>
    internal bool Forgets(ObjectSnapshot past) => Conceals(past.Ref.CardId)
        && (past.Status.IsFaceDown || past.Zone is ZoneType.Hand or ZoneType.Library or ZoneType.Exile);

    /// <summary>CR 903.3 — where a commander no one can see is, is hidden. In the copy it is the card
    /// assigned that commander's name, if any.</summary>
    internal void Redesignate(CommanderState commanders, IReadOnlyDictionary<Guid, ICard> cards) =>
        commanders.Redesignate(info => cards.ContainsKey(info.Card) && !Conceals(info.Card) ? info.Card
            : _substitutes.Find(card => card.Owner?.Id == info.Owner && card.Name == info.Name)?.InstanceId
                ?? DeterministicIdScope.NewId());

    internal SeatForkRefusal Refusal(Player viewer, Stack.Stack? stack)
    {
        using var scope = viewer.Game?.EnterRegistryScope();
        var result = SeatForkRefusal.None;
        if (stack is not null && (stack.ObjectsTopFirst.Any(HiddenSpell) || HiddenSpell(stack.CurrentlyResolving)
                || stack.BeingCast.Any(cast => cast.Caster != viewer && SeatCardView.Of(viewer, cast.Card).IsFaceDown)))
            result |= SeatForkRefusal.StackEntry;
        if (MayBeACardAllHaveSeen(viewer)) result |= SeatForkRefusal.PublicPast;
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

    internal bool Conceals(ICard? card) => card is not null && _concealed.Contains(card.InstanceId);
    internal bool Replaces(Card card) => _assignments.ContainsKey(card);
    internal bool Conceals(Guid id) => _concealed.Contains(id);
    internal bool Keeps(IAbility ability) => _publicGrants.Contains(ability);

    internal bool Drops(ContinuousEffect effect) =>
        effect is StaticAbilityEffect own && Conceals(own.StaticSource) && !effect.Given
        && (effect.RequiredAbility is not { } required || !Keeps(required.Ability));

    internal Card? Build(Card source, Player owner, Dictionary<Guid, ICard> cards)
    {
        if (!_assignments.TryGetValue(source, out var print)) return null;
        var assigned = (Card)Game.CreateCard(owner, print);
        _substitutes.Add(assigned);
        if (source is not Permanent { Zone: ZoneType.Battlefield } permanent)
        {
            assigned.TakeForkState(source, source.Zone);
            if (_handles.TryGetValue(source, out var handle)) assigned.TakeHiddenIdentity(handle, _movesOfAHiddenCard);
            return assigned;
        }

        var physical = ZoneService.StandsFor(source) ?? source;
        assigned.TakeForkIdentity(physical, ZoneType.Exile);
        var wrapper = new ManifestedCreature(assigned);
        wrapper.TakeForkState(permanent, ZoneType.Battlefield);
        if (physical != source) cards.Add(physical.InstanceId, assigned);
        else wrapper.UseForkAlias(permanent.FaceDownId!.Value);
        return wrapper;
    }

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
