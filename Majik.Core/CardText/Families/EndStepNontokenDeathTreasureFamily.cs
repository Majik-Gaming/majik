using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;

namespace Majik.Core.CardText.Families;

/// <summary>One Treasure for each nontoken creature that died this turn, counted at resolution.</summary>
public sealed class EndStepNontokenDeathTreasureFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "end-step-nontoken-death-treasure";
    private const string Wording =
        "At the beginning of your end step, create a Treasure token for each nontoken creature that died this turn.";
    private static readonly LineReading Reading = new(FamilyName, "treasure");
    private static readonly TriggeredAbilityDef Frame = new(new TriggerDef.YourStep(StepStateType.End),
        new EffectDef.CreatePredefinedTokens(new QuantityDef.NontokenCreaturesDiedThisTurn(), PredefinedToken.Treasure));

    public EndStepNontokenDeathTreasureFamily() : base(FamilyName, "CR 111.10a", "CR 603.2", "CR 608.2h", "CR 700.4") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349340490" };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null && card.Faces.Count == 0 && LineText.HasOneFace(card) && LineText.IsA(card, "Creature")
        && LineText.Bare(text) == Wording ? Reading : null;

    protected override string? PrintLine(LineReading reading) => reading == Reading ? Wording : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading == Reading ? Seq.Of<AbilityDef>(Frame) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => Frame.Equals(ability) ? Wording : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (!Frame.Equals(ability)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return Frame.Effect.SourceIn(writer) is { } effect
            ? AbilitySourceCall.Needing(
                $"WithAbility(new TriggeredAbilityDef(new TriggerDef.YourStep(StepStateType.End), {effect}))",
                [.. writer.Namespaces, "Majik.Core.StateMachine"])
            : null;
    }
}
