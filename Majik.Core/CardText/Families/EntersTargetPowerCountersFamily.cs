using Majik.Core.CardData;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>An enchantment's entry puts one placement of +1/+1 counters on a target creature,
/// using that target's effective power as the placement begins (CR 122.6, 603.3d, 608.2b, 608.2h).</summary>
public sealed class EntersTargetPowerCountersFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "enters-target-power-counters";

    private const string Partition = "enchantment;target-creature-power";

    private static readonly TriggeredAbilityDef Frame = new(
        new TriggerDef.EntersSelf("this enchantment"),
        new EffectDef.PutCountedCounters(new Affected.Target(0), CounterType.PlusOnePlusOne, new QuantityDef.TargetPower(0)),
        Seq.Of(TargetSpec.CreaturePermanent));

    private static readonly Lazy<string> Wording = new(() =>
    {
        var grammar = Grammar.Engine.Start();
        return $"{grammar.Render(NodeKind.Trigger, Frame.When)}, put X +1/+1 counters on "
            + $"{grammar.Render(NodeKind.Filter, Frame.Targets[0])}, where X is that creature's power.";
    });

    public EntersTargetPowerCountersFamily() : base(FamilyName, "CR 107.1b", "CR 122.6", "CR 603.3d", "CR 603.6a", "CR 608.2b", "CR 608.2h")
    {
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348777005" };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text.StartsWith("When this enchantment enters, put X ", StringComparison.Ordinal) && text == Wording.Value
        && card is { Faces.Count: 0, Layout: null or "normal" } && LineText.HasOneFace(card) && LineText.IsA(card, "Enchantment")
        && LineText.UnconditionalParagraph(card, text) is { Face: null }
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
