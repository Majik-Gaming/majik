using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 614.12c, 607.2m. One entry choice links two independent triggered abilities.</summary>
public sealed class LinkedAnchorTriggerFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string FamilyName = "linked-anchor-trigger";
    private const string Partition = "khans-upkeep-exile;dragons-creature-leaves-damage";
    private const string Enchantment = "this enchantment";
    private const string Header = "As " + Enchantment + " enters, choose Khans or Dragons.";
    private const string Exile = "• Khans — At the beginning of your upkeep, exile the top card of your library. Until end of turn, you may play that card.";
    private const string Damage = "• Dragons — Whenever a creature you control leaves the battlefield, ";
    private const string AnyTarget = "any target";

    public LinkedAnchorTriggerFamily() : base(FamilyName, "CR 607.2m", "CR 614.12c", "CR 603.6c", "CR 603.10a", "CR 115.4")
    {
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349059512" };
    }

    protected override bool ReadsAnchoredChoices => true;

    protected override string SelfOf(CardEntity? card) => Enchantment;

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed is not { Face: null, IsAnchoredChoice: true }
            || card.Layout is not (null or "normal") || card.Faces.Count != 0
            || !LineText.HasOneFace(card) || !LineText.IsA(card, "Enchantment")
            || printed.Parts is not [var header, var first, var second]
            || header.Text != Header || first.Text != Exile
            || first.Section is not { Kind: SectionKind.Anchor, Label: nameof(EntryAnchor.Khans) }
            || second.Section is not { Kind: SectionKind.Anchor, Label: nameof(EntryAnchor.Dragons) })
            return null;
        var reading = new LineReading(FamilyName, Partition, Enchantment);
        return PrintLine(reading) == text ? reading : null;
    }

    protected override string? PrintLine(LineReading reading) => Defines(reading)
        ? $"{Header} {Exile} {Damage}{FixedDamagePhrase.Print(Enchantment, "1", AnyTarget)}"
        : null;

    private static bool Defines(LineReading reading) =>
        reading is { Family: FamilyName, Parameters: Partition, Self: Enchantment, Rest: null };

    private static readonly LinkedAnchorTriggersDef Frame = new(
        EntryAnchor.Khans, new TriggeredAbilityDef(new TriggerDef.YourStep(StepStateType.Upkeep), new EffectDef.ExileTopForPlay(1)),
        EntryAnchor.Dragons, new TriggeredAbilityDef(new TriggerDef.ControlledCreatureLeaves(),
            new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(1)) { PrintedSource = Enchantment },
            Seq.Of(TargetSpec.AnyTarget())));

    public override Seq<AbilityDef>? Define(LineReading reading) => Defines(reading) ? Seq.Of<AbilityDef>(Frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability != Frame) return null;
        var writer = new DefinitionSourceWriter(cardName);
        var first = TriggeredLineFamily.SourceOf(Frame.FirstTrigger, writer);
        var source = writer.Self(Enchantment);
        return AbilitySourceCall.Needing(
            $"WithAbility(new LinkedAnchorTriggersDef(EntryAnchor.Khans, {first},\n" +
            "            EntryAnchor.Dragons, new TriggeredAbilityDef(new TriggerDef.ControlledCreatureLeaves(),\n" +
            $"                new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(1)) {{ PrintedSource = {source} }},\n" +
            "                Seq.Of(TargetSpec.AnyTarget()))))",
            [.. writer.Namespaces, "Majik.Core.Targeting"]);
    }
}
