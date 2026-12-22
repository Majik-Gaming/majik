using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>"Add {R} or {G}" and "Add {W}, {U}, or {B}": one mana of one of the listed colors, chosen as the effect
/// resolves (CR 106.3, 106.4, 608.2d).</summary>
public sealed partial class ChosenColorManaEffectFamily : INodeFamily<EffectDef.AddManaOfChosenColor>
{
    [GeneratedRegex(@"\A[Aa]dd (?:\{(?<c>[WUBRG])\} or \{(?<c>[WUBRG])\}|\{(?<c>[WUBRG])\}, \{(?<c>[WUBRG])\}, or \{(?<c>[WUBRG])\})\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex Printed();

    private const string Symbols = "WUBRG";

    private static readonly ManaColor[] Colors =
        [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green];

    public string Id => "effect.add-chosen-color-mana";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.AddManaOfChosenColor);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 106.3", "CR 106.4", "CR 608.2d"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350773634",
        // The enclosing whole-line family's games prove it.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.AddManaOfChosenColor? Read(Phrase phrase, IGrammar grammar)
    {
        if (Printed().Match(phrase.Text) is not { Success: true } m) return null;
        var colors = m.Groups["c"].Captures.Select(c => Colors[Symbols.IndexOf(c.Value, StringComparison.Ordinal)]).ToList();
        return colors.Distinct().Count() == colors.Count
            ? new EffectDef.AddManaOfChosenColor(new Seq<ManaColor>(colors))
            : null;
    }

    public string Render(EffectDef.AddManaOfChosenColor node, IRenderer renderer)
    {
        var symbols = node.Colors.Select(c => $"{{{Symbols[Array.IndexOf(Colors, c)]}}}").ToList();
        return symbols.Count == 2
            ? $"add {symbols[0]} or {symbols[1]}"
            : $"add {string.Join(", ", symbols.Take(symbols.Count - 1))}, or {symbols[^1]}";
    }
}
