using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>Whole printed abilities that reduce the generic cost of a spell (CR 601.2f).</summary>
public sealed partial class CostModifierFamily : INodeFamily<CostModifierDef>
{
    [GeneratedRegex(@"\A(?:(?<filter>[A-Z][A-Za-z ]*) spells you cast cost|Each spell you cast that's (?<colors>[a-z ]+) costs) \{(?<amount>[1-9][0-9]*)\} less to cast\.\z")]
    private static partial Regex Printed();

    public string Id => "frame.cost-modifier";
    public NodeKind Kind => NodeKind.Ability;
    public Type NodeType => typeof(CostModifierDef);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 109.5", "CR 118.7", "CR 601.2f", "CR 702.41", "CR 702.125"], Item = "Majik-Gaming/majik#5649", Form = ProofForm.PerCardGames,
    };

    public CostModifierDef? Read(Phrase phrase, IGrammar grammar) => ReadClause(phrase.Text);

    private static CostModifierDef? ReadClause(string line)
    {
        if ((ReadZoneReduction(line) ?? ReadSpellReduction(line)) is { } self) return self;
        var match = Printed().Match(line);
        if (!match.Success || !int.TryParse(match.Groups["amount"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var amount))
            return null;
        var colors = match.Groups["colors"];
        var filter = ParseFilter(colors.Success ? colors.Value : match.Groups["filter"].Value, colorsOnly: colors.Success);
        return filter is null ? null : new(ModifierLifetime.Battlefield, AffectedCaster.Controller,
            CostCondition.Always, CostOperation.Reduce, amount, filter) { EachSpell = colors.Success };
    }

    // The factory migration builds each immutable frame once, alongside the other printed wiring.
    internal static CostModifierDef ReadPrinted(int paragraph, string line) =>
        (ReadClause(line) ?? throw new InvalidOperationException($"Unsupported cost modifier: {line}"))
        with { SourceParagraph = new FaceParagraph(paragraph, line) };

    internal static void Materialize(Card card, CostModifierDef frame) =>
        frame.Materialize(new FrameBuildContext(card, faceOrdinal: 0) { SourceParagraph = frame.SourceParagraph });

    private static CostSpellFilter? ParseFilter(string text, bool colorsOnly)
    {
        var join = text.IndexOf(" or ", StringComparison.Ordinal);
        var and = text.IndexOf(" and ", StringComparison.Ordinal);
        if (and >= 0 && (colorsOnly || join >= 0)) return null;
        var usesAnd = and >= 0;
        if (usesAnd) join = and;
        if (join >= 0)
        {
            var left = ReadAtom(text[..join], colorsOnly);
            var right = ParseFilter(text[(join + (usesAnd ? 5 : 4))..], colorsOnly);
            return left is null || right is null or CostSpellFilter.Both ? null : new CostSpellFilter.Either(left, right, usesAnd);
        }
        return ParseIntersection(text, colorsOnly);
    }

    private static CostSpellFilter? ParseIntersection(string text, bool colorsOnly)
    {
        CostSpellFilter? filter = null;
        foreach (var word in text.Split(' '))
        {
            var atom = ReadAtom(word, colorsOnly);
            if (atom is null) return null;
            if (colorsOnly && filter is not null) return null;
            filter = filter is null ? atom : new CostSpellFilter.Both(filter, atom);
        }
        return filter;
    }

    private static CostSpellFilter? ReadAtom(string word, bool colorsOnly)
    {
        var except = !colorsOnly && word.StartsWith("non", StringComparison.OrdinalIgnoreCase);
        var atom = ReadCharacteristic(except ? word[3..] : word, colorsOnly);
        return except && atom is not null ? new CostSpellFilter.Except(atom) : atom;
    }

    private static CostSpellFilter? ReadCharacteristic(string name, bool colorsOnly)
    {
        if (Enum.TryParse<ManaColor>(name, ignoreCase: true, out var color) && Enum.IsDefined(color)
            && color != ManaColor.Generic)
            return new CostSpellFilter.Color(color);
        if (colorsOnly) return null;
        if (Enum.TryParse<CardType>(name, ignoreCase: true, out var type) && Enum.IsDefined(type))
            return new CostSpellFilter.Type(type);
        return Enum.TryParse<CardSubtype>(name, ignoreCase: true, out var subtype) && Enum.IsDefined(subtype)
            ? new CostSpellFilter.Subtype(subtype) : null;
    }

    public string Render(CostModifierDef node, IRenderer renderer)
    {
        if (node is { Lifetime: ModifierLifetime.ThisSpell, Amount: not null })
        {
            if (RenderZoneReduction(node) is { } zone) return zone;
            if (node.Amount is CostZoneAmount { Zone: ZoneType.Battlefield, AtLeast: null } board)
                return RenderSpellReduction(node, board);
        }
        if (node is not { Lifetime: ModifierLifetime.Battlefield, Caster: AffectedCaster.Controller,
                Condition: CostCondition.Always, Operation: CostOperation.Reduce, Filter: { } filter, Generic: > 0 })
            throw new InvalidOperationException($"Unsupported cost modifier: {node}");
        var words = Print(filter);
        var prefix = node.EachSpell ? $"Each spell you cast that's {words} costs"
            : $"{char.ToUpperInvariant(words[0])}{words[1..]} spells you cast cost";
        return $"{prefix} {{{node.Generic.ToString(CultureInfo.InvariantCulture)}}} less to cast.";
    }

    private static string Print(CostSpellFilter filter) => filter switch
    {
        CostSpellFilter.Type type => type.Value.ToString().ToLowerInvariant(),
        CostSpellFilter.Subtype subtype => subtype.Value.ToString(),
        CostSpellFilter.Color color => color.Value.ToString().ToLowerInvariant(),
        CostSpellFilter.Except exception => "non" + Print(exception.Filter),
        CostSpellFilter.Both both => $"{Print(both.Left)} {Print(both.Right)}",
        CostSpellFilter.Either either => $"{Print(either.Left)} {(either.UsesAnd ? "and" : "or")} {Print(either.Right)}",
        _ => throw new InvalidOperationException($"Unsupported spell filter: {filter}"),
    };
}
