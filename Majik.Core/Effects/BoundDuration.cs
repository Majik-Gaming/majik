using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>CR 611.2b, 400.7: a condition refers to the objects as they existed
/// when the effect resolved and the player who controlled that resolution.</summary>
internal sealed class BoundDuration(
    DurationDef.Conditional definition, ICard? source, Permanent? affected, Player? you, Player? namedPlayer = null)
{
    private readonly TrackedObject? _source = TrackedObject.Of(source);
    private readonly TrackedObject? _affected = TrackedObject.Of(affected);

    public bool Ended { get; private set; }

    public bool ReadsPower { get; } = definition.Conditions.Any(t => t.State == DurationState.PowerAtMostOther);
    public bool ReadsCounters { get; } = definition.Conditions.Any(t => t.State == DurationState.HasCounter);
    public bool ReadsAttachments { get; } = definition.Conditions.Any(t => t.State == DurationState.Enchanted);

    public bool CanStart(ContinuousEffectsService service, Abilities.ResolutionContext? resolution)
    {
        if (!Holds(service)) return false;
        return resolution?.SourceHistory is not { } announced || resolution.ResolutionHistory is not { } start
            || DurationHistory.Of(_source?.Current) is not { } now || announced.Allows(definition, start, now);
    }

    // The goad tracker compares bindings for the same affected object and resolving player.
    internal bool SameCondition(DurationDef.Conditional other, ICard? source, Player? named) =>
        definition.Conditions.SequenceEqual(other.Conditions) && ReferenceEquals(_source?.Current, source) && namedPlayer == named;

    public void End() => Ended = true;

    // CR 734.1: a rolled-back action never changed the condition.
    public void Resume() => Ended = false;

    /// <summary>The objects the condition is about.</summary>
    internal IEnumerable<Card> Objects
    {
        get
        {
            if (_source is not null) yield return _source.Card;
            if (_affected is not null) yield return _affected.Card;
        }
    }

    /// <summary>Whether any candidate departure would end this bound duration (CR 611.2b).</summary>
    internal bool DependsOnDepartureOf(IReadOnlySet<ICard> candidates)
    {
        foreach (var term in definition.Conditions)
        {
            var tracked = term.Object == DurationObject.Source ? _source : _affected;
            if (OnBattlefield(tracked) is not { } card) continue;
            if (candidates.Contains(card)) return true;
            if (term.State == DurationState.Enchanted && card is Permanent bearer)
                for (var slot = 0; slot < bearer.AttachmentSlots; slot++)
                    if (bearer.AttachmentIn(slot) is { } attachment && candidates.Contains(attachment)) return true;
        }
        return false;
    }

    internal bool DependsOnCountersOf(IReadOnlySet<ICard> candidates)
    {
        foreach (var term in definition.Conditions)
            if (term.State == DurationState.HasCounter
                && OnBattlefield(term.Object == DurationObject.Source ? _source : _affected) is { } card
                && candidates.Contains(card)) return true;
        return false;
    }

    // Resolved designations keep only active bindings. Their links are remade
    // on the fork's battlefield objects and players (CR 400.7).
    internal BoundDuration CopyFor(Func<Card, ICard> card, IReadOnlyDictionary<Player, Player> players)
    {
        return new(definition, CopyObject(_source), CopyObject(_affected) as Permanent,
            CopyPlayer(you), CopyPlayer(namedPlayer));

        ICard? CopyObject(TrackedObject? tracked) => OnBattlefield(tracked) is { } live ? card(live) : null;
        Player? CopyPlayer(Player? player) => player is null ? null : players.GetValueOrDefault(player);
    }

    public bool Holds(ContinuousEffectsService? powerReader)
    {
        if (Ended) return false;
        for (var i = 0; i < definition.Conditions.Length; i++)
        {
            var term = definition.Conditions[i];
            var tracked = term.Object == DurationObject.Source ? _source : _affected;
            if (OnBattlefield(tracked) is not { } card) return false;
            if (term.State == DurationState.Tapped && card is not Permanent { IsTapped: true }) return false;
            if (term.State == DurationState.ControlledByYou && (you is null || card.Controller != you)) return false;
            if (term.State == DurationState.ControlledByNamedPlayer && (namedPlayer is null || card.Controller != namedPlayer)) return false;
            if (term.State == DurationState.HasCounter
                && (term.Counter is not { } counter || card is not Permanent permanent || permanent.Counters.Count(counter) == 0))
                return false;
            if (term.State == DurationState.Enchanted && (card is not Permanent host
                || !(powerReader?.Observe(() => IsEnchanted(host)) ?? IsEnchanted(host)))) return false;
            if (powerReader != null && term.State == DurationState.PowerAtMostOther)
            {
                var other = term.Object == DurationObject.Source ? _affected : _source;
                if (card is not Permanent left || OnBattlefield(other) is not Permanent right
                    || !powerReader.PowerAtMost(left, right)) return false;
            }
        }
        return true;
    }

    // CR 303.4b, 702.26b. Only an Aura that is still attached and in the game enchants the host.
    internal static bool IsEnchanted(Permanent host)
    {
        for (var slot = 0; slot < host.AttachmentSlots; slot++)
            if (host.AttachmentIn(slot) is { IsPresentOnBattlefield: true } attachment
                && CurrentCharacteristics.HasSubtype(attachment, CardSubtype.Aura)) return true;
        return false;
    }

    /// <summary>CR 611.2b. Read duration terms whose facts the mana prefix projects.
    /// Control of an object that a control effect can reach, and a power comparison, would also need the projected
    /// layers.</summary>
    internal bool? HoldsDuringManaPayment(ManaPaymentState payment)
    {
        if (Ended) return false;
        foreach (var term in definition.Conditions)
        {
            var tracked = term.Object == DurationObject.Source ? _source : _affected;
            if (OnBattlefield(tracked) is not { } card || payment.Unavailable.Contains(card)) return false;
            switch (term.State)
            {
                case DurationState.OnBattlefield:
                    break;
                case DurationState.Tapped:
                    if (card is not Permanent permanent || !permanent.IsTapped && !payment.Tapped.Contains(card)) return false;
                    break;
                case DurationState.HasCounter:
                    if (term.Counter is not { } counter || card is not Permanent counted
                        || counted.Counters.Count(counter) + payment.CounterChanges.GetValueOrDefault((counted, counter)) <= 0)
                        return false;
                    break;
                case DurationState.ControlledByYou or DurationState.ControlledByNamedPlayer
                    when card is Permanent held && KeepsItsController(held, payment.Payer.Game):
                    if (held.Controller != (term.State == DurationState.ControlledByYou ? you : namedPlayer)) return false;
                    break;
                default:
                    return null;
            }
        }
        return true;
    }

    // CR 110.2, 613.1b. With no control effect that can reach it, a permanent keeps its controller during a payment.
    private static bool KeepsItsController(Permanent held, Game.Game? game) =>
        game?.Services.Effects.RegisteredEffects.All(effect => effect is IDefinedEffect data
            ? data.Def.Parts.All(part => (part.Changes & CharacteristicSet.Controller) == 0)
                || data.Def.Affects is SourceSelector && data.Anchor is { } affected && !ReferenceEquals(affected, held)
            : !effect.ChangesCharacteristics || effect.Layer > Layer.Control) == true;

    private static Card? OnBattlefield(TrackedObject? tracked) =>
        tracked?.Current is { IsPresentOnBattlefield: true } card ? card : null;
}
