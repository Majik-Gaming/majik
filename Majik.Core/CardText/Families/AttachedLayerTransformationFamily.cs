using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 205.1, 613.6, 613.7e: one ability changes the attached permanent in each applicable layer.</summary>
public sealed class AttachedLayerTransformationFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "attached-layer-transformation";
    private const string Parameter = "green-elk-3-3";
    private const string Text = "Enchanted creature loses all abilities and is a green Elk creature with base power and toughness 3/3.";

    public AttachedLayerTransformationFamily()
        : base(FamilyName, "CR 205.1a", "CR 205.1b", "CR 303.4", "CR 613.1d", "CR 613.1e", "CR 613.1f", "CR 613.4b", "CR 613.6", "CR 613.7e") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=360843916" };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (!StaticClause.StartsAttachedTransform(printed.Text) && !printed.Text.Contains(StaticClause.WordDash, StringComparison.Ordinal))
            return null;
        if (printed.Face is not null || card.Faces.Count != 0 || card.Layout is not ("normal" or null)
            || !LineText.HasOneFace(card)) return null;
        var line = LineText.Bare(text);
        if (!StaticClause.TryStripLabel(line, out var content, out _)
            || !StaticClause.StartsAttachedTransform(content)) return null;
        var types = TypeLineParser.Parse(card.TypeLine);
        if (content.StartsWith("Equipped ", StringComparison.Ordinal))
        {
            if (!types.Types.Contains(CardType.Artifact) || !types.Subtypes.Contains(CardSubtype.Equipment)) return null;
        }
        else if (!types.Types.Contains(CardType.Enchantment) || !types.Subtypes.Contains(CardSubtype.Aura)
            || !PrintedLines.Of(card).Any(line => LineText.IsUnconditional(line) && AllowsSubject(line.Text, content)))
            return null;
        var reading = new LineReading(Name, line == Text ? Parameter : line.Replace(",", "%2C", StringComparison.Ordinal));
        return Define(reading) is not null ? reading : null;
    }

    private static bool AllowsSubject(string enchant, string content) =>
        enchant.StartsWith(EnchantCreatureFamily.Keyword, StringComparison.Ordinal)
            && enchant != "Enchant creature card in a graveyard"
        || enchant is "Enchant artifact or creature" or "Enchant permanent"
            && !content.StartsWith("Enchanted creature ", StringComparison.Ordinal);

    private static string? Printed(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null }
            ? reading.Parameters == Parameter ? Text : reading.Parameters.Replace("%2C", ",", StringComparison.Ordinal)
            : null;

    protected override string? PrintLine(LineReading reading) => Define(reading) is not null ? Printed(reading) : null;

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (Printed(reading) is not { } text || !StaticClause.TryStripLabel(text, out var content, out _)
            || StaticClause.AttachedTransformSubject(content, out var body) is not { } subject
            || StaticClause.ReadTransformParts(body) is not { } parts) return null;
        // The established artifact animation owns this shape (and its existing citations).
        if (parts is [LayerPart.Type { Change: TypeChange.AddTypes { Types: [CardType.Creature] } }, LayerPart.PtSet])
            return null;
        var rules = parts.OfType<LayerPart.Rule>().Select(part => part.Change).ToArray();
        if (rules is [RuleChange.Goad])
            return Seq.Of<AbilityDef>(RuleEffects.StaticGoad(subject, Seq.Of(parts.Where(part => part is not LayerPart.Rule).ToArray())));
        if (rules.Any(rule => rule is RuleChange.Goad)) return null;
        if (rules.Length != 0)
            return Seq.Of<AbilityDef>(new RuleEffects.StaticCombatRule(subject, Seq.Of(rules),
                Seq.Of(parts.Where(part => part is not LayerPart.Rule).ToArray())));
        return Seq.Of<AbilityDef>(new AbilityDef.Static(ContinuousEffectDef.Of(subject, parts)));
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        var stats = ability switch
        {
            AbilityDef.Static { Effect.Affects: AttachedToSelector } frame when frame == new AbilityDef.Static(frame.Effect)
                => frame.Effect,
            RuleEffects.StaticCombatRule { Affects: AttachedToSelector } rule when rule.Characteristics.Count > 0
                => ContinuousEffectDef.Of(rule.Affects, [.. rule.Characteristics]),
            RuleEffects.GoadDesignation { Definition.Affects: AttachedToSelector } goad when goad.Characteristics.Count > 0
                => ContinuousEffectDef.Of(goad.Definition.Affects, [.. goad.Characteristics]),
            _ => null,
        };
        if (stats is null || stats.Duration != DurationDef.WhileAbilityExists
            || !stats.Parts.Any(part => part is LayerPart.Color or LayerPart.Type or LayerPart.PtSet
                or LayerPart.Abilities { Change: AbilityChange.RemoveAllAbilities or AbilityChange.RemoveKeywordAbility })
            || stats.Parts is [LayerPart.Type { Change: TypeChange.SetLandSubtypes }, ..]
                or [LayerPart.Type { Change: TypeChange.AddTypes { Types: [CardType.Creature] } }, LayerPart.PtSet])
            return null;
        var selector = stats.Affects == Selector.AttachedTo ? "Selector.AttachedTo"
            : stats.Affects == Selector.AttachedToMatching(ObjectFilter.Is(CardType.Creature))
                ? "Selector.AttachedToMatching(ObjectFilter.Is(CardType.Creature))" : null;
        var parts = stats.Parts.Select(StaticClause.TransformPartSource).ToArray();
        if (selector is null || parts.Any(part => part is null)) return null;

        var calls = string.Join(",\n            ", parts);
        var ruleText = ability is RuleEffects.StaticCombatRule combat
            ? combat.Changes.Select(change => change is RuleChange.CantAttack or RuleChange.CantBlock
                ? $"new RuleChange.{change.GetType().Name}()" : null).ToArray()
            : [];
        if (ruleText.Any(rule => rule is null)) return null;
        var call = ability is RuleEffects.GoadDesignation
            ? $"WithAbility(RuleEffects.StaticGoad({selector}, Seq.Of<LayerPart>(\n            {calls})))"
            : ruleText.Length == 0
            ? $"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of({selector},\n            {calls})))"
            : $"WithAbility(new RuleEffects.StaticCombatRule({selector}, Seq.Of<RuleChange>({string.Join(", ", ruleText)}),"
                + $" Seq.Of<LayerPart>(\n            {calls})))";
        return AbilitySourceCall.Needing(call, "Majik.Core.Layers", "Majik.Core.Targeting", "Majik.Core.Cards.Types",
            "Majik.Core.ValueObjects", "Majik.Core.Effects");
    }
}
