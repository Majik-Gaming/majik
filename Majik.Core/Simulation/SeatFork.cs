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
}

/// <summary>The source operands of a seat copy. Kept only while the copy is assembled.</summary>
internal sealed class SeatFork
{
    private readonly Dictionary<Card, string> _assignments = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Guid> _concealed = [];
    private readonly Dictionary<Permanent, List<IAbility>> _layerGrants = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<IAbility> _publicGrants = new(ReferenceEqualityComparer.Instance);

    internal Game.Game Game { get; set; } = null!;

    internal SeatFork(IReadOnlyList<Player> players, SeatForkPlan plan)
    {
        if (!players.Contains(plan.Viewer)) throw new ArgumentException("The viewer must be seated.", nameof(plan));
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
    }

    internal SeatForkRefusal Refusal(Player viewer, Stack.Stack? stack)
    {
        using var scope = viewer.Game?.EnterRegistryScope();
        var result = SeatForkRefusal.None;
        if (stack is not null && (stack.ObjectsTopFirst.Any(HiddenSpell) || HiddenSpell(stack.CurrentlyResolving)
                || stack.BeingCast.Any(cast => cast.Caster != viewer && SeatCardView.Of(viewer, cast.Card).IsFaceDown)))
            result |= SeatForkRefusal.StackEntry;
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
        if (source is not Permanent { Zone: ZoneType.Battlefield } permanent)
        {
            assigned.TakeForkState(source, source.Zone);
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
