using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A paragraph of an instant or sorcery with one face that is one search of its controller's library for one land or for
/// several (CR 701.23, 701.24): "Search your library for a … card, put it …, then shuffle." The search, the move and the one
/// shuffle happen as the spell resolves (CR 608.2c, <see cref="EffectDef.SearchForLands"/>); "you" is whoever controls
/// the spell (CR 109.5), so a copy searches its own controller's library (CR 707.10). The sentence is read by
/// <see cref="LandSearchEffectFamily"/>, as an activated line's is.
/// </summary>
/// <remarks>The citation is "partition;quality;word" (<see cref="LandSearchSource.Sought"/>), with "|" between land
/// types, since a record's proofs are separated by commas. The paragraph is read whatever the card's other paragraphs say:
/// they have proofs of their own, and a card is proved only when every paragraph is. A paragraph with a second sentence
/// and a card with several faces (CR 712, 716) are not read.</remarks>
public sealed class LandSearchSpellFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "land-search-spell";

    public const string Battlefield = "battlefield";
    public const string Tapped = "tapped";
    public const string Hand = "hand";
    public const string Split = "split";
    public const string Top = "top";

    public LandSearchSpellFamily() : base(FamilyName, "CR 109.5", "CR 113.3a", "CR 608.2c", "CR 701.23", "CR 701.23b",
        "CR 701.24a", "CR 707.10") => Info = Info with
    {
        Item = "Majik-Gaming/majik#6517",
        Form = ProofForm.Scenarios,
        Partitions = [Battlefield, Tapped, Hand, Split, Top],
    };

    public static string PartitionOf(LineReading reading) => reading.Parameters.Split(';')[0];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        // Every other line is rejected on an ordinal prefix, before the grammar runs.
        if (card is null || !text.StartsWith("Search your library for ", StringComparison.Ordinal) || !text.EndsWith('.')
            || card.Faces.Count != 0 || !LineText.HasOneFace(card) || !(LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")))
            return null;
        return Grammar.Engine.Start(card).Read<EffectDef>(NodeKind.Effect, new Phrase(text[..^1], card))
                is EffectDef.SearchForLands search
            && ParametersOf(search) is { } parameters && Render(search) == text && SearchOf(parameters) == search
                ? new LineReading(Name, parameters)
                : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: null, Rest: null } && SearchOf(reading.Parameters) is { } search ? Render(search) : null;

    public override SpellDef? DefineSpell(LineReading reading) =>
        reading.Family == Name && reading is { Self: null, Rest: null } && SearchOf(reading.Parameters) is { } search
            ? SpellFor(search)
            : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName) =>
        spell is { Effect: EffectDef.SearchForLands search } && ParametersOf(search) is { } parameters
        && SearchOf(parameters) == search && spell == SpellFor(search) && LandSearchSource.Effect(search) is { } effect
            ? AbilitySourceCall.Needing($"Spell(static _ => {{ }}, {effect})", "Majik.Core.Cards.Types", "Majik.Core.Targeting")
            : null;

    internal static bool Owns(EffectDef.SearchForLands search) =>
        ParametersOf(search) is { } parameters && SearchOf(parameters) == search;

    private static SpellDef SpellFor(EffectDef.SearchForLands search) => new(Seq<TargetSpec>.Empty, search);

    private static string Render(EffectDef.SearchForLands search)
    {
        var sentence = Grammar.Engine.Start().Render<EffectDef>(NodeKind.Effect, search);
        return $"{char.ToUpperInvariant(sentence[0])}{sentence[1..]}.";
    }

    // The citation of a search, or null when it is not one sentence's.
    private static string? ParametersOf(EffectDef.SearchForLands search)
    {
        if (search.UntapFoundIf is not null || LandSearchSource.Sought(search) is not { } sought) return null;
        var partition = search.To switch
        {
            FoundLandsGo.OntoTheBattlefield => Battlefield,
            FoundLandsGo.OntoTheBattlefieldTapped => Tapped,
            FoundLandsGo.IntoYourHand => Hand,
            FoundLandsGo.TappedBattlefieldThenHand => Split,
            FoundLandsGo.TopAfterShuffle => Top,
            _ => null,
        };
        return partition switch
        {
            null => null,
            Top => $"{Top};{sought};{TopWording(search)}",
            _ => $"{partition};{sought}",
        };
    }

    private static string TopWording(EffectDef.SearchForLands search) => (search.Reveal, search.TheCardOnTop) switch
    {
        (false, false) => "private that card",
        (false, true) => "private the card",
        (_, true) => "the card",
        _ => "that card",
    };

    /// <summary>The search a citation's parameters stand for, or null when they are not ones the family reads.</summary>
    private static EffectDef.SearchForLands? SearchOf(string parameters)
    {
        var parts = parameters.Split(';');
        FoundLandsGo? to = parts[0] switch
        {
            Battlefield => FoundLandsGo.OntoTheBattlefield,
            Tapped => FoundLandsGo.OntoTheBattlefieldTapped,
            Hand => FoundLandsGo.IntoYourHand,
            Split => FoundLandsGo.TappedBattlefieldThenHand,
            Top => FoundLandsGo.TopAfterShuffle,
            _ => null,
        };
        if (to is null) return null;
        var end = to == FoundLandsGo.TopAfterShuffle ? parts.Length - 1 : parts.Length;
        if (end < 1 || LandSearchSource.SearchOf(to.Value, parts.AsSpan(1, end - 1)) is not { } search) return null;
        if (to == FoundLandsGo.TopAfterShuffle)
        {
            var wording = parts[^1];
            search = search with
            {
                Reveal = wording.StartsWith("private ", StringComparison.Ordinal) ? false : null,
                TheCardOnTop = wording.EndsWith("the card", StringComparison.Ordinal),
            };
            if (TopWording(search) != wording) return null;
        }
        return LandSearchEffectFamily.Print(search) is not null ? search : null;
    }
}
