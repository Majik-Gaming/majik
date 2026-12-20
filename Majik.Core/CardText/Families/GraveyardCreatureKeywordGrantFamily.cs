using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>The whole graveyard wording that gives creatures haste while the owner controls a Mountain.</summary>
public sealed class GraveyardCreatureKeywordGrantFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "graveyard-creature-keyword-grant";
    private const string Printed = "As long as this card is in your graveyard and you control a Mountain, creatures you control have haste.";
    private static readonly LineReading Reading = new(FamilyName, "Mountain,Haste");
    private static readonly GraveyardCreatureKeywordGrantDef Grant = new(CardSubtype.Mountain, "Haste");

    public GraveyardCreatureKeywordGrantFamily() : base(FamilyName, "CR 109.5", "CR 113.6b", "CR 305.6",
        "CR 611.3a", "CR 613.1f", "CR 702.10") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349190919" };

    protected override LineReading? ReadPrintedLine(PrintedLine line, CardEntity card, string text) =>
        text == Printed && line.Face is null && card.Faces.Count == 0 && LineText.HasOneFace(card)
            && LineText.IsA(card, "Creature") ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Printed : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading == Reading ? Seq.Of<AbilityDef>(Grant) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability == Grant
            ? AbilitySourceCall.Needing("WithAbility(new GraveyardCreatureKeywordGrantDef(CardSubtype.Mountain, \"Haste\"))",
                "Majik.Core.Cards.Types")
            : null;
}
