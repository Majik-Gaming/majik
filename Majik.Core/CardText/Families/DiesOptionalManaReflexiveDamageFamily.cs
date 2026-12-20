using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText;

/// <summary>CR 603.6c, 603.12, 700.4. A death trigger offers variable red payment before any target is announced.</summary>
public sealed class DiesOptionalManaReflexiveDamageFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "dies-optional-mana-reflexive-damage";
    private const string Creature = "this creature";
    private const string Red = "When this creature dies, you may pay any amount of {R}. When you do, it deals that much damage to any target.";
    private static readonly LineReading Reading = new(FamilyName, "red", Creature);

    public DiesOptionalManaReflexiveDamageFamily() : base(FamilyName, "CR 118.2", "CR 118.5", "CR 603.6c", "CR 603.12", "CR 115.4") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349256113" };

    protected override string? SelfOf(CardEntity? card) => card is null ? null : Creature;

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        text == Red && printed.Face is null && LineText.HasOneFace(card) && LineText.IsA(card, "Creature") ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Red : null;

    private static readonly TriggeredAbilityDef Frame = new(new TriggerDef.DiesSelf(Creature),
        new EffectDef.PayAnyColoredManaForReflexiveDamage(ManaColor.Red));

    public override Seq<AbilityDef>? Define(LineReading reading) => reading == Reading ? Seq.Of<AbilityDef>(Frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability == Frame ? AbilitySourceCall.Needing(
            "WithAbility(new TriggeredAbilityDef(new TriggerDef.DiesSelf(\"this creature\"), "
            + "new EffectDef.PayAnyColoredManaForReflexiveDamage(ManaColor.Red)))", "Majik.Core.ValueObjects") : null;
}
