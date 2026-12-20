using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText;

/// <summary>One intrinsic color protection line, optionally headed by flying or first strike (CR 702.16).
/// Each printed color becomes its own frame (CR 702.16g), in printed order.</summary>
public sealed class IntrinsicColorProtectionFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string FamilyName = "intrinsic-color-protection";
    private const string Protection = "Protection from ";
    private const string Following = "protection from ";
    private const string And = " and from ";

    public IntrinsicColorProtectionFamily() : base(FamilyName, "CR 207.2", "CR 702.9b", "CR 702.7b", "CR 702.16b–g") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349227960",
            Form = ProofForm.Scenarios,
        };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !text.Contains(Following, StringComparison.OrdinalIgnoreCase)
            || !LineText.HasOneFace(card) || card.Faces.Count != 0 || !LineText.IsA(card, "Creature")) return null;

        var bare = LineText.Bare(text);
        var keyword = bare.StartsWith("Flying, ", StringComparison.Ordinal) ? "flying"
            : bare.StartsWith("First strike, ", StringComparison.Ordinal) ? "first strike" : null;
        var standalone = keyword is null ? bare : bare[(keyword.Length + 2)..];
        if (!standalone.StartsWith(keyword is null ? Protection : Following, StringComparison.Ordinal)) return null;
        var colors = string.Join(';', ProtectionQuality.Tokens(standalone));
        var reading = new LineReading(Name, keyword is null ? colors : $"{keyword};{colors}");
        return PrintLine(reading) == bare ? reading : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (ReadParts(reading) is not { } parts) return null;
        var names = parts.Colors.Select(ColorText).ToArray();
        var colors = names.Length <= 2 ? string.Join(And, names)
            : $"{string.Join(", from ", names[..^1])}, and from {names[^1]}";
        return parts.Keyword is { } keyword ? $"{keyword}, {Following}{colors}" : $"{Protection}{colors}";
    }

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (reading.Family != Name || ReadParts(reading) is not { } parts) return null;
        List<AbilityDef> abilities = [];
        if (parts.Keyword is { } keyword) abilities.Add(new AbilityDef.Keyword(keyword));
        abilities.AddRange(parts.Colors.Select(color => new ColorProtectionDef(color)));
        return new Seq<AbilityDef>(abilities);
    }

    private static (string? Keyword, List<ManaColor> Colors)? ReadParts(LineReading reading)
    {
        if (reading.Self is not null || reading.Rest is not null) return null;
        var words = reading.Parameters.Split(';');
        var keyword = words[0] switch { "flying" => "Flying", "first strike" => "First strike", _ => null };
        List<ManaColor> colors = [];
        foreach (var word in words.Skip(keyword is null ? 0 : 1))
        {
            if (word.Length is < 3 or > 5 || ProtectionQuality.ParseOne(word) is not ProtectionQuality.OfColor(var color)
                || ColorText(color) != word || colors.Contains(color)) return null;
            colors.Add(color);
        }
        return colors.Count == 0 ? null : (keyword, colors);
    }

    private static string ColorText(ManaColor color) => color.ToString().ToLowerInvariant();

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is ColorProtectionDef { Color: var color }
            ? AbilitySourceCall.Needing($"WithAbility(new ColorProtectionDef(ManaColor.{color}))", "Majik.Core.ValueObjects")
            : null;
}
