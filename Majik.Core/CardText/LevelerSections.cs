using System.Globalization;
using System.Text;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Cards.Types;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>CR 711.2–4. A leveler has one face and exactly two level symbols. A symbol owns its size and the
/// abilities below it; the original printed occurrences still own the individual readings and proofs.</summary>
internal sealed class LevelerSections : IAbilitySourceWriter
{
    internal const string Reading = "level-band";
    private const string Header = "LEVEL ";

    internal static bool HasBand(PrintedLine line) => line.Section.Kind == SectionKind.LevelBand;

    internal static string OutsideBands(string text)
    {
        if (!text.Contains(Header, StringComparison.Ordinal)) return text;
        var lines = LineSplitter.Lines(text);
        return lines.Any(HasBand)
            ? string.Join('\n', lines.TakeWhile(line => !HasBand(line)).SelectMany(line => line.Parts.Select(part => part.Text)))
            : text;
    }

    internal static List<GeneratedLine> Lines(CardEntity card, List<string> reasons,
        Func<CardEntity, PrintedLine, GeneratedLine?> read)
    {
        var lines = PrintedLines.Of(card);
        var headers = lines.Where(line => HasBand(line) && line.Text.StartsWith(Header, StringComparison.Ordinal)
            && line.Context == PrintedParagraphContext.None).ToArray();
        if (!LineText.IsA(card, nameof(CardType.Creature)) || headers is not [var first, var second]
            || !TryBand(first, lines, out var lower) || !TryBand(second, lines, out var upper)
            || lower.MaxLevel >= upper.MinLevel || !second.Section.Label.EndsWith('+')
            || lines.Take(first.Number).Count(line => line.Text.StartsWith("Level up ", StringComparison.Ordinal)) != 1)
        {
            reasons.Add("a leveler needs level up and two ordered, nonoverlapping level symbols with a power/toughness box each");
            return [];
        }

        var result = new List<GeneratedLine>(lines.Count - 1);
        for (var i = 1; i < first.Number; i++)
            if (read(card, lines[i]) is { } top) result.Add(top);
        AddBand(first.Number, second.Number, lower);
        AddBand(second.Number, lines.Count, upper);
        return result;

        void AddBand(int start, int end, PtEffects.Band band)
        {
            var children = new List<AbilityDef>();
            var at = result.Count;
            result.Add(BoxLine(lines[start]));
            result.Add(BoxLine(lines[start + 1]));
            for (var i = start + 2; i < end; i++)
            {
                var line = lines[i];
                if (line.Section != lines[start].Section || line.IsGrouped || line.Context != PrintedParagraphContext.None)
                {
                    reasons.Add($"line {line.Number} is not a whole ability under its level symbol");
                    continue;
                }
                var projected = new CardEntity
                {
                    Name = card.Name, ManaCost = card.ManaCost, TypeLine = card.TypeLine, Layout = "normal",
                    Power = card.Power, Toughness = card.Toughness, OracleText = line.Text,
                    PrintedColorsJson = card.PrintedColorsJson,
                };
                if (read(projected, PrintedLines.Of(projected)[1]) is not { Spell: null } child
                    || !child.Abilities.All(Supports))
                {
                    reasons.Add($"line {line.Number} has no supported definition under its level symbol");
                    continue;
                }
                children.AddRange(child.Abilities);
                result.Add(child with { Line = line.Number, Abilities = default });
            }
            result[at] = result[at] with { Abilities = Seq.Of<AbilityDef>(new LevelBandActivation(band, new(children))) };
        }
    }

    private static GeneratedLine BoxLine(PrintedLine line) =>
        new(line.Number, new LineReading(Reading, line.Text), Reading, default);

    private static bool Supports(AbilityDef ability) => ability is AbilityDef.Static or StaticTapManaGrant or TapManaDef
        or RuleEffects.BlockPairRule or ActivatedAbilityDef { MaxSpeed: false, ActivatedFrom: null }
        || ability is AbilityDef.Keyword keyword && keyword.Name is not ("Changeling" or "Devoid")
            && !KeywordTriggers.Has(keyword.Name);

    private static bool TryBand(PrintedLine header, IReadOnlyList<PrintedLine> lines, out PtEffects.Band band)
    {
        band = default;
        if (header.Text != Header + header.Section.Label || header.Number + 1 >= lines.Count
            || lines[header.Number + 1] is not { } size || size.Section != header.Section
            || size.Text.Split('/') is not [var power, var toughness]
            || !int.TryParse(power, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var p)
            || !int.TryParse(toughness, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var t)
            || BoundsOf(header.Section.Label) is not { } bounds) return false;
        band = new(bounds.Min, bounds.Max, p, t);
        return true;
    }

    internal static (int Min, int Max)? BoundsOf(string label)
    {
        var separator = label.IndexOf('-');
        if (separator < 0 && !label.EndsWith('+')) return null;
        var minText = separator < 0 ? label.AsSpan(0, label.Length - 1) : label.AsSpan(0, separator);
        if (!int.TryParse(minText, NumberStyles.None, CultureInfo.InvariantCulture, out var min)) return null;
        var max = int.MaxValue;
        if (separator >= 0 && (!int.TryParse(label.AsSpan(separator + 1), NumberStyles.None,
            CultureInfo.InvariantCulture, out max) || max < min)) return null;
        return (min, max);
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not LevelBandActivation symbol) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal) { "Majik.Core.Effects" };
        var calls = new StringBuilder("static s => s");
        for (var i = 0; i < symbol.Abilities.Count; i++)
        {
            var written = AbilitySource.Write(cardName, i, symbol.Abilities[i], AbilitySource.Writers);
            calls.Append('.').Append(written.Call);
            if (!written.Namespaces.IsDefaultOrEmpty) namespaces.UnionWith(written.Namespaces);
        }
        var (min, max, power, toughness) = symbol.Band;
        return AbilitySourceCall.Needing(
            $"WithLevelBand(new PtEffects.Band({DefinitionLiterals.Number(min)}, {DefinitionLiterals.Number(max)}, "
            + $"{DefinitionLiterals.Number(power)}, {DefinitionLiterals.Number(toughness)}), {calls})", [.. namespaces]);
    }
}
