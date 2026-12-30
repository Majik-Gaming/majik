using System.Collections.Immutable;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>CR 605.1b: a targetless trigger that can add mana. Registered
/// with the other triggers and resolved at the mana event (CR 605.4a).</summary>
internal abstract class TriggeredManaAbility(object source, Player controller, bool expiresAtCleanup = false,
    SpendRestriction? restriction = null)
    : TriggeredAbility(source, controller, new EventTriggerCondition<ManaAbilityActivatedEvent>((_, _) => false),
        activeZones: source is ICard ? [ZoneType.Battlefield] : null)
{
    internal bool ExpiresAtCleanup { get; } = expiresAtCleanup;
    internal SpendRestriction? SpendRestriction { get; } = restriction;

    internal bool Active => IsActiveFace()
        && (ExpiresAtCleanup || Source is not ICard card || ActiveInSourceZone(this, card));

    internal static bool AttachedLand(TriggeredManaAbility ability, ManaProduction production) =>
        ability.Source is Permanent aura && ReferenceEquals(aura.AttachedTo, production.Source)
        && production.Source is Permanent land && CurrentCharacteristics.HasType(land, CardType.Land);

    internal static IReadOnlyList<ManaCost> OneOfProduced(ManaProduction production) =>
        ManaUnit.Of(production.Mana, default, ManaDuration.Step)
            .Select(u => u.Color).Distinct().Select(OneOfType).ToArray();

    internal static ManaCost OneOfType(ManaColor type) =>
        type == ManaColor.Colorless ? ManaCost.Parse("{C}") : ManaCost.OneOf(type);

    internal static ImmutableArray<ManaCost> AnyColor { get; } =
        [ManaCost.Parse("G"), ManaCost.Parse("W"), ManaCost.Parse("U"), ManaCost.Parse("B"), ManaCost.Parse("R")];

    internal static ImmutableArray<ManaCost> TwoOfAnyColors { get; } = AnyColor
        .SelectMany((first, index) => AnyColor.Skip(index).Select(first.Combine)).ToImmutableArray();
}

internal enum TapOrder { Free, Ordered, Distinct }

internal sealed class TappedForManaAbility(object source, Player controller,
    Func<TriggeredManaAbility, ManaProduction, bool> matches,
    Func<TriggeredManaAbility, ManaProduction, IReadOnlyList<ManaCost>> outputs,
    Func<TriggeredManaAbility, ManaProduction, Player>? recipient = null,
    Func<TriggeredManaAbility, ManaProduction, Player>? chooser = null,
    SpendRestriction? restriction = null, ManaDuration duration = ManaDuration.Step,
    Func<TriggeredManaAbility, ManaProduction, bool>? rider = null, bool expiresAtCleanup = false)
    : TriggeredManaAbility(source, controller, expiresAtCleanup, restriction)
{
    private enum TapScope { Any, Controller, AttachedLand }
    private TapScope Scope { get; init; }

    // These factories describe predicates and outputs that only read the source's
    // types or attachment, the listener's choices, and this activation's mana.
    // A caller-supplied callback has no such guarantee.
    private bool ReadsOnlyTapFacts { get; init; }

    /// <summary>What <see cref="Watching"/> was asked to watch, as values, so two such abilities can be compared.</summary>
    /// <remarks><c>Attached</c> is what the enchanted land's tap adds: the listed mana, or "the chosen color".</remarks>
    internal (ObjectFilter What, bool AnyPlayer, bool ColorlessOnly, string? Bonus, int Damage, string? Attached)? Watched { get; private init; }

    internal static TappedForManaAbility ForController(object source, Player controller,
        CardType type, bool onlyTokens = false, ManaCost? bonus = null) =>
        Watching(source, controller,
            onlyTokens ? ObjectFilter.Is(type) & ObjectFilter.Token : ObjectFilter.Is(type),
            anyPlayer: false, colorlessOnly: false, bonus);

    /// <summary>"Whenever [someone] taps [a permanent] for mana, [they] add ..." (CR 106.12, 605.1b). The tapper is
    /// the player who receives and chooses. <paramref name="what"/> may ask only what <see cref="TapFacts"/> reads, so
    /// two equal sources stay interchangeable to the payment planner.</summary>
    /// <param name="anyPlayer">"A player taps" or "is tapped for mana": every player's tap. Else the controller's.</param>
    /// <param name="colorlessOnly">"For {C}": only a tap that produced colorless mana (CR 106.12a), once per tap.</param>
    /// <param name="bonus">The printed mana; null for one mana of any type the tap produced.</param>
    internal static TappedForManaAbility Watching(object source, Player controller, ObjectFilter what,
        bool anyPlayer, bool colorlessOnly, ManaCost? bonus, int damage = 0)
    {
        if (!TapFacts.Reads(what))
            throw new NotSupportedException($"A tapped-for-mana trigger cannot ask {what} of the tapped permanent.");
        return new(source, controller,
            (_, tap) => tap.Source is Permanent permanent && TapFacts.Matches(what, permanent, tap.As)
                && (!colorlessOnly || ManaUnit.Of(tap.Mana, default, ManaDuration.Step).Any(u => u.Color == ManaColor.Colorless)),
            bonus is null ? static (_, tap) => OneOfProduced(tap) : (_, _) => [bonus],
            rider: damage == 0 ? null : DamagesThePlayer(damage))
        {
            Scope = anyPlayer ? TapScope.Any : TapScope.Controller,
            ReadsOnlyTapFacts = damage == 0,
            DealsDamagePerLandTap = damage > 0 && what.Equals(ObjectFilter.Is(CardType.Land)),
            Watched = (what, anyPlayer, colorlessOnly, bonus?.ToBraceString(), damage, null),
        };
    }

    // CR 605.4a: the damage is dealt as the ability resolves, at once. A payment that used the tap can be taken back
    // only while nothing replaces what the damage does.
    private static Func<TriggeredManaAbility, ManaProduction, bool> DamagesThePlayer(int damage) => (trigger, mana) =>
    {
        var replacements = mana.Player.Game?.Services.Replacements;
        var reversible = replacements is null
            || (replacements.Registered<Effects.DamageIntent>().Count == 0
                && replacements.Registered<Effects.LifeLossIntent>().Count == 0
                && replacements.Registered<Effects.LifeGainIntent>().Count == 0
                && replacements.Registered<Effects.PlayerCounterAddIntent>().Count == 0);
        Primitives.Fx.DealDamageFrom(trigger.Source, mana.Player, damage);
        return reversible;
    };

    internal static TappedForManaAbility ForAttachedLand(object source, Player controller,
        ImmutableArray<ManaCost> options) =>
        new(source, controller, AttachedLand, (_, _) => options)
        {
            Scope = TapScope.AttachedLand,
            ReadsOnlyTapFacts = true,
            Watched = OnTheEnchantedLand(string.Join(",", options.Select(option => option.ToBraceString()))),
        };

    private static (ObjectFilter, bool, bool, string?, int, string?) OnTheEnchantedLand(string adds) =>
        (ObjectFilter.Is(CardType.Land), true, false, null, 0, adds);

    internal static TappedForManaAbility ForAttachedLand(object source, Player controller,
        Func<TriggeredManaAbility, ManaProduction, IReadOnlyList<ManaCost>> outputs) =>
        new(source, controller, AttachedLand, outputs) { Scope = TapScope.AttachedLand };

    internal static TappedForManaAbility ForAttachedLandLinkedColor(Card source, Player controller) =>
        new(source, controller, AttachedLand,
            static (ability, _) => ColorChoice.LinkedColorAt((Card)ability.Source, ability.CopyEffect) is { } color
                ? [ManaCost.OneOf(color)] : [])
        {
            Scope = TapScope.AttachedLand,
            ReadsOnlyTapFacts = true,
            Watched = OnTheEnchantedLand("the chosen color"),
        };

    internal static TappedForManaAbility ForLandSubtype(object source, Player controller, CardSubtype subtype,
        ImmutableArray<ManaCost> landOptions, ImmutableArray<ManaCost> snowOptions, SpendRestriction restriction)
    {
        var landWithSubtype = ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(subtype);
        return new(source, controller, (_, tap) => tap.Source is Permanent land
            && TapFacts.Matches(landWithSubtype, land, tap.As),
            (_, tap) => ManaUnit.IsSnowSource(tap.Source, tap.Player.Game, tap.As ?? ManaUnit.SourceOf(tap.Source))
                ? snowOptions : landOptions, restriction: restriction)
        {
            ReadsOnlyTapFacts = true,
        };
    }

    // CR 605.3a, 605.4a. Ask only after proving type and control stable. An
    // Aura listens to its enchanted land, regardless of who controls the Aura.
    internal bool CanSeePayersTap(Player payer, IReadOnlySet<object>? tapSources) =>
        tapSources is not { Count: 0 } && (Scope switch
        {
            TapScope.Controller => ReferenceEquals(Controller, payer),
            TapScope.AttachedLand => Source is Permanent { AttachedTo: { } land }
                && ReferenceEquals(land.Controller, payer) && (tapSources is null || tapSources.Contains(land)),
            _ => true,
        });

    // The damage depends on the number of land taps, never which identical
    // land paid. Preserve the order relative to other actions (CR 605.4a).
    internal bool DealsDamagePerLandTap { get; init; }

    // These triggers add a fixed bonus or copy a type that was produced.
    // Removing a unit from the production cannot unlock a new bonus.
    internal bool OutputBoundedByProduction => ReadsOnlyTapFacts || DealsDamagePerLandTap;

    internal TapOrder PaymentOrder(IReadOnlySet<ICard> departures, ISet<object?>? distinguished)
    {
        if (Source is ICard source && departures.Contains(source) || recipient is not null) return TapOrder.Distinct;
        if (DealsDamagePerLandTap) return TapOrder.Ordered;
        if (rider is not null) return TapOrder.Distinct;
        if (ReadsOnlyTapFacts) return TapOrder.Free;
        if (Scope != TapScope.AttachedLand || Source is not Permanent { AttachedTo: { } host }) return TapOrder.Distinct;
        // The callback belongs to the enchanted land. Keep it out of every
        // group, even if its current output matches another land's.
        distinguished?.Add(host);
        return TapOrder.Ordered;
    }

    internal ManaFiring? Match(ManaProduction production)
    {
        if (Scope == TapScope.Controller && !ReferenceEquals(Controller, production.Player)) return null;
        if (!matches(this, production)) return null;
        var options = outputs(this, production);
        if (options.Count == 0) return null;
        var player = recipient?.Invoke(this, production) ?? production.Player;
        return new ManaFiring(Controller, player, chooser?.Invoke(this, production) ?? player, Source as Card,
            Source is Card c ? c.Ref : default, options, SpendRestriction, duration,
            rider is null ? null : () => rider(this, production), DealsDamagePerLandTap);
    }
}

// The chainable shape has no user-supplied predicate, output function or rider.
internal sealed class ManaAddedAbility(Card source, Player controller)
    : TriggeredManaAbility(source, controller)
{
    internal ManaColor? Chosen => ColorChoice.LinkedColorAt((Card)Source, CopyEffect);

    internal ManaFiring? Match(ManaAddedEvent added)
    {
        var color = Chosen;
        if (color is null || !added.FromLand || added.Player != Controller.Id || added.Mana[color.Value] == 0)
            return null;
        return new ManaFiring(Controller, Controller, Controller, (Card)Source, ((Card)Source).Ref,
            [ManaCost.OneOf(color.Value)], null, ManaDuration.Step, null);
    }
}

/// <param name="As">The object the source was as it was tapped, for one that has since left (CR 608.2h).</param>
internal sealed record ManaProduction(Player Player, object? Source, ManaCost Mana, IManaAbility Ability,
    ObjectRef? As = null);

// Only characteristics that the pool's mana-added trigger reads are captured.
internal sealed record ManaAddedEvent(Guid Player, ObjectRef Source, Guid? Controller, bool FromLand, ManaCounts Mana);

internal sealed record ManaFiring(Player Controller, Player Recipient, Player Chooser, Card? Card, ObjectRef Source,
    IReadOnlyList<ManaCost> Options, SpendRestriction? Restriction, ManaDuration Duration, Func<bool>? Rider, bool DealsDamageToPayer = false)
{
    internal IReadOnlyList<ManaUnit> Units(ManaCost output) =>
        ManaUnit.Of(output, Source, Duration, Restriction, rider: null, snow: ManaUnit.IsSnowSource(Card, Recipient.Game, Source),
            treasure: ManaUnit.IsTreasureSource(Card, Source), producer: Card, game: Recipient.Game);
}
