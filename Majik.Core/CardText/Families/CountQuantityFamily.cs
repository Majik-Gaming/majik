using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A whole number an instruction fixes as it resolves: the "2" of "deals 2 damage" and the "3" of "you gain 3 life"
/// (CR 608.2h). One to ninety-nine, in digits without a sign and without a leading zero; a power and toughness change is
/// <see cref="SignedQuantityFamily"/>'s. The node is <see cref="QuantityDef.Fixed"/>, which is what an effect's amount slot
/// holds. An amount counted as the instruction resolves (CR 608.2h) is read here too, its noun by <see cref="CountNoun"/>:
/// "the number of [nouns]" is <see cref="QuantityDef.InView"/>, and "2 for each [noun]" is that of one noun
/// <see cref="QuantityDef.Scaled"/> by 2, also by 1. An effect's sentence is split into these words by
/// <see cref="CountedSentence"/>.
/// </summary>
public sealed partial class CountQuantityFamily : INodeFamily<QuantityDef>
{
    /// <summary>The largest number read.</summary>
    public const int Largest = 99;

    private const string Number = "the number of ";
    private const string ForEach = " for each ";
    private const string Plus = " plus ";

    internal const string GreatestControlledCommanderWords = "the greatest mana value among commanders you control";

    // CR 903.3d. The designation stays with the card, and the selector uses the current battlefield and controller.
    internal static readonly QuantityDef ControlledCommanderMaximum = new QuantityDef.InView(
        Quantity.GreatestManaValue(Selector.Permanents(new ObjectFilter.IsCommander() & ObjectFilter.YouControl)));
    // CR 508.6: a count of the turn's history, not of objects, so it is its own quantity and no CountNoun.
    private static readonly QuantityDef.OpponentsAttackedThisTurn Attacked = new();

    private static readonly QuantityDef.PartySize Party = new();
    private static readonly QuantityDef.Opponents Opponents = new();
    private static readonly QuantityDef.CastManaSpent.Colors CastColors = new();

    private static readonly QuantityDef.TurnCount[] CountedTurnFacts =
    [
        new(QuantityDef.TurnFact.CreatureDeaths),
        new(QuantityDef.TurnFact.Attackers),
        new(QuantityDef.TurnFact.YourAttackers),
        new(QuantityDef.TurnFact.CardsDrawn),
        new(QuantityDef.TurnFact.CardsDiscarded),
        new(QuantityDef.TurnFact.InstantOrSorcerySpellsCast),
        new(QuantityDef.TurnFact.ArtifactsPutIntoGraveyards),
    ];

    [GeneratedRegex(@"^[1-9][0-9]?$")]
    private static partial Regex Printed();

    public string Id => "quantity.count";

    public NodeKind Kind => NodeKind.Quantity;

    public Type NodeType => typeof(QuantityDef);

    // Played by the lines that hold it: the triggered line's games say what an amount does, not a game of this family alone.
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 107.1", "CR 608.2h"],
        Item = "Majik-Gaming/majik#6546",
        Form = ProofForm.PerCardGames,
    };

    public QuantityDef? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (Printing(text) is { } number) return number;
        if (text == "that much")
            return QuantityDef.TriggeringEventAmount.DamageOf(phrase.EventAmount)
                ?? (phrase.EventAmount == TriggerAmountKind.LifeGain
                    ? new QuantityDef.TriggeringEventAmount(phrase.EventAmount) : null);
        if (text == GreatestControlledCommanderWords) return ControlledCommanderMaximum;
        if (QuantityDef.CreaturesBlockingIt.Read(text, phrase.Referent) is { } blocking) return blocking;
        if (phrase.ReadsTokenBatchAmount && text == CountNoun.LifeTotalWords) return new QuantityDef.InView(Quantity.YourLife);
        if (phrase.ReadsTokenBatchAmount && text == QuantityDef.LifeGainedThisTurn.Words)
            return new QuantityDef.LifeGainedThisTurn();
        if (SharedQuantityWords.Read(text) is { } shared) return shared;
        if (text.StartsWith(Number, StringComparison.Ordinal))
        {
            var noun = text[Number.Length..];
            if (phrase.ReadsTokenBatchAmount && TokenCount(noun, plural: true) is { } count) return count;
            return Counted(noun, plural: true, card: phrase.Card);
        }
        var plus = text.IndexOf(CountNoun.PlusTheNumberOf, StringComparison.Ordinal);
        if (plus > 0)
        {
            var digits = Printing(text.AsSpan(0, plus));
            var offset = digits?.Value ?? LineText.NumberOf(text[..plus]);
            if (offset > 0 && (digits is not null || text.Contains(NamedQualityWords.NameMarker, StringComparison.Ordinal))
                && Counted(text[(plus + CountNoun.PlusTheNumberOf.Length)..], plural: true, card: phrase.Card)
                is QuantityDef.InView { Expression: Quantity.CountOf { Selector: ZoneSelector { Zone: Zones.ZoneType.Graveyard } } count })
                return new QuantityDef.InView(Quantity.Of(offset) + count) { SpellsOutOffset = digits is null };
        }
        var at = text.IndexOf(ForEach, StringComparison.Ordinal);
        return at > 0 && Printing(text.AsSpan(0, at)) is { } each
            && CountedEach(text[(at + ForEach.Length)..], phrase) is { } counted
            ? new QuantityDef.Scaled(counted, each.Value)
            : null;
    }

    private static QuantityDef? CountedEach(string noun, Phrase phrase) =>
        phrase.ReadsTokenSpellPayment && noun == CastColors.CountedNoun(plural: false)
            ? CastColors
            : phrase.ReadsTokenBatchAmount && noun == QuantityDef.CommanderCastCount.Words
                ? new QuantityDef.CommanderCastCount()
            : phrase is { ReadsTokenBatchAmount: true, HasNamedPlayer: true } && noun == NamedPlayerCountWords.ArtifactTheyControl
                ? NamedPlayerCountWords.ReadArtifactTheyControl()
            : phrase.ReadsTokenBatchAmount && (QuantityDef.DevotionCount.ReadSymbols(noun) ?? TokenCount(noun, plural: false)) is { } tokenCount
                ? tokenCount
            : Counted(noun, plural: false, card: phrase.Card);

    private static QuantityDef? TokenCount(string noun, bool plural) => CountNoun.ReadTokenCount(noun, plural) is { } count
        ? new QuantityDef.InView(count) { PrintsAndOr = noun.Contains(" and/or ", StringComparison.Ordinal) }
        : null;

    internal static QuantityDef.Fixed? Printing(ReadOnlySpan<char> text) =>
        Printed().IsMatch(text) ? new QuantityDef.Fixed(int.Parse(text, CultureInfo.InvariantCulture)) : null;

    internal static QuantityDef? Counted(string noun, bool plural, Majik.Core.CardData.CardEntity? card = null)
    {
        if (noun == Attacked.CountedNoun(plural)) return Attacked;
        if (noun == Opponents.CountedNoun(plural)) return Opponents;
        foreach (var turn in CountedTurnFacts)
            if (turn.CountedNoun(plural) == noun) return turn;
        // "[Caves you control] plus the number of [Cave cards in your graveyard]": two counts, added (CR 608.2h).
        if (noun.Contains(NamedQualityWords.NameMarker, StringComparison.Ordinal)
            && CountNoun.Read(noun, plural, asItResolves: true, card: card) is { } named) return new QuantityDef.InView(named);
        var plus = plural ? noun.IndexOf(CountNoun.PlusTheNumberOf, StringComparison.Ordinal) : -1;
        if (plus > 0)
            return CountNoun.Read(noun[..plus], plural, asItResolves: true, card: card) is Quantity.CountOf first
                && CountNoun.Read(noun[(plus + CountNoun.PlusTheNumberOf.Length)..], plural, asItResolves: true, card: card)
                    is Quantity.CountOf second
                ? new QuantityDef.InView(new Quantity.Sum(first, second)) : null;
        var counted = CountNoun.Read(noun, plural, asItResolves: true, card: card);
        return counted == Quantity.YourParty ? Party : counted is not null ? new QuantityDef.InView(counted) : null;
    }

    /// <summary>Whether <paramref name="amount"/> is a counted one this family writes.</summary>
    internal static bool IsCounted(QuantityDef amount) => CountedWords(amount) is not null;

    internal static string? CountedWords(QuantityDef amount)
    {
        if (amount == ControlledCommanderMaximum) return GreatestControlledCommanderWords;
        if (amount.CountValueWords is { } shared) return shared;
        var (counted, each) = amount is QuantityDef.Scaled scaled ? (scaled.Inner, (int?)scaled.Multiplier) : (amount, null);
        if (each is < 1 or > Largest) return null;
        if (counted.CountedNoun(plural: each is null) is not { } noun) return null;
        return each is { } times ? times.ToString(CultureInfo.InvariantCulture) + ForEach + noun : Number + noun;
    }

    internal static string? PrintOffset(Quantity expression, bool spellsOutOffset) =>
        expression is Quantity.Sum(Quantity.Constant { Value: > 0 } offset,
            Quantity.CountOf { Selector: ZoneSelector { Zone: Zones.ZoneType.Graveyard } } count)
        && CountNoun.Print(count, plural: true, asItResolves: true) is { } noun
        && (!spellsOutOffset || noun.Contains(NamedQualityWords.NameMarker, StringComparison.Ordinal))
        && (spellsOutOffset ? LineText.NumberWord(offset.Value) : DefinitionLiterals.Number(offset.Value)) is { } number
            ? number + Plus + Number + noun : null;

    public string Render(QuantityDef node, IRenderer renderer) =>
        node is QuantityDef.Fixed { Value: >= 1 and <= Largest } count
            ? count.Value.ToString(CultureInfo.InvariantCulture)
            : node is QuantityDef.TriggeringCombatDamage || node is QuantityDef.TriggeringEventAmount
                { Kind: not TriggerAmountKind.Discard } ? "that much"
            : CountedWords(node) ?? throw new InvalidOperationException($"{Id} does not write {node}.");
}
