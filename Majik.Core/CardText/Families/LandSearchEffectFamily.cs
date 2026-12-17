using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Search your library for a basic land card, put it onto the battlefield tapped, then shuffle" (CR 701.23, 701.24),
/// wherever the sentence is printed: one land, onto the battlefield or revealed into the hand, with "Then if you control
/// four or more lands, untap that land." after a tapped entry. The families of whole lines that print it claim the cards.
/// </summary>
/// <remarks>The first letter is read in either case and rendered lower case, as the frames expect. A split destination, a
/// search for something else too, a graveyard, "put that card on top", several players and any count but one are not read.</remarks>
public sealed partial class LandSearchEffectFamily : INodeFamily<EffectDef.SearchForLands>
{
    private const string Head = "earch your library for ";

    [GeneratedRegex(@"^[Ss]earch your library for (?<article>an?) (?<basic>basic )?(?<types>[A-Za-z, ]+?) card, "
        + @"(?:put (?<battlefield>it|that card) onto the battlefield(?<tapped> tapped)?|reveal (?<hand>it|that card), put it into your hand), "
        + @"then shuffle(?<untap>\. Then if you control (?<count>[a-z]+) or more lands, untap that land)?$")]
    private static partial Regex Printed();

    public string Id => "effect.search-for-lands";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.SearchForLands);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 205.4c", "CR 305.6", "CR 701.20a", "CR 701.23", "CR 701.24a", "CR 608.2c"],
        Item = "Majik-Gaming/majik#6517",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.SearchForLands? Read(Phrase phrase, IGrammar grammar)
    {
        // Every other effect is rejected on two characters' worth of work, before any pattern runs.
        if (phrase.Text.Length <= Head.Length || !phrase.Text.AsSpan(1).StartsWith(Head, StringComparison.Ordinal)
            || Printed().Match(phrase.Text) is not { Success: true } m) return null;
        if (Quality(m.Groups["basic"].Success, m.Groups["types"].Value) is not { } finds) return null;
        var to = m.Groups["hand"].Success ? FoundLandsGo.IntoYourHand
            : m.Groups["tapped"].Success ? FoundLandsGo.OntoTheBattlefieldTapped : FoundLandsGo.OntoTheBattlefield;
        var says = (to == FoundLandsGo.IntoYourHand ? m.Groups["hand"] : m.Groups["battlefield"]).Value == "that card";
        ConditionDef? untapIf = null;
        if (m.Groups["untap"].Success)
        {
            var count = LineText.NumberOf(m.Groups["count"].Value);
            if (to != FoundLandsGo.OntoTheBattlefieldTapped || count < 2) return null;
            untapIf = new ConditionDef.YouControlAtLeast(count, ObjectFilter.Is(CardType.Land));
        }

        var node = new EffectDef.SearchForLands(finds, to) { SaysCard = says, UntapFoundIf = untapIf };
        // The words must be the node's own: the article, the order of the types and the commas of the list.
        return Print(node) is { } printed && printed.AsSpan(1).SequenceEqual(phrase.Text.AsSpan(1)) ? node : null;
    }

    public string Render(EffectDef.SearchForLands node, IRenderer renderer) => Print(node)
        ?? throw new InvalidOperationException($"{Id} does not read {node}.");

    private static ObjectFilter? Quality(bool basic, string named)
    {
        if (named == "land") return LandQuality.Of(basic, []);
        var types = new List<CardSubtype>();
        foreach (var word in named.Split([", or ", " or ", ", "], StringSplitOptions.None))
        {
            if (!Enum.TryParse<CardSubtype>(word, out var type) || type.ToString() != word) return null;
            types.Add(type);
        }
        var filter = LandQuality.Of(basic, types);
        return LandQuality.Words(filter) is null ? null : filter;
    }

    private static string? Print(EffectDef.SearchForLands node)
    {
        if (node is not { Count: 1, UpTo: false, ShareALandType: false } || LandQuality.Words(node.Finds) is not { } words)
            return null;
        var it = node.SaysCard ? "that card" : "it";
        var put = node.To switch
        {
            FoundLandsGo.OntoTheBattlefield => $"put {it} onto the battlefield",
            FoundLandsGo.OntoTheBattlefieldTapped => $"put {it} onto the battlefield tapped",
            FoundLandsGo.IntoYourHand => $"reveal {it}, put it into your hand",
            _ => null,
        };
        if (put is null) return null;
        var untap = "";
        if (node.UntapFoundIf is { } condition)
        {
            if (node.To != FoundLandsGo.OntoTheBattlefieldTapped
                || condition is not ConditionDef.YouControlAtLeast { Count: >= 2 } lands
                || lands.Filter != ObjectFilter.Is(CardType.Land) || LineText.NumberWord(lands.Count) is not { } count) return null;
            untap = $". Then if you control {count} or more lands, untap that land";
        }
        return $"search your library for {LineText.Article(words)} {words}, {put}, then shuffle{untap}";
    }
}
