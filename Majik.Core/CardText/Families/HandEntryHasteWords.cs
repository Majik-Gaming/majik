using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>The haste sentence names the object that actually entered. It is independent of how the entry is carried out
/// (CR 400.7, 611.2a, 611.2c, 702.10).</summary>
internal static class HandEntryHasteWords
{
    private const string UntilEnd = " until end of turn";

    internal static bool IsSupported(EffectDef.MayPutFromHand node) =>
        node is { MaximumCount: null, EntersTappedAndAttacking: false, StampsEntry: false }
        && (node.HasteDuration == DurationDef.Indefinite || node.HasteDuration == DurationDef.UntilEndOfTurn);

    private static string? Sentence(CostSpellFilter what) => Guarantees(what, CardType.Creature)
        ? "That creature gains haste"
        : Guarantees(what, CardType.Artifact) ? "That artifact gains haste" : null;

    internal static bool Guarantees(CostSpellFilter what, CardType type) => what switch
    {
        CostSpellFilter.Type card => card.Value == type,
        CostSpellFilter.CreatureTotalPowerToughnessAtMost => type == CardType.Creature,
        CostSpellFilter.Both both => Guarantees(both.Left, type) || Guarantees(both.Right, type),
        CostSpellFilter.Either either => Guarantees(either.Left, type) && Guarantees(either.Right, type),
        _ => false,
    };

    internal static EffectDef.MayPutFromHand? Read(EffectDef.MayPutFromHand node, string rider)
    {
        if (Sentence(node.What) is not { } sentence || !rider.StartsWith(sentence, StringComparison.Ordinal)) return null;
        var duration = rider.AsSpan(sentence.Length) switch
        {
            "" => DurationDef.Indefinite,
            UntilEnd => DurationDef.UntilEndOfTurn,
            _ => null,
        };
        var qualified = node with { HasteDuration = duration };
        return IsSupported(qualified) ? qualified : null;
    }

    internal static string? Print(EffectDef.MayPutFromHand node) =>
        IsSupported(node) && node.AdditionalCounters.Count == 0 && Sentence(node.What) is { } sentence
            ? ". " + sentence + (node.HasteDuration == DurationDef.UntilEndOfTurn ? UntilEnd : "")
            : null;
}
