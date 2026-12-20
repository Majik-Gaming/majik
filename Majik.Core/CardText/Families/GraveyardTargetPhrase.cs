using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>Typed targets in your graveyard: a named creature subtype or Ugin planeswalker,
/// or up to one permanent card (CR 109.5, 110.4a, 115.1c, 115.6).</summary>
internal static class GraveyardTargetPhrase
{
    private const string Prefix = "target ";
    private const string Suffix = " creature card or Ugin planeswalker card from your graveyard";
    private const string UpToOnePermanentText = "up to one target permanent card from your graveyard";
    private static readonly TargetRules NoRules = new();
    private static readonly Selector PermanentCards = Selector.CardsIn(ZoneType.Graveyard,
        ObjectFilter.OwnedByYou & PermanentTypes());

    internal static TargetSpec UpToOnePermanent { get; } = Describe(new(PermanentCards, 0, 1, NoRules));

    private static ObjectFilter PermanentTypes()
    {
        var types = CurrentTypes.PermanentCardTypes;
        var filter = ObjectFilter.Is(types[0]);
        foreach (var type in types[1..]) filter |= ObjectFilter.Is(type);
        return filter;
    }

    internal static TargetSpec? Read(string phrase) => phrase == UpToOnePermanentText ? UpToOnePermanent :
        phrase.Length > Prefix.Length + Suffix.Length && phrase.StartsWith(Prefix, StringComparison.Ordinal)
            && phrase.EndsWith(Suffix, StringComparison.Ordinal)
            && ReadCreatureSubtype(phrase[Prefix.Length..^Suffix.Length]) is { } subtype ? Of(subtype) : null;

    internal static CardSubtype? ReadCreatureSubtype(string word) =>
        Enum.TryParse<CardSubtype>(word, out var subtype) && subtype.ToString() == word && CreatureTypes.IsCreatureType(subtype)
            ? subtype : null;

    internal static TargetSpec Of(CardSubtype subtype) => Describe(new TargetSpec(Selector.CardsIn(ZoneType.Graveyard,
        ObjectFilter.OwnedByYou & ((ObjectFilter.Is(subtype) & ObjectFilter.Is(CardType.Creature))
            | (ObjectFilter.Is(CardSubtype.Ugin) & ObjectFilter.Is(CardType.Planeswalker)))), 1, 1, new TargetRules()));

    internal static CardSubtype? SubtypeOf(TargetSpec spec) => spec is
    {
        Min: 1, Max: 1, Rules: { NotItsSource: false, DistinctFromRequest: null, ControlledByRequest: null },
        Filter: ZoneSelector
        {
            Zone: ZoneType.Graveyard,
            Filter: ObjectFilter.And
            {
                A: ObjectFilter.OwnedByTheController,
                B: ObjectFilter.Or
                {
                    A: ObjectFilter.And { A: ObjectFilter.HasCardSubtype(var subtype), B: ObjectFilter.HasCardType(CardType.Creature) },
                    B: ObjectFilter.And { A: ObjectFilter.HasCardSubtype(CardSubtype.Ugin), B: ObjectFilter.HasCardType(CardType.Planeswalker) },
                },
            },
        },
    } && CreatureTypes.IsCreatureType(subtype) ? subtype : null;

    internal static string? Print(TargetSpec spec) =>
        spec is { Min: 0, Max: 1 } && spec.Rules == NoRules && spec.Filter == PermanentCards
            ? UpToOnePermanentText
            : SubtypeOf(spec) is { } subtype ? $"{Prefix}{subtype}{Suffix}" : null;

    internal static TargetSpec Describe(TargetSpec spec) => spec with
    {
        Description = Print(spec) ?? throw new InvalidOperationException("Expected a supported owned-graveyard target."),
    };
}
