using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>Characteristics of the proposed spell, including its chosen face (CR 601.2a, 716.3b).</summary>
public abstract record CostSpellFilter
{
    private protected CostSpellFilter() { }

    internal abstract bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors);

    internal static Both CreatureOfSubtype(CardSubtype subtype) => new(new Subtype(subtype), new Type(CardType.Creature));

    internal CardSubtype? CreatureSubtype =>
        this is Both { Left: Subtype(var subtype), Right: Type(CardType.Creature) } ? subtype : null;

    // CR 601.2a. "Spells", with nothing said about which.
    internal sealed record Any : CostSpellFilter
    {
        internal override bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors) => true;
    }

    // CR 607.2d. "Of the chosen type": the card type the source's as-enters choice named. It is a
    // link, so the modifier reads it from its source (CostModifierDef.Applies), not from the spell.
    internal sealed record ChosenType : CostSpellFilter
    {
        internal override bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors) =>
            throw new InvalidOperationException("The chosen type is read from the source of the modifier (CR 607.2d).");
    }

    // CR 205.3m, 607.2d. The source's creature type choice qualifies creature spells.
    internal sealed record CreatureOfChosenType : CostSpellFilter
    {
        internal override bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors) =>
            throw new InvalidOperationException("The chosen creature type is read from the source of the modifier (CR 607.2d).");
    }

    internal sealed record CreaturePower(ObjectFilter.PowerCompared Bound) : CostSpellFilter
    {
        internal override bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors) =>
            throw new InvalidOperationException("The proposed spell's power requires its caster (CR 109.5, 601.2a).");

        internal bool Matches(ICard spell, Player caster) =>
            spell is Permanent permanent && CurrentCharacteristics.HasType(spell, CardType.Creature)
            && permanent.PowerAsSpell(caster) is { } power && Bound.Includes(power);
    }

    // CR 208.1, 604.3: use the creature card's characteristics in its current zone.
    internal sealed record CreatureTotalPowerToughnessAtMost(int Maximum) : CostSpellFilter
    {
        internal override bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors) =>
            TargetCandidateService.PowerAndToughness(spell) is { } size && (long)size.Power + size.Toughness <= Maximum;
    }

    // CR 202.3. For a public card, read the mana value of the face it has in its current zone.
    internal sealed record ManaValueAtMost(int Maximum) : CostSpellFilter
    {
        internal override bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors) =>
            CurrentCharacteristics.ManaValue(spell) <= Maximum;
    }

    internal sealed record Type(CardType Value) : CostSpellFilter
    {
        internal override bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors) =>
            CurrentCharacteristics.HasType(spell, Value);
    }

    // CR 105.2: a spell with two or more colors, and one with exactly one.
    internal sealed record Multicolored : CostSpellFilter
    {
        internal override bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors) =>
            (colors ??= CurrentCharacteristics.Colors(spell)).Count > 1;
    }

    internal sealed record Monocolored : CostSpellFilter
    {
        internal override bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors) =>
            (colors ??= CurrentCharacteristics.Colors(spell)).Count == 1;
    }

    // CR 903.3. The designation follows the card, including a different face.
    internal sealed record Commander : CostSpellFilter
    {
        internal override bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors) =>
            (spell.Controller ?? spell.Owner)?.Game?.Commanders.IsCommander(spell) == true;
    }

    // CR 700.6: an artifact, a legendary or a Saga.
    internal sealed record Historic : CostSpellFilter
    {
        internal override bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors) =>
            HistoricCharacteristics.Matches(spell);
    }

    // CR 110.4a. "A permanent card": one with a permanent type.
    internal sealed record PermanentCard : CostSpellFilter
    {
        internal override bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors) => CurrentCharacteristics.IsPermanentCard(spell);
    }

    internal sealed record Subtype(CardSubtype Value) : CostSpellFilter
    {
        internal override bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors) =>
            CurrentCharacteristics.HasSubtype(spell, Value);
    }

    internal sealed record Supertype(CardSupertype Value) : CostSpellFilter
    {
        internal override bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors) =>
            CurrentCharacteristics.HasSupertype(spell, Value);
    }

    // CR 601.2a, 708.2. Read the proposed spell's abilities, including a chosen face.
    internal sealed record Keyword(ObjectFilter.WithKeyword Required) : CostSpellFilter
    {
        internal override bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors)
        {
            var abilities = spell.Abilities;
            for (var i = 0; i < abilities.Count; ++i)
                if (string.Equals(Abilities.KeywordAbility.NameOf(abilities[i]), Required.Keyword, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }
    }

    internal sealed record Color(ManaColor Value) : CostSpellFilter
    {
        internal override bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors)
        {
            colors ??= CurrentCharacteristics.Colors(spell);
            return Value == ManaColor.Colorless ? colors.Count == 0 : colors.Contains(Value);
        }
    }

    internal sealed record Except(CostSpellFilter Filter) : CostSpellFilter
    {
        internal override bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors) => !Filter.Matches(spell, ref colors);
    }

    internal sealed record Both(CostSpellFilter Left, CostSpellFilter Right) : CostSpellFilter
    {
        internal override bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors) =>
            Left.Matches(spell, ref colors) && Right.Matches(spell, ref colors);
    }

    // In 'instant and sorcery spells', either type qualifies. One ability applies once (CR 601.2f).
    internal sealed record Either(CostSpellFilter Left, CostSpellFilter Right, bool UsesAnd) : CostSpellFilter
    {
        internal override bool Matches(ICard spell, ref IReadOnlySet<ManaColor>? colors) =>
            // CR 205.2b. Read the current type line once for a pair of card types.
            Left is Type first && Right is Type second
                ? (CardTypeRules.Mask(CurrentCharacteristics.Types(spell)) & ((1u << (int)first.Value) | (1u << (int)second.Value))) != 0
                : Left.Matches(spell, ref colors) || Right.Matches(spell, ref colors);
    }
}
