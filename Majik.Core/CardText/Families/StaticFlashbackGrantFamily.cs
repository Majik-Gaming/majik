using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

public sealed class StaticFlashbackGrantFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "static-flashback-grant";

    private const string Subject = "Each instant and sorcery card in your graveyard has flashback.";
    private const string Always = Subject + " The flashback cost is equal to that card's mana cost.";
    private const string OwnTurn = "During your turn, each instant and sorcery card in your graveyard has flashback."
        + " Its flashback cost is equal to its mana cost.";

    private static readonly LineReading AlwaysReading = new(FamilyName, "always");
    private static readonly LineReading OwnTurnReading = new(FamilyName, "your-turn");
    private static readonly StaticFlashbackGrantDef AlwaysGrant = new();
    private static readonly StaticFlashbackGrantDef OwnTurnGrant = new(DuringYourTurn: true);

    public StaticFlashbackGrantFamily() : base(FamilyName, "CR 109.5", "CR 611.3a", "CR 613.1f", "CR 702.34a") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352984579" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [" in your graveyard has flashback."];

    protected override LineReading? ReadPrintedLine(PrintedLine line, CardEntity card, string text)
    {
        if (line.Face is not null || !LineText.HasOneFace(card)
            || !(LineText.IsA(card, "Creature") || LineText.IsA(card, "Enchantment")
                || LineText.IsA(card, "Artifact") || LineText.IsA(card, "Planeswalker") || LineText.IsA(card, "Land")))
            return null;
        return text switch
        {
            Always => AlwaysReading,
            OwnTurn => OwnTurnReading,
            _ => null,
        };
    }

    protected override string? PrintLine(LineReading reading) =>
        reading == AlwaysReading ? Always : reading == OwnTurnReading ? OwnTurn : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading == AlwaysReading ? Seq.Of<AbilityDef>(AlwaysGrant)
        : reading == OwnTurnReading ? Seq.Of<AbilityDef>(OwnTurnGrant)
        : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is StaticFlashbackGrantDef grant
            ? AbilitySourceCall.Needing(grant.DuringYourTurn
                ? "WithAbility(new StaticFlashbackGrantDef(DuringYourTurn: true))"
                : "WithAbility(new StaticFlashbackGrantDef())")
            : null;
}
