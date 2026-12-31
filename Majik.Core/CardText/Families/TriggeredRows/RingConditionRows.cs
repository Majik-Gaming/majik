using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class NoRingBearerRow : TriggerConditionRow
{
    internal override string Id => "no-ring-bearer";
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.NoRingBearer;
}

internal sealed class OtherRingBearerRow : TriggerConditionRow
{
    internal override string Id => "chose-other-ring-bearer";
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.ChoseOtherRingBearer;
    internal override TriggerOffer Needs(ConditionDef condition) => TriggerOffer.RingChoice;
}

public sealed class NoRingBearerFamily : INodeFamily<ConditionDef.NoRingBearer>
{
    private const string Words = "You don't control a Ring-bearer";
    public string Id => "condition.no-ring-bearer";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.NoRingBearer);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.4", "CR 701.54e");
    public ConditionDef.NoRingBearer? Read(Phrase phrase, IGrammar grammar) => phrase.Text == Words ? new() : null;
    public string Render(ConditionDef.NoRingBearer node, IRenderer renderer) => Words;
}

public sealed class OtherRingBearerFamily : INodeFamily<ConditionDef.ChoseOtherRingBearer>
{
    private const string Head = "You chose a creature other than ";
    private const string Tail = " as your Ring-bearer";
    public string Id => "condition.chose-other-ring-bearer";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.ChoseOtherRingBearer);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 400.7", "CR 603.4", "CR 701.54a");

    public ConditionDef.ChoseOtherRingBearer? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith(Head, StringComparison.Ordinal) || !phrase.Text.EndsWith(Tail, StringComparison.Ordinal))
            return null;
        var self = phrase.Text[Head.Length..^Tail.Length];
        return SelfReference.IsWholeReference(self, phrase.Card) ? new(self) : null;
    }

    public string Render(ConditionDef.ChoseOtherRingBearer node, IRenderer renderer) => Head + node.Self + Tail;
}

/// <summary>CR 603.4 and 700.4. The end step counts deaths by their last controller.</summary>
internal sealed class OwnCreatureDiedRow : TriggerConditionRow
{
    internal override string Id => "own-creature-died";
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.CountAtLeast
    {
        Negated: false, Minimum: 1, Count: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.YourCreatureDeaths },
    };
    internal override bool AcceptsInstruction(EffectDef effect) => effect is
        EffectDef.KeywordAction { Action: KeywordActionKind.Tempt } or EffectDef.Draw;
}
