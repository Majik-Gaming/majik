using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Layers;
using static Majik.Core.Definitions.ConditionDef;

namespace Majik.Core.CardText.Families;

/// <summary>Existence and numerical bounds on the same nouns used by counted amounts (CR 109.5, 207.2c).</summary>
public sealed class GraveyardCountConditionFamily : INodeFamily<GraveyardCount>
{
    private const string OrMore = " or more ";
    private const string CardSuffix = " cards";
    private const string OpponentHas = "An opponent has ";
    private const string TheirGraveyard = "their graveyard";
    private const string YourGraveyard = "your graveyard";

    public string Id => "condition.graveyard-count";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(GraveyardCount);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 108.2b", "CR 109.5", "CR 603.4", "CR 611.3a"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360480487",
        Form = ProofForm.PerCardGames,
    };

    public GraveyardCount? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.EndsWith(" graveyard", StringComparison.Ordinal)
            && !text.EndsWith(" graveyards", StringComparison.Ordinal)) return null;

        if (text.StartsWith("There are ", StringComparison.Ordinal)) return ReadPlural(text[10..], GraveyardWording.There);
        if (text.StartsWith("There is ", StringComparison.Ordinal)) return ReadSingular(text[9..], GraveyardWording.There);
        if (text.StartsWith("There's ", StringComparison.Ordinal)) return ReadSingular(text[8..], GraveyardWording.Contracted);
        if (text.StartsWith("You have ", StringComparison.Ordinal))
            return ReadHave(text[9..], GraveyardWording.YouHave);
        if (text.StartsWith(OpponentHas, StringComparison.Ordinal) && text.EndsWith(" in " + TheirGraveyard, StringComparison.Ordinal))
            return ReadHave(text[OpponentHas.Length..^TheirGraveyard.Length] + YourGraveyard, GraveyardWording.AnOpponentHas);

        // CR 109.5: "an artifact card is in your graveyard" asks the same count as "there is an artifact card …".
        var singular = text.IndexOf(" is in ", StringComparison.Ordinal);
        if (singular > 0)
            return ReadSingular(char.ToLowerInvariant(text[0]) + text[1..singular] + text[(singular + 3)..],
                GraveyardWording.CardsFirst);
        var plural = text.IndexOf(" are in ", StringComparison.Ordinal);
        return plural > 0
            ? ReadPlural(char.ToLowerInvariant(text[0]) + text[1..plural] + text[(plural + 4)..], GraveyardWording.CardsFirst)
            : null;
    }

    private static GraveyardCount? ReadHave(string words, GraveyardWording wording) =>
        ReadSingular(words, wording) ?? ReadPlural(words, wording);

    private static GraveyardCount? ReadSingular(string words, GraveyardWording wording)
    {
        var at = words.IndexOf(' ', StringComparison.Ordinal);
        if (at < 0) return null;
        var noun = words[(at + 1)..];
        return words[..at] == SliceInfo.Article(noun) && ReadNoun(noun, plural: false) is { } quantity
            ? new(quantity, CountComparison.ACard, 1, wording, UsesAndOr(noun)) : null;
    }

    private static GraveyardCount? ReadPlural(string words, GraveyardWording wording)
    {
        if (words.StartsWith("no ", StringComparison.Ordinal) && ReadNoun(words[3..], plural: true) is { } empty)
            return new(empty, CountComparison.None, 0, wording, UsesAndOr(words));

        var split = words.IndexOf(OrMore, StringComparison.Ordinal);
        if (split < 0) return null;
        var number = words[..split];
        var atLeast = number == "one" ? 1 : CardCount.Read(number + CardSuffix, extended: true);
        var noun = words[(split + OrMore.Length)..];
        const string total = " total in all graveyards";
        var addsTotal = noun.EndsWith(total, StringComparison.Ordinal);
        if (addsTotal) noun = noun[..^total.Length] + " in all graveyards";
        return atLeast is { } n && ReadNoun(noun, plural: true) is { } quantity
            ? new(quantity, CountComparison.AtLeast, n, wording, UsesAndOr(noun), Total: addsTotal) : null;
    }

    private static bool UsesAndOr(string words) => words.Contains(" and/or ", StringComparison.Ordinal);

    private static Quantity? ReadNoun(string words, bool plural) =>
        CountNoun.Read(words, plural, andOr: UsesAndOr(words)) is { } count && GraveyardCount.CardsOf(count) is not null
            ? count : null;

    public string Render(GraveyardCount node, IRenderer renderer)
    {
        var singular = node.Comparison == CountComparison.ACard;
        var noun = CountNoun.Print(node.Measure, !singular, andOr: node.AndOr)
            ?? throw new ArgumentException("A graveyard count needs a printed graveyard noun.", nameof(node));
        if (node.Total) noun = noun.Replace(" in all graveyards", " total in all graveyards", StringComparison.Ordinal);
        var subject = node.Wording switch
        {
            GraveyardWording.YouHave => "You have ",
            GraveyardWording.Contracted => "There's ",
            _ => singular ? "There is " : "There are ",
        };
        var counted = node.Comparison switch
        {
            CountComparison.ACard => SliceInfo.Article(noun) + " " + noun,
            CountComparison.None => "no " + noun,
            CountComparison.AtLeast => Number(node.Count) + OrMore + noun,
            _ => throw new ArgumentException("This graveyard comparison has no printed form.", nameof(node)),
        };
        if (node.ReadsAnOpponent) return OpponentHas + counted[..^YourGraveyard.Length] + TheirGraveyard;
        if (node.Wording != GraveyardWording.CardsFirst) return subject + counted;
        var at = counted.LastIndexOf(" in ", StringComparison.Ordinal);
        return char.ToUpperInvariant(counted[0]) + counted[1..at] + (singular ? " is" : " are") + counted[at..];
    }

    private static string Number(int count) => count == 1 ? "one"
        : CardCount.Words(count, extended: true)![..^CardSuffix.Length];
}
