using System.Collections.Immutable;
using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The printed projection of one object, for a value read once at resolution (CR 208.3, 608.2h).
/// The surrounding phrase supplies the source, target, event object, or sacrifice receipt. A temporary bonus keeps the
/// projected value until cleanup (CR 611.2d). A copied spell keeps the payment receipt (CR 707.10).
/// A damage instruction can name its dealer and recipient independently, using the dealer's own characteristics
/// (CR 113.7a, 120.7).</summary>
internal static class ObjectAmountWords
{
    internal const string ItsPower = "its power";
    internal const string PowerSuffix = "'s power";
    internal const string ItsToughness = "its toughness";
    internal const string ToughnessSuffix = "'s toughness";
    internal const string ItsManaValue = "its mana value";
    internal const string CreaturePower = "that creature's power";
    internal const string TargetCreaturePower = "target creature's power";
    internal const string TargetCreatureToughness = "target creature's toughness";
    internal const string BodySum = "its power plus its toughness";
    internal const string BodyDifference = "the difference between that creature's power and its toughness";
    private const string CreatureToughness = "that creature's toughness";
    internal const string PermanentManaValue = "that permanent's mana value";
    internal const string CreatureManaValue = "that creature's mana value";
    internal const string SpellManaValue = "that spell's mana value";
    internal const string CastManaSpentWords = "the amount of mana spent to cast that spell";
    internal const string OwnCastManaSpentWords = "the amount of mana spent to cast it";
    private const string SacrificedArtifactValue = "the sacrificed artifact's mana value";
    internal const string SacrificedCreatureManaValue = "the sacrificed creature's mana value";
    internal const string SacrificedCreaturePower = "the sacrificed creature's power";
    internal const string SacrificedCreatureToughness = "the sacrificed creature's toughness";

    internal static bool NamesSacrificedCreature(string instruction) =>
        instruction.Contains("the sacrificed creature's ", StringComparison.Ordinal);

    private static readonly QuantityDef.TriggeringCreaturePower TriggeringPower = new();

    private static readonly ImmutableArray<(string Words, QuantityDef Amount)> Named =
    [
        ("the number of +1/+1 counters on it", new QuantityDef.SourceCounters(Counters.CounterType.PlusOnePlusOne, "it")),
        (CreaturePower, TriggeringPower),
        (CreatureToughness, new QuantityDef.TriggeringCreatureToughness()),
        (PermanentManaValue, new QuantityDef.TriggeringPermanentManaValue()),
        (SpellManaValue, new QuantityDef.TriggeringSpellManaValue()),
        (CastManaSpentWords, new QuantityDef.TriggeringCastManaSpent()),
        (SacrificedCreaturePower, new QuantityDef.SacrificedPower()),
        (SacrificedArtifactValue, new QuantityDef.SacrificedManaValue()),
    ];

    // CR 208.3, 301.7b: ordinary noncreatures have no power or toughness. Vehicles can be creatures.
    internal static bool SourceHasBody(CardEntity? card) => card is null || LineText.IsA(card, "Creature")
        || LineText.IsA(card, "Vehicle") || CrewFamily.IsVehicle(card);

    internal static QuantityDef? Read(string words, CardEntity? card = null, int? targetSlot = null,
        bool triggeringPossessive = false) => words switch
    {
        ItsPower when targetSlot is int slot => new QuantityDef.TargetPower(slot),
        ItsPower when triggeringPossessive => TriggeringPower,
        ItsPower => SourceHasBody(card) ? QuantityDef.SourcePower.Its : null,
        ItsToughness => SourceHasBody(card) ? new QuantityDef.SourceToughness("its") : null,
        CreaturePower when targetSlot is int slot => new QuantityDef.TargetPower(slot) { SaysThatCreature = true },
        ItsManaValue when targetSlot is int slot => new QuantityDef.TargetPermanentManaValue(slot),
        _ => ReadNamed(words, card),
    };

    // CR 113.7a, 608.2h: the enclosing instruction must supply the object a pronoun names.
    internal static QuantityDef? ReadBound(Phrase phrase)
    {
        var words = phrase.Text;
        if (phrase.ReferencedTarget is int slot)
            return phrase.ReferencesSpellTarget
                ? words == SpellManaValue ? new QuantityDef.TargetSpellManaValue(slot) : null
                : words switch
            {
                "that artifact's mana value" when phrase.ReadsTokenBatchAmount =>
                    new QuantityDef.TargetPermanentManaValue(slot) { Noun = TargetNoun.Artifact },
                CreatureManaValue when phrase.ReadsTokenBatchAmount =>
                    new QuantityDef.TargetPermanentManaValue(slot) { Noun = TargetNoun.Creature },
                "that enchantment's mana value" when phrase.ReadsTokenBatchAmount =>
                    new QuantityDef.TargetPermanentManaValue(slot) { Noun = TargetNoun.Enchantment },
                BodySum => new QuantityDef.BodyArithmetic(new QuantityDef.TargetPower(slot),
                    new QuantityDef.TargetPower(slot) { Toughness = true }, Difference: false),
                ItsPower => new QuantityDef.TargetPower(slot),
                ItsToughness => new QuantityDef.TargetPower(slot) { Toughness = true },
                ItsManaValue => new QuantityDef.TargetPermanentManaValue(slot),
                PermanentManaValue => new QuantityDef.TargetPermanentManaValue(slot) { SaysThatPermanent = true },
                _ => null,
            };
        if (phrase.ReadsPaidCreature)
        {
            if (words == SacrificedCreatureManaValue) return new QuantityDef.SacrificedManaValue { Creature = true };
            if (words == SacrificedCreaturePower) return new QuantityDef.SacrificedPower();
            if (words == SacrificedCreatureToughness) return new QuantityDef.SacrificedToughness();
            if (words == ItsToughness && phrase.Referent == Referent.None)
                return new QuantityDef.SacrificedToughness(SaysIts: true);
        }
        if (phrase.Referent == Referent.TriggeringPermanent)
        {
            if (words == BodyDifference) return new QuantityDef.BodyArithmetic(new QuantityDef.TriggeringCreaturePower(),
                new QuantityDef.TriggeringCreatureToughness(SaysIts: true), Difference: true);
            if (words == ItsPower) return new QuantityDef.TriggeringCreaturePower(SaysIts: true);
            if (words == ItsToughness) return new QuantityDef.TriggeringCreatureToughness(SaysIts: true);
            if (words == CreatureManaValue && phrase is { AsStep: true, ReadsTokenBatchAmount: true })
                return new QuantityDef.TriggeringPermanentManaValue { SaysCreature = true };
            if (words is CreaturePower or CreatureToughness or PermanentManaValue) return ReadNamed(words, phrase.Card);
        }
        if (words == CastManaSpentWords && phrase.HasExactCast && phrase.AsStep && phrase.ReadsTokenBatchAmount)
            return new QuantityDef.TriggeringCastManaSpent();
        if (words == OwnCastManaSpentWords && phrase.HasExactCast && phrase.ReadsTokenBatchAmount)
            return new QuantityDef.TriggeringCastManaSpent { SaysCastIt = true };
        if (words == SpellManaValue && phrase.HasAnnouncedCastCharacteristics)
            return new QuantityDef.TriggeringSpellManaValue();
        if (words is ItsPower or ItsToughness)
            return phrase.Referent is Referent.Source or Referent.DepartedSource ? Read(words, phrase.Card) : null;
        return ReadNamed(words, phrase.Card) is (QuantityDef.SourcePower or QuantityDef.SourceToughness) and var source
            ? source : null;
    }

    private static QuantityDef? ReadNamed(string words, CardEntity? card)
    {
        foreach (var (printed, amount) in Named)
            if (printed == words) return amount;
        var suffix = words.EndsWith(PowerSuffix, StringComparison.Ordinal) ? PowerSuffix
            : words.EndsWith(ToughnessSuffix, StringComparison.Ordinal) ? ToughnessSuffix : null;
        if (suffix is null) return null;
        var source = words[..^suffix.Length];
        return !SourceHasBody(card) || !SelfReference.IsWholeReference(source, card) ? null
            : suffix == PowerSuffix ? new QuantityDef.SourcePower(source) : new QuantityDef.SourceToughness(source);
    }

    internal static string? Print(QuantityDef amount, bool triggeringPossessive = false) =>
        triggeringPossessive && amount is QuantityDef.TriggeringCreaturePower ? ItsPower
            : amount.PrintedObjectAmount ?? PrintNamed(amount);

    private static string? PrintNamed(QuantityDef amount)
    {
        foreach (var (printed, candidate) in Named)
            if (amount == candidate) return printed;
        return null;
    }
}
