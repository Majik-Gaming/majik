using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A control state can fire again while it holds. Admit the instruction that removes
/// the source of this state trigger (CR 603.8, 701.21a).</summary>
internal sealed class ControlStateRow : TriggerEventRow
{
    internal override string Id => "control-state";
    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.ControlState;
    internal override bool RoutesThroughWatchedProduct => true;
    internal override bool ReservesRecords => true;
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent;
    internal override bool AcceptsPair(TriggerDef trigger, EffectDef effect) => effect is EffectDef.SacrificeSource;
    internal override bool AcceptsCondition(ConditionDef? condition) => condition is null;
    internal override string? SourceIn(TriggerDef trigger, DefinitionSourceWriter writer) =>
        trigger is TriggerDef.ControlState state && writer.Condition(state.Condition) is { } condition
            ? $"new TriggerDef.ControlState({condition})" : null;
}

public sealed class ControlStateTriggerFamily : INodeFamily<TriggerDef.ControlState>
{
    private const string When = "When ";

    public string Id => "trigger.control-state";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.ControlState);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 109.5", "CR 603.8");

    public TriggerDef.ControlState? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text.StartsWith("When you control ", StringComparison.Ordinal)
        && ConditionPhrases.Condition(phrase.Text[When.Length..], phrase.Card)
            is (ConditionDef.YouControl or ConditionDef.YouControlNone) and var condition
        ? new(condition) : null;

    public string Render(TriggerDef.ControlState node, IRenderer renderer) =>
        When + SliceInfo.Lower(renderer.Render(NodeKind.Condition, node.Condition));

    internal static string WordsOf(TriggerDef.ControlState state) =>
        SliceInfo.Lower(Grammar.Engine.Start(null).Render(NodeKind.Condition, state.Condition));
}
