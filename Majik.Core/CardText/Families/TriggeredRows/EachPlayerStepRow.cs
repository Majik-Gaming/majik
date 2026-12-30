using Majik.Core.Definitions;
using Majik.Core.StateMachine;

namespace Majik.Core.CardText.Families;

/// <summary>Each player's draw or end step, naming that player for the instruction (CR 504.1–2, 513.1, 603.2b).</summary>
internal sealed class EachPlayerStepRow : WatchedTriggerEventRow<TriggerDef.EachPlayerStep>
{
    internal override string Id => "each-player-step";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent
        | TriggerOffer.Once | TriggerOffer.NewToken
        | (trigger is TriggerDef.EachPlayerStep { Wording: TriggerDef.StepWording.EachPlayers }
            ? TriggerOffer.TurnPlayer | TriggerOffer.Player : TriggerOffer.None);

    internal override IEnumerable<TriggerDef> Examples =>
        [new TriggerDef.EachPlayerStep(StepStateType.Draw), new TriggerDef.EachPlayerStep(StepStateType.End)];

    protected override string SourceIn(TriggerDef.EachPlayerStep step, DefinitionSourceWriter writer) =>
        writer.Using("Majik.Core.StateMachine", $"new TriggerDef.EachPlayerStep(StepStateType.{step.Step})"
            + (step.Wording == TriggerDef.StepWording.EachPlayers ? "" : $" {{ Wording = TriggerDef.StepWording.{step.Wording} }}"));
}

public sealed class EachPlayerStepTriggerFamily : INodeFamily<TriggerDef.EachPlayerStep>
{
    public string Id => "trigger.each-player-step";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.EachPlayerStep);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 504.1", "CR 504.2", "CR 513.1", "CR 603.2b");

    public TriggerDef.EachPlayerStep? Read(Phrase phrase, IGrammar grammar) => phrase.Text switch
    {
        "At the beginning of each player's draw step" => new(StepStateType.Draw),
        "At the beginning of each player's end step" => new(StepStateType.End),
        "At the beginning of the end step" => new(StepStateType.End) { Wording = TriggerDef.StepWording.The },
        "At the beginning of each end step" => new(StepStateType.End) { Wording = TriggerDef.StepWording.Each },
        _ => null,
    };

    public string Render(TriggerDef.EachPlayerStep node, IRenderer renderer) => "At the " + node.Words;
}
