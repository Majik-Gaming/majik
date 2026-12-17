using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A paragraph of an instant or sorcery with one face that is one search of its controller's library for one land
/// (CR 701.23, 701.24): "Search your library for a … card, put it …, then shuffle." The search, the move and the one
/// shuffle happen as the spell resolves (CR 608.2c, <see cref="EffectDef.SearchForLands"/>); "you" is whoever controls
/// the spell (CR 109.5), so a copy searches its own controller's library (CR 707.10). The sentence is read by
/// <see cref="LandSearchEffectFamily"/>, as an activated line's is.
/// </summary>
/// <remarks>The citation is "partition;quality;word", with "|" between land types, since a record's proofs are separated
/// by commas. The paragraph is read whatever the card's other paragraphs say: they have proofs of their own, and a card is
/// proved only when every paragraph is. A paragraph with a second sentence, a search for more than one card and a card
/// with several faces (CR 712, 715) are not read.</remarks>
public sealed class LandSearchSpellFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "land-search-spell";

    public const string Battlefield = "battlefield";
    public const string Tapped = "tapped";
    public const string Hand = "hand";

    public LandSearchSpellFamily() : base(FamilyName, "CR 109.5", "CR 113.3a", "CR 608.2c", "CR 701.23", "CR 701.24a",
        "CR 707.10") => Info = Info with
    {
        Item = "Majik-Gaming/majik#6517",
        Form = ProofForm.Scenarios,
        Partitions = [Battlefield, Tapped, Hand],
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

    private static SpellDef SpellFor(EffectDef.SearchForLands search) => new(Seq<TargetSpec>.Empty, search);

    private static string Render(EffectDef.SearchForLands search)
    {
        var sentence = Grammar.Engine.Start().Render<EffectDef>(NodeKind.Effect, search);
        return $"{char.ToUpperInvariant(sentence[0])}{sentence[1..]}.";
    }

    // The citation of a search, or null when it is not one land, found by one sentence.
    private static string? ParametersOf(EffectDef.SearchForLands search)
    {
        if (search is not { Count: 1, UpTo: false, ShareALandType: false, UntapFoundIf: null }
            || LandSearchSource.Quality(search.Finds) is not { } quality) return null;
        var partition = search.To switch
        {
            FoundLandsGo.OntoTheBattlefield => Battlefield,
            FoundLandsGo.OntoTheBattlefieldTapped => Tapped,
            FoundLandsGo.IntoYourHand => Hand,
            _ => null,
        };
        return partition is null ? null : $"{partition};{quality};{LandSearchSource.Word(search)}";
    }

    /// <summary>The search a citation's parameters stand for, or null when they are not ones the family reads.</summary>
    private static EffectDef.SearchForLands? SearchOf(string parameters)
    {
        var parts = parameters.Split(';');
        if (parts.Length != 3 || parts[2] is not (LandSearchSource.It or LandSearchSource.ThatCard)) return null;
        FoundLandsGo? to = parts[0] switch
        {
            Battlefield => FoundLandsGo.OntoTheBattlefield,
            Tapped => FoundLandsGo.OntoTheBattlefieldTapped,
            Hand => FoundLandsGo.IntoYourHand,
            _ => null,
        };
        return to is not null && LandSearchSource.FilterOf(parts[1]) is { } finds
            ? new EffectDef.SearchForLands(finds, to.Value) { SaysCard = parts[2] == LandSearchSource.ThatCard }
            : null;
    }
}
