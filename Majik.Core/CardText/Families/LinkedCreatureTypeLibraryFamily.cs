using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.StateMachine;

namespace Majik.Core.CardText.Families;

/// <summary>CR 614.12, 607.2d, 601.2f, 608.2c. An artifact's entry choice links a creature discount
/// and a private upkeep look with an optional reveal.</summary>
public sealed class LinkedCreatureTypeLibraryFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "linked-creature-type-library";

    internal const string ChooseType = "As this artifact enters, choose a creature type.";
    internal const string ReduceCost = "Creature spells you cast of the chosen type cost {1} less to cast.";
    internal const string Look = "At the beginning of your upkeep, look at the top card of your library. "
        + "If it's a creature card of the chosen type, you may reveal it and put it into your hand.";

    private const string Choice = "choose-type";
    private const string Discount = "creature-discount";
    private const string Upkeep = "upkeep-look";

    private static readonly AsEntersChoiceDef Setter = new();
    private static readonly CostModifierDef Reduction = new(ModifierLifetime.Battlefield, AffectedCaster.Controller,
        CostCondition.Always, CostOperation.Reduce, 1, new CostSpellFilter.CreatureOfChosenType());
    private static readonly TriggeredAbilityDef TopLook = new(new TriggerDef.YourStep(StepStateType.Upkeep),
        new EffectDef.LookAtTopForChosenCreatureType());

    public LinkedCreatureTypeLibraryFamily() : base(FamilyName, "CR 205.3m", "CR 607.2d", "CR 614.12", "CR 601.2f",
        "CR 608.2c", "CR 701.20")
    {
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349453094" };
    }

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        var part = text switch { ChooseType => Choice, ReduceCost => Discount, Look => Upkeep, _ => null };
        if (part is null || printed.Face is not null || !LineText.IsA(card, "Artifact") || !LineText.HasOneFace(card)
            || card is not { Faces.Count: 0, Layout: null or "normal" }) return null;

        var lines = PrintedLines.Of(card).Where(LineText.IsUnconditional).ToArray();
        // The three instructions must share one ordinary, unambiguous entry choice on the face.
        return lines.Count(line => line.Text.EndsWith("enters, choose a creature type.", StringComparison.Ordinal)) == 1
            && lines.Any(line => line.Text == ChooseType)
            && lines.Any(line => line.Text == ReduceCost)
            && lines.Any(line => line.Text == Look)
            ? new LineReading(FamilyName, part) : null;
    }

    protected override string? PrintLine(LineReading reading) => reading switch
    {
        { Family: FamilyName, Parameters: Choice, Self: null, Rest: null } => ChooseType,
        { Family: FamilyName, Parameters: Discount, Self: null, Rest: null } => ReduceCost,
        { Family: FamilyName, Parameters: Upkeep, Self: null, Rest: null } => Look,
        _ => null,
    };

    public override Seq<AbilityDef>? Define(LineReading reading) => PrintLine(reading) switch
    {
        ChooseType => Seq.Of<AbilityDef>(Setter),
        ReduceCost => Seq.Of<AbilityDef>(Reduction),
        Look => Seq.Of<AbilityDef>(TopLook),
        _ => null,
    };

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability == Setter) return new AbilitySourceCall("WithAbility(new AsEntersChoiceDef())");
        if (ability == Reduction)
            return new AbilitySourceCall(
                "WithAbility(new CostModifierDef(ModifierLifetime.Battlefield, AffectedCaster.Controller, CostCondition.Always, "
                + "CostOperation.Reduce, 1, new CostSpellFilter.CreatureOfChosenType()))");
        if (ability != TopLook) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(TopLook, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }
}
