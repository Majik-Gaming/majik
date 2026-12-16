using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;
using System.Globalization;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "You control a Vampire", "you control another creature with power 4 or greater", "you control an Ashiok
/// planeswalker": the player controls a permanent the noun names (CR 109.5). "Another" leaves the judged
/// permanent out.
/// </summary>
public sealed partial class YouControlFamily : INodeFamily<ConditionDef.YouControl>
{
    [GeneratedRegex(@"^You control (?<noun>(?:an?|another) .+?)(?: with power (?<power>[1-9][0-9]*) or (?<direction>greater|less))?$")]
    private static partial Regex Printed();

    public string Id => "condition.you-control";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.YouControl);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 109.5", "CR 604.1"],
        Item = ConditionPhrases.Item,
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.YouControl? Read(Phrase phrase, IGrammar grammar)
    {
        if (Printed().Match(phrase.Text) is not { Success: true } m) return null;
        var noun = m.Groups["noun"].Value;
        var filter = noun.EndsWith(Planeswalker, StringComparison.Ordinal)
            ? NamedPlaneswalker(noun)
            : grammar.Read<ObjectFilter>(NodeKind.Filter, phrase with { Text = noun });
        if (filter is null) return null;
        if (!m.Groups["power"].Success) return new ConditionDef.YouControl(filter);
        if (!int.TryParse(m.Groups["power"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var value)) return null;
        return new ConditionDef.YouControl(filter & (m.Groups["direction"].Value == "greater"
            ? ObjectFilter.PowerAtLeast(value)
            : ObjectFilter.PowerAtMost(value)));
    }

    public string Render(ConditionDef.YouControl node, IRenderer renderer)
    {
        var filter = node.Filter;
        var power = "";
        if (filter is ObjectFilter.And { B: ObjectFilter.PowerCompared compared } qualified)
        {
            filter = qualified.A;
            power = $" with power {compared.Value.ToString(CultureInfo.InvariantCulture)} or {(compared.AtLeast ? "greater" : "less")}";
        }

        var other = filter is ObjectFilter.And { B: ObjectFilter.NotTheSource };
        var rest = other ? ((ObjectFilter.And)filter).A : filter;
        var noun = rest is ObjectFilter.And { A: ObjectFilter.HasCardType { Type: CardType.Planeswalker }, B: ObjectFilter.HasCardSubtype named }
            ? $"{(other ? "another" : SliceInfo.Article(named.Subtype.ToString()))} {named.Subtype}{Planeswalker}"
            : renderer.Render(NodeKind.Filter, filter);
        return $"You control {noun}{power}";
    }

    private const string Planeswalker = " planeswalker";

    // "an Ashiok planeswalker": a planeswalker with that planeswalker type (CR 205.3j). "A creature or planeswalker"
    // is the noun family's list and reads as no subtype here.
    private static ObjectFilter? NamedPlaneswalker(string noun)
    {
        var words = noun.Split(' ');
        if (words.Length != 3 || !Enum.TryParse<CardSubtype>(words[1], ignoreCase: false, out var type) || type.ToString() != words[1])
            return null;
        if (words[0] != "another" && words[0] != SliceInfo.Article(words[1])) return null;
        var named = ObjectFilter.Is(CardType.Planeswalker) & ObjectFilter.Is(type);
        return words[0] == "another" ? named & ObjectFilter.Other : named;
    }
}
