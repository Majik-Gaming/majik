using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

// Only the alternatives supported by the shared calculation are expressible.
public enum ModifierLifetime { Battlefield, ThisSpell }
public enum AffectedCaster { Any, Controller, Opponents }
public enum CostCondition { OutsideCastersTurn, Always }
public enum CostOperation { Increase, Reduce }
internal enum CostKeyword { None, Affinity, Undaunted }

/// <summary>Coloured mana symbols a modifier takes off the cost beside its generic amount
/// ({2}{U}); what the cost does not require of a colour comes off its generic part (CR 118.7b-c).</summary>
public readonly record struct CostPips(int White = 0, int Blue = 0, int Black = 0, int Red = 0, int Green = 0)
{
    internal int Total => White + Blue + Black + Red + Green;

    internal CostPips Add(CostPips other, int times) => new(White + other.White * times, Blue + other.Blue * times,
        Black + other.Black * times, Red + other.Red * times, Green + other.Green * times);
}

/// <summary>One printed cost adjustment (CR 601.2f, 118.7). The frame contains
/// only values. Each occurrence is bound separately, including on copies (CR 707.2).</summary>
public sealed record CostModifierDef(
    ModifierLifetime Lifetime,
    AffectedCaster Caster,
    CostCondition Condition,
    CostOperation Operation,
    int Generic,
    CostSpellFilter? Filter = null,
    CostAmount? Amount = null) : FrameDef
{
    /// <summary>The coloured symbols of the reduction; each is scaled by <see cref="Amount"/> as
    /// <see cref="Generic"/> is.</summary>
    public CostPips Pips { get; init; }

    public CostTargetPrice? Targets { get; init; }

    public bool ColoredOnly { get; init; }
    public int? MinimumManaValue { get; init; }
    public ZoneType? From { get; init; }

    public QuantityDef? Quantity { get; init; }
    public ConditionDef? Requirement { get; init; }
    /// <summary>CR 601.2f — "Dash costs you pay": only a cast that pays this keyword's price.</summary>
    public AlternativePriceKeyword? PaidPrice { get; init; }
    public OptionalPriceKind? LinkedAdditionalPrice { get; init; }

    internal CostKeyword PrintedKeyword { get; init; }
    internal bool EachSpell { get; init; }

    internal bool ForecastsOnEntry => Lifetime == ModifierLifetime.Battlefield && Condition == CostCondition.Always
        && Requirement is null && Amount is null && Quantity is null && Targets is null
        && Filter is not (CostSpellFilter.ChosenType or CostSpellFilter.CreatureOfChosenType);

    // CR 607.2d. "Of the chosen type" reads this face's as-enters choice.
    internal override IEnumerable<LinkDef> Reads => Filter switch
    {
        CostSpellFilter.ChosenType => [new LinkDef.Chosen(ChoiceSlot.CardType)],
        CostSpellFilter.CreatureOfChosenType => [new LinkDef.Chosen(ChoiceSlot.CreatureType)],
        _ => [],
    };

    internal override void Materialize(FrameBuildContext context)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(Generic);
        if (Pips == default) ArgumentOutOfRangeException.ThrowIfZero(Generic);
        if (Lifetime == ModifierLifetime.Battlefield
            && (Requirement is null or { AsksTheAttack: false, AsksTheEventObject: false })
            && (Quantity is null || Quantity.CanReadForPlayer)
            && (!ColoredOnly || Operation == CostOperation.Reduce && Generic == 0)
            && From is null or ZoneType.Graveyard)
        {
            context.Add(new CostModifierAbility(this));
            return;
        }
        if (Lifetime == ModifierLifetime.ThisSpell && Caster == AffectedCaster.Controller
            && Condition == CostCondition.Always && Filter is null && Amount is null
            && !ColoredOnly && MinimumManaValue is null && From is null
            && (Quantity is null || Quantity.CanReadForPlayer)
            && (Requirement is null || Requirement.AsksOnlyPlayers))
        {
            context.Add(new CostModifierAbility(this));
            return;
        }

        if (Quantity is not null || Requirement is not null || ColoredOnly || MinimumManaValue is not null || From is not null
            || (Lifetime, Caster, Condition, Operation, Filter, Amount) is not
            (ModifierLifetime.ThisSpell, AffectedCaster.Controller, CostCondition.Always, CostOperation.Reduce, null, not null))
            throw new NotSupportedException($"Unsupported cost modifier: {this}");
        context.Add(new CostModifierAbility(this));
    }

    // CR 109.5. "You" refers to the controller of the source now.
    internal bool Applies(in CostModifierContext context, ref IReadOnlySet<ManaColor>? colors)
    {
        if (Caster == AffectedCaster.Controller && !ReferenceEquals(context.Caster, context.Source.Controller)) return false;
        if (PaidPrice is { } paid && context.Price != paid) return false;
        if (Caster == AffectedCaster.Opponents && (context.Source.Controller is not { } you
            || ReferenceEquals(context.Caster, you) || context.Caster.Game?.AreOpponents(context.Caster.Id, you.Id) == false))
            return false;
        if (Condition == CostCondition.OutsideCastersTurn && ReferenceEquals(context.Caster, context.RequireActivePlayer())) return false;
        // CR 109.5, 404.2: "your graveyard" holds the cards you own; one cast from another player's isn't from it.
        // CR 601.2a, 601.2f: the total is set after the card has moved to the stack, so the cast knows where it came from.
        if (From is { } from && ((context.Caster.Game?.Services.Stack.FindCast(context.Spell)?.From ?? context.Spell.Zone) != from
                || from == ZoneType.Graveyard && !ReferenceEquals(context.Spell.Owner, context.Source.Controller))
            || MinimumManaValue is { } minimum && Rules.SpellManaValue.With(context.Spell, context.X) < minimum)
            return false;
        if (Requirement is { } requirement && (context.Source is not Permanent permanent
            || permanent.Controller is not { } controller || !requirement.Holds(permanent, controller))) return false;
        return Filter switch
        {
            null => true,
            CostSpellFilter.ChosenType => IsOfChosenType(context),
            CostSpellFilter.CreatureOfChosenType => IsCreatureOfChosenType(context),
            CostSpellFilter.CreaturePower power => power.Matches(context.Spell, context.Caster),
            _ => Filter.Matches(context.Spell, ref colors),
        };
    }

    // CR 607.2d, 400.7 — the choice this object made as it entered; with none made, nothing is of it.
    private static bool IsOfChosenType(in CostModifierContext context) =>
        context.Source is Card { ChoicesMade: { CardType: { } chosen } choice }
        && choice.CardTypeCopyEffect == context.CopyEffect && CurrentCharacteristics.HasType(context.Spell, chosen);

    private static bool IsCreatureOfChosenType(in CostModifierContext context) =>
        context.Source is Card { ChoicesMade: { CreatureType: { } name } choice }
        && choice.CreatureTypeCopyEffect == context.CopyEffect && CreatureTypes.ToSubtype(name) is { } chosen
        && CurrentCharacteristics.HasType(context.Spell, CardType.Creature) && CurrentCharacteristics.HasSubtype(context.Spell, chosen);
}
