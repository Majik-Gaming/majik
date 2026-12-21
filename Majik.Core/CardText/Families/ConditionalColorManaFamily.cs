using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 605.3b, 608.2h. The whole tap line chooses a color and doubles
/// that color when its controller has a creature of effective power four or more
/// after the tap.</summary>
public sealed class ConditionalColorManaFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "conditional-color-mana";
    internal const string Text = "{T}: Add one mana of any color. If you control a creature with power 4 or greater, add two mana of any one color instead.";
    private const string Parameters = "power-4";
    private static readonly ConditionDef.YouControl Condition = new(
        ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(4));
    private static readonly TapManaDef Frame = new(Seq.Of("{W}", "{U}", "{B}", "{R}", "{G}"), DoubleOutputIf: Condition);

    public ConditionalColorManaFamily() : base(FamilyName, "CR 106.1b", "CR 109.5", "CR 605.3b", "CR 608.2h") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348938992" };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null ? ReadLine(text, card) : null;

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text == Text ? new LineReading(Name, Parameters) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Parameters: Parameters, Self: null, Rest: null } ? Text : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null ? Seq.Of<AbilityDef>(Frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TapManaDef tap || tap != Frame) return null;
        var writer = new DefinitionSourceWriter(cardName);
        var condition = writer.Condition(Condition);
        return condition is null ? null : AbilitySourceCall.Needing(
            $"WithAbility(new TapManaDef(Seq.Of(\"{{W}}\", \"{{U}}\", \"{{B}}\", \"{{R}}\", \"{{G}}\"), DoubleOutputIf: {condition}))",
            [.. writer.Namespaces]);
    }
}
