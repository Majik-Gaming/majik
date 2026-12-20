using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>The complete battlefield ability permitting the current controller to cast green creature spells at instant timing.</summary>
public sealed class GreenCreatureFlashPermissionFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "green-creature-flash-permission";
    private const string Printed = "You may cast green creature spells as though they had flash.";
    private static readonly LineReading Reading = new(FamilyName, "green-creature");

    public GreenCreatureFlashPermissionFamily() : base(FamilyName, "CR 109.5", "CR 117.1a", "CR 601.3", "CR 609.4", "CR 611.3a", "CR 702.8a") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348916011",
            Form = ProofForm.Scenarios,
            Exclusions =
            [
                new(Scenario.LastKnownInformation, "CR 611.3a, 702.8a: only a current battlefield ability permits the cast."),
                new(Scenario.Replacement, "CR 601.3, 609.4, 614.1: the permission changes legal timing and produces no event."),
            ],
        };

    protected override LineReading? ReadPrintedLine(PrintedLine line, CardEntity card, string text) =>
        text == Printed && line.Face is null && card.Faces.Count == 0 && LineText.HasOneFace(card) && LineText.IsA(card, "Creature")
            ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Printed : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading == Reading ? Seq.Of<AbilityDef>(new StaticCreatureFlashPermissionDef(ManaColor.Green)) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is StaticCreatureFlashPermissionDef { Color: ManaColor.Green }
            ? AbilitySourceCall.Needing("WithAbility(new StaticCreatureFlashPermissionDef(ManaColor.Green))", "Majik.Core.ValueObjects")
            : null;
}
