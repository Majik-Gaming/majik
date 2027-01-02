using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A live group's base size, types or colors. CR 613.6: one ability, even
/// when the size is printed before the type. A land clause keeps its subject, whether it sets or adds the types,
/// and the basic types it names (CR 305.7).
/// </summary>
public sealed partial class StaticBaseAndTypeFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "static-base-and-type";

    public StaticBaseAndTypeFamily() : base(FamilyName, "CR 109.5", "CR 205.1b", "CR 305.6", "CR 305.7",
        "CR 611.3a", "CR 613.1d", "CR 613.4b", "CR 613.6", "CR 613.8") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985938" };

    internal const string AllColorsText = "Each nonland permanent you control is all colors.";
    private const string AllColorsCitation = "your nonland permanents all colors";
    private static readonly ObjectFilter YourNonlands = !ObjectFilter.Is(CardType.Land) & ObjectFilter.YouControl;
    private static readonly AbilityDef.Static YourNonlandsAreAllColors =
        new(ContinuousEffectDef.Of(Selector.Permanents(YourNonlands), ColorEffects.SetAllColors));

    private static bool ReadsAllColors(LineReading reading) =>
        reading is { Family: FamilyName, Parameters: AllColorsCitation, Self: null, Rest: null };

    private const string Base = "have base power and toughness ";
    private static readonly Regex Printed = new(
        @"^(?<group>.+?) (?:have base power and toughness (?<pt>[0-9]+/[0-9]+)(?: and )?)?"
        + @"(?:are (?<types>[A-Za-z]+) in addition to their other (?<kind>creature )?types)?\.$",
        RegexOptions.CultureInvariant);
    private static readonly Regex Citation = new(
        @"^(?<group>[A-Za-z_'-]+) (?:-|(?<p>[0-9]+)/(?<t>[0-9]+))(?: (?<type>[A-Za-z]+)(?<kind> creature)?)?$",
        RegexOptions.CultureInvariant);

    private sealed record Change(ObjectFilter Group, (int Power, int Toughness)? Size, CardSubtype? Type, bool Creature);

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (StartsLandClause(text)) return ReadLand(printed, card, text);
        if (text != AllColorsText && !text.Contains(Base, StringComparison.Ordinal) && !text.Contains("in addition to their other", StringComparison.Ordinal))
            return null;
        if (printed.Face is not null || card.Faces.Count != 0 || card.Layout is not ("normal" or null)
            || !LineText.HasOneFace(card) || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;
        if (text == AllColorsText) return new(Name, AllColorsCitation);
        var line = LineText.Bare(text);
        if (Printed.Match(line) is not { Success: true } match) return ReadLinkedGroup(line);
        var size = match.Groups["pt"].Success ? match.Groups["pt"].Value : "-";
        var parameters = $"{match.Groups["group"].Value.Replace(' ', '_')} {size}";
        if (match.Groups["types"].Success)
        {
            var plural = match.Groups["types"].Value;
            if ((plural == "Heroes" ? CardSubtype.Hero : AffectedGroupFamily.SubtypeByPlural(plural)) is not { } type)
                return null;
            parameters += $" {type}" + (match.Groups["kind"].Success ? " creature" : "");
        }
        var reading = new LineReading(Name, parameters);
        return PrintLine(reading) == line ? reading : ReadLinkedGroup(line);
    }

    // This plural is a granted type. Accepting it as a subject in the shared grammar would
    // also claim unrelated trigger and spell groups that have no game for that subject yet.
    internal static string AddedTypePlural(CardSubtype type) =>
        type == CardSubtype.Hero ? "Heroes" : AffectedGroupFamily.Plural(type);

    private static Change? Parse(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: null, Rest: null }
            || Citation.Match(reading.Parameters) is not { Success: true } match) return null;
        var words = match.Groups["group"].Value.Replace('_', ' ');
        if (Group(words) is not { } group || Words(group) != words) return null;
        (int, int)? size = null;
        if (match.Groups["p"].Success)
        {
            if (!Number(match.Groups["p"].Value, out var power) || !Number(match.Groups["t"].Value, out var toughness)) return null;
            size = (power, toughness);
        }
        CardSubtype? type = null;
        if (match.Groups["type"].Success)
        {
            if (!Enum.TryParse<CardSubtype>(match.Groups["type"].Value, out var subtype)
                || !CreatureTypes.IsCreatureType(subtype)) return null;
            type = subtype;
        }
        return size is null && type is null ? null : new(group, size, type, match.Groups["kind"].Success);

        static bool Number(string word, out int n) => int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out n)
            && DefinitionLiterals.Number(n) == word;
    }

    // The shared group grammar also spells the negative subtype modifier used for entering permanents.
    // Ownership (CR 108.3) and commander designation (CR 903.3) are independent of control.
    private static readonly ObjectFilter Creatures = ObjectFilter.Is(CardType.Creature);
    private static readonly ObjectFilter Borrowed = Creatures & ObjectFilter.YouControl & !ObjectFilter.OwnedByYou;

    private static ObjectFilter? Group(string words) => words switch
    {
        "Creatures you control but don't own" => Borrowed,
        _ => AffectedGroupFamily.ReadDeclarationGroup(words)?.Filter
            ?? AffectedGroupFamily.ReadEnteringGroup(words, each: false),
    };

    private static string? Words(ObjectFilter group)
    {
        if (AffectedGroupFamily.IsOwnedCommanderGroup(group)) return AffectedGroupFamily.OwnedCommanderWords;
        if (group == Borrowed) return "Creatures you control but don't own";
        return group switch
        {
            ObjectFilter.HasCardType { Type: CardType.Creature } => AffectedGroupFamily.PrintEnteringGroup(group, false),
            ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Creature },
                ObjectFilter.Not(ObjectFilter.HasCardSubtype(var excluded))) when CreatureTypes.IsCreatureType(excluded)
                => AffectedGroupFamily.PrintEnteringGroup(group, false),
            ObjectFilter.And(var noun, ObjectFilter.ControlledByYou or ObjectFilter.NotTheSource)
                when noun == Creatures || noun == (Creatures & ObjectFilter.YouControl)
                    || noun is ObjectFilter.And(ObjectFilter.HasCardSubtype(var subtype), ObjectFilter.ControlledByYou)
                        && CreatureTypes.IsCreatureType(subtype) => AffectedGroupFamily.PrintEnteringGroup(group, false),
            _ => null,
        };
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (ReadsAllColors(reading)) return AllColorsText;
        if (ParseLand(reading) is { } land) return land.Text();
        if (ParseLinkedGroup(reading) is { } linked) return linked.Text;
        if (Parse(reading) is not { } change) return null;
        List<string> clauses = [];
        if (change.Size is { } size)
            clauses.Add($"{Base}{DefinitionLiterals.Number(size.Power)}/{DefinitionLiterals.Number(size.Toughness)}");
        if (change.Type is { } type)
            clauses.Add($"are {AddedTypePlural(type)} in addition to their other {(change.Creature ? "creature " : "")}types");
        return $"{Words(change.Group)} {string.Join(" and ", clauses)}.";
    }

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (ReadsAllColors(reading)) return Seq.Of<AbilityDef>(YourNonlandsAreAllColors);
        if (ParseLand(reading) is { } land) return Seq.Of<AbilityDef>(land.Define());
        if (ParseLinkedGroup(reading) is { } linked)
            return Seq.Of<AbilityDef>(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents(linked.Group), linked.Parts)));
        if (Parse(reading) is not { } change) return null;
        List<LayerPart> parts = [];
        if (change.Type is { } type) parts.Add(new LayerPart.Type(TypeChange.Add(subtypes: [type])));
        if (change.Size is { } size) parts.Add(new LayerPart.PtSet(PtFormula.Of(size.Power, size.Toughness)));
        return Seq.Of<AbilityDef>(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents(change.Group), [.. parts])));
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not AbilityDef.Static frame || frame != new AbilityDef.Static(frame.Effect)
            || frame.Effect.Duration != DurationDef.WhileAbilityExists) return null;
        if (WriteLand(frame, cardName) is { } land) return land;
        if (frame == YourNonlandsAreAllColors)
        {
            var colorWriter = new DefinitionSourceWriter(cardName);
            var nonlands = colorWriter.Filter(YourNonlands);
            return AbilitySourceCall.Needing($"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents({nonlands}),\n"
                + "            ColorEffects.SetAllColors)))", ["Majik.Core.Effects", "Majik.Core.Layers", .. colorWriter.Namespaces]);
        }
        if (frame.Effect.Affects is not ZoneSelector group || group != Selector.Permanents(group.Filter))
            return null;
        var writer = new DefinitionSourceWriter(cardName);
        if (writer.Filter(group.Filter) is not { } filter) return null;
        if (IsLinkedGroup(frame.Effect.Parts.AsSpan()))
        {
            var linked = frame.Effect.Parts.Select(StaticClause.TransformPartSource).ToArray();
            if (linked.Any(part => part is null)) return null;
            return AbilitySourceCall.Needing($"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents({filter}),\n"
                + $"            {string.Join(",\n            ", linked)})))", ["Majik.Core.Layers", .. writer.Namespaces]);
        }
        if (Words(group.Filter) is not { } words || Group(words) != group.Filter) return null;
        List<string> parts = [];
        var remaining = frame.Effect.Parts.AsSpan();
        if (remaining is [LayerPart.Type { Change: TypeChange.AddTypes([], [var type], []) }, ..])
        {
            if (!CreatureTypes.IsCreatureType(type)) return null;
            parts.Add($"new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.{type}]))");
            remaining = remaining[1..];
        }
        if (remaining is [LayerPart.PtSet { Formula: { Power: Quantity.Constant p, Toughness: Quantity.Constant t } }]
            && p.Value >= 0 && t.Value >= 0)
            parts.Add($"new LayerPart.PtSet(PtFormula.Of({DefinitionLiterals.Number(p.Value)}, {DefinitionLiterals.Number(t.Value)}))");
        else if (!remaining.IsEmpty) return null;
        return AbilitySourceCall.Needing($"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents({filter}),\n"
            + $"            {string.Join(",\n            ", parts)})))", ["Majik.Core.Layers", .. writer.Namespaces]);
    }
}
