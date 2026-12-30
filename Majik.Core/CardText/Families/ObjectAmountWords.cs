using System.Collections.Immutable;
using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The printed projection of one object, for a value read once at resolution (CR 208.3, 608.2h).
/// The enclosing instruction supplies the antecedent for a possessive and checks availability in its frame.</summary>
internal static class ObjectAmountWords
{
    internal const string ItsPower = "its power";
    internal const string PowerSuffix = "'s power";
    private const string ItsToughness = "its toughness";
    private const string ToughnessSuffix = "'s toughness";
    private const string ItsManaValue = "its mana value";
    private const string CreaturePower = "that creature's power";
    private const string CreatureToughness = "that creature's toughness";
    private const string PermanentManaValue = "that permanent's mana value";
    private const string SpellManaValue = "that spell's mana value";
    private const string ManaSpent = "the amount of mana spent to cast that spell";
    private const string SacrificedArtifactValue = "the sacrificed artifact's mana value";
    internal const string SacrificedCreaturePower = "the sacrificed creature's power";

    private static readonly QuantityDef.TriggeringCreaturePower TriggeringPower = new();

    private static readonly ImmutableArray<(string Words, QuantityDef Amount)> Named =
    [
        (CreaturePower, TriggeringPower),
        (CreatureToughness, new QuantityDef.TriggeringCreatureToughness()),
        (PermanentManaValue, new QuantityDef.TriggeringPermanentManaValue()),
        (SpellManaValue, new QuantityDef.TriggeringSpellManaValue()),
        (ManaSpent, new QuantityDef.TriggeringCastManaSpent()),
        (SacrificedCreaturePower, new QuantityDef.SacrificedPower()),
        (SacrificedArtifactValue, new QuantityDef.SacrificedManaValue()),
    ];

    internal static QuantityDef? Read(string words, CardEntity? card = null, int? targetSlot = null,
        bool triggeringPossessive = false) => words switch
    {
        ItsPower when targetSlot is int slot => new QuantityDef.TargetPower(slot),
        ItsPower when triggeringPossessive => TriggeringPower,
        ItsPower => QuantityDef.SourcePower.Its,
        ItsToughness => new QuantityDef.SourceToughness("its"),
        CreaturePower when targetSlot is int slot => new QuantityDef.TargetPower(slot) { SaysThatCreature = true },
        ItsManaValue when targetSlot is int slot => new QuantityDef.TargetPermanentManaValue(slot),
        _ => ReadNamed(words, card),
    };

    private static QuantityDef? ReadNamed(string words, CardEntity? card)
    {
        foreach (var (printed, amount) in Named)
            if (printed == words) return amount;
        var suffix = words.EndsWith(PowerSuffix, StringComparison.Ordinal) ? PowerSuffix
            : words.EndsWith(ToughnessSuffix, StringComparison.Ordinal) ? ToughnessSuffix : null;
        if (suffix is null) return null;
        var source = words[..^suffix.Length];
        return !SelfReference.IsWholeReference(source, card) ? null
            : suffix == PowerSuffix ? new QuantityDef.SourcePower(source) : new QuantityDef.SourceToughness(source);
    }

    internal static TriggerOffer Needs(QuantityDef amount) => amount switch
    {
        QuantityDef.SourcePower or QuantityDef.SourceToughness => TriggerOffer.Source,
        QuantityDef.TriggeringCreaturePower or QuantityDef.TriggeringCreatureToughness => TriggerOffer.BattlefieldCreature,
        QuantityDef.TriggeringPermanentManaValue => TriggerOffer.WatchedEntryOrAttack,
        _ => amount.EventAmountOffer,
    };

    internal static string? Print(QuantityDef amount, bool triggeringPossessive = false) => amount switch
    {
        QuantityDef.SourcePower { PrintedReference: "its" } => ItsPower,
        QuantityDef.SourcePower source => source.PrintedReference + PowerSuffix,
        QuantityDef.SourceToughness { PrintedReference: "its" } => ItsToughness,
        QuantityDef.SourceToughness source => source.PrintedReference + ToughnessSuffix,
        QuantityDef.TargetPower { SaysThatCreature: true } => CreaturePower,
        QuantityDef.TargetPower => ItsPower,
        QuantityDef.TargetPermanentManaValue => ItsManaValue,
        QuantityDef.TriggeringCreaturePower when triggeringPossessive => ItsPower,
        _ => PrintNamed(amount),
    };

    private static string? PrintNamed(QuantityDef amount)
    {
        foreach (var (printed, candidate) in Named)
            if (amount == candidate) return printed;
        return null;
    }
}
