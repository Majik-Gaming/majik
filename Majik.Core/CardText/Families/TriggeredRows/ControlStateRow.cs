using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A state can fire again while it holds. Admit the instructions that end it for the source: sacrificing it, and
/// a new form under an "if" about the form it has (CR 603.4, 603.8, 701.21a).</summary>
internal sealed class ControlStateRow : TriggerEventRow
{
    internal override string Id => "control-state";
    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.ControlState;
    internal override bool RoutesThroughWatchedProduct => true;
    internal override bool ReservesRecords => true;
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent;
    internal override bool AcceptsPair(TriggerDef trigger, EffectDef effect) =>
        effect is EffectDef.SacrificeSource or EffectDef.BecomeForm;
    internal override bool AcceptsCondition(ConditionDef? condition) => condition is null or ConditionDef.SourceCardType;
    internal override string? SourceIn(TriggerDef trigger, DefinitionSourceWriter writer) =>
        trigger is TriggerDef.ControlState state && writer.Condition(state.Condition) is { } condition
            ? $"new TriggerDef.ControlState({condition})" : null;
}

public sealed class ControlStateTriggerFamily : INodeFamily<TriggerDef.ControlState>
{
    private const string When = "When ";

    // Whose state a watchable condition can be about. A "When" head naming none of them is turned down before it is read.
    private static readonly string[] Holders =
        ["you control ", "an opponent controls ", "you have ", "an opponent has ", "a player has "];

    public string Id => "trigger.control-state";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.ControlState);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 109.5", "CR 603.8");

    public TriggerDef.ControlState? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text.StartsWith(When, StringComparison.Ordinal)
        && Holders.Any(holder => phrase.Text.AsSpan(When.Length).StartsWith(holder, StringComparison.Ordinal))
        && ConditionPhrases.Condition(phrase.Text[When.Length..], phrase.Card) is { } condition
        && TriggerDef.ControlState.CanWatch(condition)
        ? new(condition) : null;

    public string Render(TriggerDef.ControlState node, IRenderer renderer) =>
        When + SliceInfo.Lower(renderer.Render(NodeKind.Condition, node.Condition));

    internal static string WordsOf(TriggerDef.ControlState state) =>
        SliceInfo.Lower(Grammar.Engine.Start(null).Render(NodeKind.Condition, state.Condition));
}
