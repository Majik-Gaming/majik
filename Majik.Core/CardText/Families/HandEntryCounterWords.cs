using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The sentences that qualify one optional hand entry with conditional additional counters.</summary>
internal static class HandEntryCounterWords
{
    private const string CreatureAndSpacecraft = "It enters with X additional +1/+1 counters on it if it's a creature"
        + " and X additional charge counters on it if it's a Spacecraft, where X is the number of differently named lands you control";
    private const string ManaCost = "If its mana cost contains {X}, it enters with a number of +1/+1 counters on it"
        + " equal to the number of lands you control";

    private static readonly QuantityDef DistinctLands = LandCount("differently named lands you control");
    private static readonly QuantityDef Lands = LandCount("lands you control");

    private static QuantityDef LandCount(string noun) => new QuantityDef.InView(CountNoun.Read(noun, plural: true, asItResolves: true)
        ?? throw new InvalidOperationException($"No count for {noun}."));

    private static readonly Seq<EntryCounterDef> BothKinds = Seq.Of(
        new EntryCounterDef(CounterType.PlusOnePlusOne, DistinctLands, Type: CardType.Creature),
        new EntryCounterDef(CounterType.Charge, DistinctLands, Subtype: CardSubtype.Spacecraft));

    private static readonly Seq<EntryCounterDef> ForX = Seq.Of(
        new EntryCounterDef(CounterType.PlusOnePlusOne, Lands, ManaCostContainsX: true));

    private static bool IsSingle(EffectDef.MayPutFromHand node) => node is
    {
        EntersTapped: false, EntersTappedAndAttacking: false, StampsEntry: false,
        MaximumCount: null, MaximumManaValue: null, HasteDuration: null,
    };

    private static bool OffersEither(CostSpellFilter what) => what is CostSpellFilter.Either
    {
        Left: CostSpellFilter.Type { Value: CardType.Creature },
        Right: CostSpellFilter.Subtype { Value: CardSubtype.Spacecraft },
        UsesAnd: false,
    };

    private static bool OffersCreature(CostSpellFilter what) => what is CostSpellFilter.Type { Value: CardType.Creature };

    internal static Seq<EntryCounterDef> Read(EffectDef.MayPutFromHand node, string words) =>
        !IsSingle(node) ? default
        : words == CreatureAndSpacecraft && OffersEither(node.What) ? BothKinds
        : words == ManaCost && OffersCreature(node.What) ? ForX
        : default;

    internal static bool IsActivatedEntry(EffectDef.MayPutFromHand node) =>
        IsSingle(node) && node.AdditionalCounters == BothKinds && OffersEither(node.What);

    internal static bool IsChapterEntry(EffectDef.MayPutFromHand node) =>
        IsSingle(node) && node.AdditionalCounters == ForX && OffersCreature(node.What);

    internal static string? Print(EffectDef.MayPutFromHand node) =>
        IsActivatedEntry(node) ? ". " + CreatureAndSpacecraft
        : IsChapterEntry(node) ? ". " + ManaCost
        : null;
}
