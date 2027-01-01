using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Search your library for a basic land card, put it onto the battlefield tapped, then shuffle" (CR 701.23, 701.24),
/// wherever the sentence is printed: one land, or "two" or "up to two" lands (CR 701.23b) with or without "that share a
/// land type" (CR 205.3i), onto the battlefield or revealed into the hand, with "Then if you control four or more lands,
/// untap that land." after the tapped entry of one. It also reads one card put on top after the shuffle and up to two
/// basic lands split between the tapped battlefield and hand. The sought card may be a colour or colorless and a type, a
/// card or another ("a basic land card or a Desert card") and bounded ("with mana value X or less", CR 202.3, 107.3a). "Each
/// player may search their library" and "each opponent may" are the same search by each of them in turn order (CR 101.4).
/// The families of whole lines claim the cards.
/// </summary>
/// <remarks>The first letter is read in either case and rendered lower case, as the frames expect.</remarks>
public sealed partial class LandSearchEffectFamily : INodeFamily<EffectDef.SearchForLands>
{
    private const string Head = "earch your library for ";
    private const string EachPlayer = "ach player may search their library for ";
    private const string EachOpponent = "ach opponent may search their library for ";
    private const string Another = " card or ";

    // What agrees with what is left to Print, which the match is compared with.
    [GeneratedRegex(@"^(?:[Ss]earch your library|(?<each>[Ee]ach (?:player|opponent)) may search their library) for "
        + @"(?:an?|(?<any>any number of)|(?<upTo>up to )?(?<number>[A-Za-z]+)) (?:(?<basic>basic )?(?<types>[A-Za-z, /-]+?) )?"
        + @"cards?(?<basicType> with a basic land type)?(?: with mana value (?<bound>X|[0-9]+)(?: or (?<comparison>less|greater|[0-9]+))?)?(?<share> that share a land type)?, "
        + @"(?:(?:put (?<battlefield>it|that card|them|those cards) onto the battlefield(?<tapped> tapped)?"
        + @"|put (?<grave>it|that card|them|those cards) into your graveyard"
        + @"|put (?<private>it|that card|them|those cards) into your hand"
        + @"|exile (?<exile>it|that card|them|those cards)"
        + @"|reveal (?<hand>it|that card|them|those cards), put (?:it|them) into (?:your|their) hand"
        + @"|reveal (?<split>them|those cards), put one onto the battlefield tapped and the other into your hand), "
        + @"then shuffle(?<untap>\. Then if you control (?<count>[a-z]+) or more lands, untap that land)?"
        + @"|(?:reveal (?<topReveal>it|that card|them|those cards), )?then shuffle and put (?<top>that card|the card|them|those cards) on top(?<ordered> in any order)?)$")]
    private static partial Regex Printed();

    public string Id => "effect.search-for-lands";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.SearchForLands);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 205.3i", "CR 205.4c", "CR 305.6", "CR 701.20a", "CR 701.23", "CR 701.23b", "CR 701.23d", "CR 701.24a",
            "CR 701.24b", "CR 608.2c"],
        Item = "Majik-Gaming/majik#6517",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.SearchForLands? Read(Phrase phrase, IGrammar grammar) =>
        ReadLibrary(phrase.Text, phrase.Card) ?? QualifiedSearchWords.Read(phrase.Text, phrase.Card);

    internal static EffectDef.SearchForLands? ReadLibrary(string text, Majik.Core.CardData.CardEntity? card = null)
    {
        if (text.Contains(NamedQualityWords.NameMarker, StringComparison.Ordinal))
            return NamedLibrarySearchWords.Read(text, card);
        if (text.Length <= Head.Length || !(text.AsSpan(1).StartsWith(Head, StringComparison.Ordinal)
                || text.AsSpan(1).StartsWith(EachPlayer, StringComparison.Ordinal)
                || text.AsSpan(1).StartsWith(EachOpponent, StringComparison.Ordinal))
            || Printed().Match(text) is not { Success: true } m) return null;
        var basic = m.Groups["basic"].Success;
        var quality = m.Groups["types"].Value;
        var top = m.Groups["top"];
        var split = m.Groups["split"];
        var topReveal = m.Groups["topReveal"];
        var secondArticle = false;
        var finds = m.Groups["basicType"].Success ? !basic && quality == "land" ? LandQuality.WithBasicLandType : null
            : quality.Length == 0 ? ObjectFilter.Any
            : quality.Contains(AndOr, StringComparison.Ordinal) ? ReadAndOr(basic, quality)
            : quality.Contains(Another, StringComparison.Ordinal) ? Either(basic, quality, out secondArticle)
            : Quality(basic, quality) ?? (basic ? null : LibrarySearchQuality.Read(quality, allowAlternatives: true));
        if (finds is null) return null;
        ManaValueBound? bound = null;
        if (m.Groups["bound"] is { Success: true } most)
        {
            // A bound after "A card or B card" is the second card's alone: not read.
            if (quality.Contains(Another, StringComparison.Ordinal)) return null;
            var comparison = m.Groups["comparison"].Value;
            if (Number(comparison) is { } upper)
            {
                if (Number(most.Value) is not { } lower || upper <= lower || upper - lower != 1) return null;
                finds &= ObjectFilter.CardManaValueAtMost(upper) & !ObjectFilter.CardManaValueAtMost(lower - 1);
            }
            else if ((most.Value == "X" ? QuantityDef.AnnouncedX : Number(most.Value) is { } fixedValue
                         ? QuantityDef.Of(fixedValue) : null) is { } value)
                bound = new ManaValueBound(value, AtLeast: comparison == "greater") { Exactly = comparison.Length == 0 };
            else return null;
        }
        var searchers = m.Groups["each"] is not { Success: true } each ? LibrarySearchers.You
            : each.Value.EndsWith("player", StringComparison.Ordinal) ? LibrarySearchers.EachPlayer
            : LibrarySearchers.EachOpponent;
        var to = top.Success ? FoundLandsGo.TopAfterShuffle
            : split.Success ? FoundLandsGo.TappedBattlefieldThenHand
            : m.Groups["grave"].Success ? FoundLandsGo.IntoYourGraveyard
            : m.Groups["exile"].Success ? FoundLandsGo.IntoExile
            : m.Groups["hand"].Success || m.Groups["private"].Success ? FoundLandsGo.IntoYourHand
            : m.Groups["tapped"].Success ? FoundLandsGo.OntoTheBattlefieldTapped : FoundLandsGo.OntoTheBattlefield;
        var says = (to switch
        {
            FoundLandsGo.TopAfterShuffle => topReveal,
            FoundLandsGo.TappedBattlefieldThenHand => split,
            FoundLandsGo.IntoYourHand => m.Groups["private"].Success ? m.Groups["private"] : m.Groups["hand"],
            FoundLandsGo.IntoExile => m.Groups["exile"],
            FoundLandsGo.IntoYourGraveyard => m.Groups["grave"],
            _ => m.Groups["battlefield"],
        }).Value
            is "that card" or "those cards";
        var number = m.Groups["number"];
        var takesX = number.Value == "X";
        var any = m.Groups["any"].Success;
        var count = any ? EffectDef.SearchForLands.Unbounded : !number.Success || takesX ? 1 : ReadCount(number.Value);
        if (number.Success && !takesX && count < 2) return null;
        ConditionDef? untapIf = null;
        if (m.Groups["untap"].Success)
        {
            var threshold = LineText.NumberOf(m.Groups["count"].Value);
            if (to != FoundLandsGo.OntoTheBattlefieldTapped || threshold < 2) return null;
            untapIf = new ConditionDef.YouControlAtLeast(threshold, ObjectFilter.Is(CardType.Land));
        }

        var node = new EffectDef.SearchForLands(finds, to)
        {
            Count = count, Amount = takesX ? QuantityDef.AnnouncedX : null,
            UpTo = any || m.Groups["upTo"].Success, ShareALandType = m.Groups["share"].Success,
            SaysCard = says, UntapFoundIf = untapIf,
            Reveal = (top.Success && !topReveal.Success) || m.Groups["private"].Success ? false : null,
            TopInAnyOrder = m.Groups["ordered"].Success,
            TheCardOnTop = top.Value == "the card",
            ManaValue = bound,
            Searchers = searchers,
            May = searchers != LibrarySearchers.You,
            SecondArticle = secondArticle,
        };
        // The words must be the node's own: the article, the number of the nouns, the order of the types and the commas
        // of the list.
        return Print(node) is { } printed && printed.AsSpan(1).SequenceEqual(text.AsSpan(1)) ? node : null;
    }

    // "Basic land card or a Desert": each side is a card of its own words.
    private static ObjectFilter? Either(bool basic, string named, out bool secondArticle)
    {
        var at = named.IndexOf(Another, StringComparison.Ordinal);
        var first = named[..at];
        var second = named[(at + Another.Length)..];
        secondArticle = false;
        foreach (var article in (ReadOnlySpan<string>)["a ", "an "])
            if (second.StartsWith(article, StringComparison.Ordinal))
                (second, secondArticle) = (second[article.Length..], true);
        var left = Side(basic, first);
        var right = second.StartsWith("basic ", StringComparison.Ordinal) ? Side(true, second["basic ".Length..]) : Side(false, second);
        return left is null || right is null ? null : left | right;

        static ObjectFilter? Side(bool basic, string words) =>
            Quality(basic, words) ?? (basic ? null : LibrarySearchQuality.Read(words));
    }

    /// <summary>What the search looks for without its article or number: "green creature card", "basic land card or a Desert
    /// card". Null for a filter it has no words for.</summary>
    internal static string? Sought(EffectDef.SearchForLands node)
    {
        if (NamedQualityWords.PrintCard(node.Finds, plural: false, alternatives: true) is { } named) return named;
        if (node.Finds == ObjectFilter.Any) return "card";
        if (Range(node.Finds) is { } range) node = node with { Finds = range.Filter };
        if (LandQuality.Words(node.Finds) is { } land) return land;
        if (LibrarySearchQuality.Words(node.Finds) is { } quality) return $"{quality} card";
        if (node.Finds is not ObjectFilter.Or(var left, var right) || Side(left) is not { } first || Side(right) is not { } second)
            return null;
        return $"{first} or {(node.SecondArticle ? $"{LineText.Article(second)} " : "")}{second}";

        static string? Side(ObjectFilter filter) =>
            LandQuality.Words(filter) ?? (LibrarySearchQuality.Words(filter) is { } words ? $"{words} card" : null);
    }

    public string Render(EffectDef.SearchForLands node, IRenderer renderer) => Print(node)
        ?? throw new InvalidOperationException($"{Id} does not read {node}.");

    private static ObjectFilter? Quality(bool basic, string named)
    {
        if (named == "land") return LandQuality.Of(basic, []);
        if (named.Length == 0 || !char.IsAsciiLetterUpper(named[0])) return null;
        if (!named.Contains(' '))
            return Enum.TryParse<CardSubtype>(named, out var single) && BasicLandManaColors.IsBasicLandSubtype(single)
                ? LandQuality.Of(basic, [single]) : null;
        var types = new List<CardSubtype>();
        foreach (var word in named.Split([", or ", " or ", ", "], StringSplitOptions.None))
        {
            if (!Enum.TryParse<CardSubtype>(word, out var type) || type.ToString() != word) return null;
            types.Add(type);
        }
        var filter = LandQuality.Of(basic, types);
        return LandQuality.Words(filter) is null ? null : filter;
    }

    internal static string? Print(EffectDef.SearchForLands node)
    {
        if (node.Zones != Zones.SearchZones.Library)
            return node is { ManaValue: null, Searchers: LibrarySearchers.You, SecondArticle: false }
                ? QualifiedSearchWords.Print(node) : null;
        if (NamedLibrarySearchWords.Sought(node) is not null) return NamedLibrarySearchWords.Print(node);
        if (node.ManaValue is { AtLeast: true, Exactly: true } or { Value: not (QuantityDef.Fixed or QuantityDef.X) }) return null;
        // Each player's search is their own choice; what it finds goes to the battlefield or the hand, and nothing after it.
        if (node.Searchers != LibrarySearchers.You
            && (node is not { May: true, ShareALandType: false, UntapFoundIf: null, SaysCard: false, Reveal: null }
                || node.To is FoundLandsGo.TopAfterShuffle or FoundLandsGo.TappedBattlefieldThenHand or FoundLandsGo.IntoYourGraveyard)) return null;
        if (node.To == FoundLandsGo.TopAfterShuffle) return PrintTop(node);
        if (node.TopInAnyOrder || node.Amount is not null && node is not { Amount: QuantityDef.X, Count: 1 }) return null;
        if (node.TheCardOnTop || node.Finds == LandQuality.WithBasicLandType
            && node is not { Count: 1, ManaValue: null, ShareALandType: false, UntapFoundIf: null }) return null;
        if (node.To == FoundLandsGo.TappedBattlefieldThenHand
            && (node is not { Count: 2, UpTo: true, ShareALandType: false, Reveal: null, UntapFoundIf: null,
                    ConditionalShuffle: false, GraveyardFirst: false, ThenPutInHand: false }
                || !CanFindTwoBasics(node.Finds))) return null;
        var several = node.Count > 1 || node.Amount is not null;
        if (node.Count < 1 || (!several && (node.UpTo || node.ShareALandType))) return null;
        var words = LandQuality.Words(node.Finds);
        if (words is null)
        {
            if (node.ShareALandType || node.UntapFoundIf is not null
                || (node.To is FoundLandsGo.OntoTheBattlefield or FoundLandsGo.OntoTheBattlefieldTapped
                    && !LibrarySearchQuality.GuaranteesPermanent(node.Finds) && AndOrWords(node.Finds) is null)
                || (words = Sought(node)) is null) return null;
            // "A card or B card" has no plural or bound of its own.
            if (node.Finds is ObjectFilter.Or && LibrarySearchQuality.Words(node.Finds) is null
                && (several && AndOrWords(node.Finds) is null || node.ManaValue is not null)) return null;
        }
        if (node.SecondArticle && LibrarySearchQuality.Words(node.Finds) is not null) return null;
        var bounded = node.ManaValue is { } limit
            ? $" with mana value {(limit.Value is QuantityDef.Fixed fixedValue ? DefinitionLiterals.Number(fixedValue.Value) : "X")}"
                + (limit.Exactly ? "" : limit.AtLeast ? " or greater" : " or less")
            : Range(node.Finds) is { } range ? $" with mana value {I(range.Lower)} or {I(range.Upper)}" : "";
        string sought;
        if (!several) sought = $"{LineText.Article(words)} {words}{bounded}";
        else if (PluralAmount(node) is { } number)
            sought = $"{number} {AndOrWords(node.Finds) ?? words + "s"}{bounded}{(node.ShareALandType ? " that share a land type" : "")}";
        else return null;
        if (node.Reveal is not null && node is not { Reveal: false, To: FoundLandsGo.IntoYourHand }) return null;
        var it = (several, node.SaysCard) switch
        {
            (false, false) => "it",
            (false, true) => "that card",
            (true, false) => "them",
            (true, true) => "those cards",
        };
        var them = several ? "them" : "it";
        var put = node.To switch
        {
            FoundLandsGo.IntoYourGraveyard => $"put {it} into your graveyard",
            FoundLandsGo.IntoExile => $"exile {it}",
            FoundLandsGo.IntoYourHand when node.Reveal == false => $"put {it} into your hand",
            FoundLandsGo.OntoTheBattlefield => $"put {it} onto the battlefield",
            FoundLandsGo.OntoTheBattlefieldTapped => $"put {it} onto the battlefield tapped",
            FoundLandsGo.IntoYourHand =>
                $"reveal {it}, put {them} into {(node.Searchers == LibrarySearchers.You ? "your" : "their")} hand",
            FoundLandsGo.TappedBattlefieldThenHand =>
                $"reveal {it}, put one onto the battlefield tapped and the other into your hand",
            _ => null,
        };
        if (put is null) return null;
        var untap = "";
        if (node.UntapFoundIf is { } condition)
        {
            if (several || node.To != FoundLandsGo.OntoTheBattlefieldTapped
                || condition is not ConditionDef.YouControlAtLeast { Count: >= 2 } lands
                || lands.Filter != ObjectFilter.Is(CardType.Land) || LineText.NumberWord(lands.Count) is not { } count) return null;
            untap = $". Then if you control {count} or more lands, untap that land";
        }
        var search = node.Searchers switch
        {
            LibrarySearchers.EachPlayer => "each player may search their library",
            LibrarySearchers.EachOpponent => "each opponent may search their library",
            _ => "search your library",
        };
        return $"{search} for {sought}, {put}, then shuffle{untap}";
    }

    private static string? PrintTop(EffectDef.SearchForLands node)
    {
        if (node.Count > 1) return PrintTopSeveral(node);
        if (node.TopInAnyOrder || node.Amount is not null) return null;
        if (node is not { Count: 1, UpTo: false, ShareALandType: false, UntapFoundIf: null,
            ConditionalShuffle: false, GraveyardFirst: false, ThenPutInHand: false, Reveal: not true,
            ManaValue: null, Searchers: LibrarySearchers.You }) return null;
        var words = node.Finds == ObjectFilter.Any ? "card" : Sought(node);
        if (words is null || node.Reveal == false && node.SaysCard) return null;
        var reveal = node.Reveal == false ? "" : node.SaysCard ? "reveal that card, " : "reveal it, ";
        var top = node.TheCardOnTop ? "the card" : "that card";
        return $"search your library for {LineText.Article(words)} {words}, {reveal}then shuffle and put {top} on top";
    }
}
