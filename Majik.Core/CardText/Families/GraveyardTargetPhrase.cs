using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>One target in your graveyard, a creature card of the named type or an Ugin planeswalker card
/// (CR 109.5, 115.1c, 205.3j, 205.3m). Both alternatives belong to the same slot and the same graveyard.</summary>
internal static class GraveyardTargetPhrase
{
    private const string Prefix = "target ";
    private const string Suffix = " creature card or Ugin planeswalker card from your graveyard";

    internal static TargetSpec? Read(string phrase) =>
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

    internal static string? Print(TargetSpec spec) => SubtypeOf(spec) is { } subtype ? $"{Prefix}{subtype}{Suffix}" : null;

    internal static TargetSpec Describe(TargetSpec spec) => spec with
    {
        Description = Print(spec) ?? throw new InvalidOperationException("Expected an owned-graveyard target with two typed alternatives."),
    };
}
