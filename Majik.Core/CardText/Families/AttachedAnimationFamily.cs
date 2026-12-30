using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>An Aura that makes what it enchants a creature (CR 205.1b, 303.4, 613.1d, 613.4b): "Enchanted
/// [artifact|permanent] is a [creature type] creature with base power and toughness N/N in addition to its other types.",
/// one effect in layers 4 and 7b (CR 613.6).</summary>
public sealed partial class AttachedAnimationFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "attached-animation";

    [GeneratedRegex(@"\AEnchanted (?<host>artifact|permanent) is a (?:(?<type>[A-Z][a-z]+) )?creature with base power and toughness "
        + @"(?<p>[1-9][0-9]?|0)/(?<t>[1-9][0-9]?) in addition to its other types\.\z", RegexOptions.CultureInvariant)]
    private static partial Regex Printed();

    public AttachedAnimationFamily()
        : base(FamilyName, "CR 205.1b", "CR 303.4", "CR 613.1d", "CR 613.4b", "CR 613.6") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=362027400" };

    protected override IReadOnlyList<string> RequiredWords => [" creature with base power and toughness ", " in addition to its other types."];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || card.Faces.Count != 0 || card.Layout is not ("normal" or null)
            || !LineText.HasOneFace(card) || Printed().Match(LineText.Bare(text)) is not { Success: true } match
            || !TypeLineParser.Parse(card.TypeLine).Subtypes.Contains(CardSubtype.Aura)) return null;
        var type = match.Groups["type"].Value;
        var reading = new LineReading(Name,
            $"{match.Groups["host"].Value};{type};{match.Groups["p"].Value};{match.Groups["t"].Value}");
        return Frame(reading) is not null ? reading : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (Frame(reading) is null || reading.Parameters.Split(';') is not [var host, var type, var power, var toughness])
            return null;
        var kind = type.Length == 0 ? "" : type + " ";
        return $"Enchanted {host} is a {kind}creature with base power and toughness {power}/{toughness} in addition to its other types.";
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Frame(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private static AbilityDef.Static? Frame(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: null, Rest: null }
            || reading.Parameters.Split(';') is not [("artifact" or "permanent"), var type, var power, var toughness]
            || !int.TryParse(power, NumberStyles.None, CultureInfo.InvariantCulture, out var p)
            || !int.TryParse(toughness, NumberStyles.None, CultureInfo.InvariantCulture, out var t)) return null;
        if (type.Length == 0) return Animation(null, p, t);
        return CreatureTypes.ToSubtype(type) is { } subtype && CreatureTypes.IsCreatureType(subtype)
            && SubtypeNames.Printed(subtype) == type ? Animation(subtype, p, t) : null;
    }

    private static AbilityDef.Static Animation(CardSubtype? subtype, int power, int toughness) => new(ContinuousEffectDef.Of(
        Selector.AttachedTo,
        new LayerPart.Type(TypeChange.Add([CardType.Creature], subtype is { } added ? [added] : null)),
        new LayerPart.PtSet(PtFormula.Of(power, toughness))));

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not AbilityDef.Static { Effect.Parts: [LayerPart.Type { Change: TypeChange.AddTypes added },
                LayerPart.PtSet { Formula: { Power: Quantity.Constant p, Toughness: Quantity.Constant t } }] }
            || added.Subtypes.Length > 1) return null;
        var subtype = added.Subtypes.Length == 0 ? (CardSubtype?)null : added.Subtypes[0];
        if (!ability.Equals(Animation(subtype, (int)p.Value, (int)t.Value))) return null;
        var types = subtype is { } named ? $"[CardType.Creature], [CardSubtype.{named}]" : "[CardType.Creature]";
        return AbilitySourceCall.Needing(
            "WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,\n"
            + $"            new LayerPart.Type(TypeChange.Add({types})),\n"
            + $"            new LayerPart.PtSet(PtFormula.Of({DefinitionLiterals.Number((int)p.Value)}, {DefinitionLiterals.Number((int)t.Value)})))))",
            "Majik.Core.Cards.Types", "Majik.Core.Layers", "Majik.Core.Targeting");
    }
}
