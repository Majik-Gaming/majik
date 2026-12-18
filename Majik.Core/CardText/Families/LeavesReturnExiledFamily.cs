using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A creature's own "When this creature leaves the battlefield, put the exiled card into its owner's hand." (Watcher for
/// Tomorrow, CR 603.6c, 607.2a, 400.7, 109.5): a trigger that looks back at the creature as it left for any zone
/// (<see cref="TriggerDef.LeavesSelf"/>) and puts the card that object exiled (hideaway, CR 702.75a) into its owner's hand
/// (<see cref="EffectDef.ReturnExiledToHand"/>). It reads nothing else about exiled cards: "cards", "each" or a choice are other
/// lines. The parameter is "this".
/// </summary>
public sealed class LeavesReturnExiledFamily : WholeLineFamily, IAbilitySourceWriter
{
    public LeavesReturnExiledFamily() : base("leaves-return-exiled", "CR 603.6c", "CR 607.2a", "CR 400.7") =>
        Info = Info with { Item = "Majik-Gaming/majik#5662" };

    private const string Line = "When ~ leaves the battlefield, put the exiled card into its owner's hand.";

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && LineText.HasOneFace(card) && LineText.IsA(card, "Creature")
        && Normalised(LineText.Bare(text), card) == Line
            ? new LineReading(Name, "this", OwnName) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading.Parameters == "this" && reading.Self == OwnName && reading.Rest is null
            ? Line.Replace("~", OwnName, StringComparison.Ordinal) : null;

    protected override string? SelfOf(CardEntity? card) => card is null ? null : OwnName;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PrintLine(reading) is null ? null : Seq.Of<AbilityDef>(Ability());

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is TriggeredAbilityDef { When: TriggerDef.LeavesSelf, Effect: EffectDef.ReturnExiledToHand, Targets.Count: 0 }
            ? new AbilitySourceCall("WithAbility(new TriggeredAbilityDef(new TriggerDef.LeavesSelf(), new EffectDef.ReturnExiledToHand()))")
            : null;

    /// <summary>The existing triggered frame, on the look-back leaves condition, with the effect that reads the link.</summary>
    public static TriggeredAbilityDef Ability() => new(new TriggerDef.LeavesSelf(), new EffectDef.ReturnExiledToHand());
}
