using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>One creature token with printed characteristics (CR 111.2, 111.3, 701.7a).</summary>
public sealed partial class CreatureTokenEffectFamily : INodeFamily<EffectDef.CreateCreatureTokens>
{
    [GeneratedRegex(@"\A[Cc]reate a (?<power>0|[1-9][0-9]*)/(?<toughness>[1-9][0-9]*) (?<color>white|blue|black|red|green) (?<subtype>[A-Z][A-Za-z]*) creature token(?: with (?<keyword>flying))?\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex Printed();

    public string Id => "effect.create-creature-token";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.CreateCreatureTokens);

    public FamilyInfo Info { get; } = new()
    {
        Item = "Majik-Gaming/majik#6546",
        Rules = ["CR 111.2", "CR 111.3", "CR 614.16", "CR 701.7a"],
        // The enclosing whole-line family's games prove the effect and its entry conditions together.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.CreateCreatureTokens? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith("create a ", StringComparison.Ordinal)
            && !phrase.Text.StartsWith("Create a ", StringComparison.Ordinal)) return null;
        var match = Printed().Match(phrase.Text);
        if (!match.Success
            || !int.TryParse(match.Groups["power"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var power)
            || !int.TryParse(match.Groups["toughness"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var toughness)
            || CreatureTypes.ToSubtype(match.Groups["subtype"].Value) is not { } subtype
            || !CreatureTypes.IsCreatureType(subtype) || subtype.ToString() != match.Groups["subtype"].Value) return null;

        var color = Enum.Parse<ManaColor>(match.Groups["color"].Value, ignoreCase: true);
        Seq<string> keywords = default;
        if (match.Groups["keyword"] is { Success: true } keyword)
        {
            if (grammar.Read<AbilityDef.Keyword>(NodeKind.Keyword, new Phrase(keyword.Value, phrase.Card)) is not { } read) return null;
            keywords = Seq.Of(read.Name);
        }

        return new(QuantityDef.Of(1), power, toughness, color, Seq.Of(subtype), keywords);
    }

    internal static bool IsFixedSingle(EffectDef.CreateCreatureTokens node) => node is
    {
        Count: QuantityDef.Fixed { Value: 1 },
        Power: >= 0,
        Toughness: > 0,
        Color: ManaColor.White or ManaColor.Blue or ManaColor.Black or ManaColor.Red or ManaColor.Green,
        Subtypes: [var subtype],
    } && CreatureTypes.IsCreatureType(subtype) && (node.Keywords is [] or ["Flying"]);

    public string Render(EffectDef.CreateCreatureTokens node, IRenderer renderer)
    {
        if (!IsFixedSingle(node)) throw new InvalidOperationException($"{Id} does not write {node}.");
        var keyword = node.Keywords.Count == 0 ? "" : " with " + renderer.Render(NodeKind.Keyword, new AbilityDef.Keyword(node.Keywords[0]));
        return $"create a {DefinitionLiterals.Number(node.Power)}/{DefinitionLiterals.Number(node.Toughness)} "
            + $"{SliceInfo.Lower(node.Color.ToString())} {node.Subtypes[0]} creature token{keyword}";
    }
}
