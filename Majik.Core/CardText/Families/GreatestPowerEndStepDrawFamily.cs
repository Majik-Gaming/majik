using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.StateMachine;

namespace Majik.Core.CardText.Families;

/// <summary>A mandatory trigger at the controller's end step. The draw follows a creature's
/// effective power at resolution. Any creature tied for greatest power qualifies (CR 107.1b, 603.4, 608.2c).</summary>
public sealed class GreatestPowerEndStepDrawFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "greatest-power-end-step-draw";

    private const string Partition = "two-cards;greatest-or-tied";

    private static readonly TriggeredAbilityDef Frame = new(
        new TriggerDef.YourStep(StepStateType.End),
        new EffectDef.Conditional(new ConditionDef.YouControlGreatest(CardType.Creature, GreatestMeasure.Power),
            new EffectDef.Draw(QuantityDef.Of(2))));

    private static readonly Lazy<string> Wording = new(() =>
    {
        var grammar = Grammar.Engine.Start();
        var draw = (EffectDef.Draw)((EffectDef.Conditional)Frame.Effect).Then;
        return $"{grammar.Render(NodeKind.Trigger, Frame.When)}, {grammar.Render(NodeKind.Effect, draw)} "
            + "if you control the creature with the greatest power or tied for the greatest power.";
    });

    public GreatestPowerEndStepDrawFamily() : base(FamilyName, "CR 107.1b", "CR 121.2", "CR 513.1", "CR 603.4", "CR 608.2c")
    {
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348777005" };
    }

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        text.StartsWith("At the beginning of your end step, draw ", StringComparison.Ordinal) && text == Wording.Value
        && card is { Faces.Count: 0, Layout: null or "normal" } && LineText.HasOneFace(card) && LineText.IsA(card, "Enchantment")
        && printed.Face is null
            ? new LineReading(Name, Partition) : null;

    private static bool IsPartition(LineReading reading) =>
        reading is { Family: FamilyName, Parameters: Partition, Self: null, Rest: null };

    protected override string? PrintLine(LineReading reading) => IsPartition(reading) ? Wording.Value : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => IsPartition(reading) ? Seq.Of<AbilityDef>(Frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability != Frame) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(Frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }
}
