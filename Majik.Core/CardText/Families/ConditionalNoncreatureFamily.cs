using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>A permanent loses its creature type while its printed condition holds (CR 205.3d, 613.1d).
/// Devotion is measured using the controller and mana costs after the first three layers (CR 700.5a).</summary>
public sealed class ConditionalNoncreatureFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "conditional-noncreature";
    private const string Head = "As long as ";
    private const string Tail = " isn't a creature.";
    private const string Devotion = "your devotion to ";
    private const string Below = " is less than ";

    public ConditionalNoncreatureFamily() : base(FamilyName, "CR 205.3d", "CR 613.1d", "CR 614.12", "CR 700.5")
    {
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=359451985" };
    }

    protected override IReadOnlyList<string> RequiredWords { get; } = [Head, Tail];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        var line = LineText.Bare(text);
        if (card is null || !LineText.HasOneFace(card) || !line.StartsWith(Head, StringComparison.Ordinal)
            || !line.EndsWith(Tail, StringComparison.Ordinal)) return null;

        var split = line.LastIndexOf(", ", StringComparison.Ordinal);
        if (split <= Head.Length || split + 2 >= line.Length - Tail.Length) return null;
        var self = line[(split + 2)..^Tail.Length];
        if (!SelfReference.IsWholeReference(self, card)) return null;

        var reading = new LineReading(Name, line[Head.Length..split], Self: self);
        return PrintLine(reading) == line ? reading : null;
    }

    protected override string SelfOf(CardEntity? card) => OwnName;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Family: FamilyName, Self: { } self, Rest: null } && ReadCondition(reading.Parameters) is not null
            ? $"{Head}{reading.Parameters}, {self}{Tail}" : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        ReadCondition(reading.Parameters) is { } condition
            ? Seq.Of<AbilityDef>(new AbilityDef.Static(TypeEffects.NoncreatureRule(condition))) : null;

    private static ObjectFilter? ReadCondition(string text)
    {
        if (!text.StartsWith(Devotion, StringComparison.Ordinal)) return null;
        var split = text.IndexOf(Below, StringComparison.Ordinal);
        if (split <= Devotion.Length) return null;
        var threshold = text[(split + Below.Length)..] switch
        {
            "five" => 5,
            "seven" => 7,
            _ => 0,
        };
        if (threshold == 0) return null;

        return text[Devotion.Length..split].Split(" and ") switch
        {
            [var one] when Color(one) is { } first => ObjectFilter.YourDevotionBelow(threshold, first),
            [var one, var two] when Color(one) is { } first && Color(two) is { } second && first != second
                => ObjectFilter.YourDevotionBelow(threshold, first, second),
            _ => null,
        };
    }

    private static ManaColor? Color(string word) => word switch
    {
        "white" => ManaColor.White,
        "blue" => ManaColor.Blue,
        "black" => ManaColor.Black,
        "red" => ManaColor.Red,
        "green" => ManaColor.Green,
        _ => null,
    };

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not AbilityDef.Static { FunctionsIn: null, CharacteristicDefining: false, Effect: var effect }
            || effect.Affects is not SourceSelector { Filter: ObjectFilter.DevotionBelow condition }
            || effect != TypeEffects.NoncreatureRule(condition)) return null;
        var colors = string.Join(", ", condition.Colors.Select(color => $"ManaColor.{color}"));
        return AbilitySourceCall.Needing(
            $"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.SourceMatching(ObjectFilter.YourDevotionBelow({DefinitionLiterals.Number(condition.Threshold)}, {colors})),\n"
            + "            new LayerPart.Type(TypeChange.Remove(types: [CardType.Creature])))))",
            "Majik.Core.Cards.Types", "Majik.Core.Layers", "Majik.Core.Targeting", "Majik.Core.ValueObjects");
    }
}
