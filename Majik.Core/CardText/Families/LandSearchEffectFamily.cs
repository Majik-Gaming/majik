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
/// basic lands split between the tapped battlefield and hand. The families of whole lines claim the cards.
/// </summary>
/// <remarks>The first letter is read in either case and rendered lower case, as the frames expect.</remarks>
public sealed partial class LandSearchEffectFamily : INodeFamily<EffectDef.SearchForLands>
{
    private const string Head = "earch your library for ";

    // What agrees with what is left to Print, which the match is compared with.
    [GeneratedRegex(@"^[Ss]earch your library for (?:an?|(?<upTo>up to )?(?<number>[a-z]+)) (?:(?<basic>basic )?(?<types>[A-Za-z, -]+?) )?"
        + @"cards?(?<share> that share a land type)?, "
        + @"(?:(?:put (?<battlefield>it|that card|them|those cards) onto the battlefield(?<tapped> tapped)?"
        + @"|reveal (?<hand>it|that card|them|those cards), put (?:it|them) into your hand"
        + @"|reveal (?<split>them|those cards), put one onto the battlefield tapped and the other into your hand), "
        + @"then shuffle(?<untap>\. Then if you control (?<count>[a-z]+) or more lands, untap that land)?"
        + @"|(?:reveal (?<topReveal>it|that card), )?then shuffle and put (?<top>that card|the card) on top)$")]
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
        ReadLibrary(phrase.Text) ?? QualifiedSearchWords.Read(phrase.Text);

    internal static EffectDef.SearchForLands? ReadLibrary(string text)
    {
        if (text.Length <= Head.Length || !text.AsSpan(1).StartsWith(Head, StringComparison.Ordinal)
            || Printed().Match(text) is not { Success: true } m) return null;
        var basic = m.Groups["basic"].Success;
        var quality = m.Groups["types"].Value;
        var top = m.Groups["top"];
        var split = m.Groups["split"];
        var topReveal = m.Groups["topReveal"];
        var finds = top.Success && quality.Length == 0 ? ObjectFilter.Any
            : Quality(basic, quality) ?? (basic ? null : LibrarySearchQuality.Read(quality, allowAlternatives: top.Success));
        if (finds is null) return null;
        var to = top.Success ? FoundLandsGo.TopAfterShuffle
            : split.Success ? FoundLandsGo.TappedBattlefieldThenHand
            : m.Groups["hand"].Success ? FoundLandsGo.IntoYourHand
            : m.Groups["tapped"].Success ? FoundLandsGo.OntoTheBattlefieldTapped : FoundLandsGo.OntoTheBattlefield;
        var says = (to switch
        {
            FoundLandsGo.TopAfterShuffle => topReveal,
            FoundLandsGo.TappedBattlefieldThenHand => split,
            FoundLandsGo.IntoYourHand => m.Groups["hand"],
            _ => m.Groups["battlefield"],
        }).Value
            is "that card" or "those cards";
        var several = m.Groups["number"].Success ? LineText.NumberOf(m.Groups["number"].Value) : 1;
        if (m.Groups["number"].Success && several < 2) return null;
        ConditionDef? untapIf = null;
        if (m.Groups["untap"].Success)
        {
            var count = LineText.NumberOf(m.Groups["count"].Value);
            if (to != FoundLandsGo.OntoTheBattlefieldTapped || count < 2) return null;
            untapIf = new ConditionDef.YouControlAtLeast(count, ObjectFilter.Is(CardType.Land));
        }

        var node = new EffectDef.SearchForLands(finds, to)
        {
            Count = several, UpTo = m.Groups["upTo"].Success, ShareALandType = m.Groups["share"].Success,
            SaysCard = says, UntapFoundIf = untapIf,
            Reveal = top.Success && !topReveal.Success ? false : null,
            TheCardOnTop = top.Value == "the card",
        };
        // The words must be the node's own: the article, the number of the nouns, the order of the types and the commas
        // of the list.
        return Print(node) is { } printed && printed.AsSpan(1).SequenceEqual(text.AsSpan(1)) ? node : null;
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
        if (node.Zones != Zones.SearchZones.Library) return QualifiedSearchWords.Print(node);
        if (node.To == FoundLandsGo.TopAfterShuffle) return PrintTop(node);
        if (node.TheCardOnTop) return null;
        if (node.To == FoundLandsGo.TappedBattlefieldThenHand
            && (node is not { Count: 2, UpTo: true, ShareALandType: false, Reveal: null, UntapFoundIf: null,
                    ConditionalShuffle: false, GraveyardFirst: false, ThenPutInHand: false }
                || node.Finds != LandQuality.Of(basic: true, []))) return null;
        var several = node.Count > 1;
        if (node.Count < 1 || (!several && (node.UpTo || node.ShareALandType))) return null;
        var words = LandQuality.Words(node.Finds);
        if (words is null)
        {
            if (node.ShareALandType || node.UntapFoundIf is not null || (several && node is not { Count: 2, UpTo: true })
                || (node.To != FoundLandsGo.IntoYourHand && !LibrarySearchQuality.GuaranteesPermanent(node.Finds))
                || LibrarySearchQuality.Words(node.Finds) is not { } quality) return null;
            words = $"{quality} card";
        }
        string sought;
        if (!several) sought = $"{LineText.Article(words)} {words}";
        else if (LineText.NumberWord(node.Count) is { } number)
            sought = $"{(node.UpTo ? "up to " : "")}{number} {words}s{(node.ShareALandType ? " that share a land type" : "")}";
        else return null;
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
            FoundLandsGo.OntoTheBattlefield => $"put {it} onto the battlefield",
            FoundLandsGo.OntoTheBattlefieldTapped => $"put {it} onto the battlefield tapped",
            FoundLandsGo.IntoYourHand => $"reveal {it}, put {them} into your hand",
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
        return $"search your library for {sought}, {put}, then shuffle{untap}";
    }

    private static string? PrintTop(EffectDef.SearchForLands node)
    {
        if (node is not { Count: 1, UpTo: false, ShareALandType: false, UntapFoundIf: null,
            ConditionalShuffle: false, GraveyardFirst: false, ThenPutInHand: false, Reveal: not true }) return null;
        var words = node.Finds == ObjectFilter.Any ? "card"
            : LandQuality.Words(node.Finds) ??
                (LibrarySearchQuality.Words(node.Finds) is { } quality ? $"{quality} card" : null);
        if (words is null || node.Reveal == false && node.SaysCard) return null;
        var reveal = node.Reveal == false ? "" : node.SaysCard ? "reveal that card, " : "reveal it, ";
        var top = node.TheCardOnTop ? "the card" : "that card";
        return $"search your library for {LineText.Article(words)} {words}, {reveal}then shuffle and put {top} on top";
    }
}
