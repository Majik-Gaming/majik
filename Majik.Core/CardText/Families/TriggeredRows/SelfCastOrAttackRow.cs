using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>One ability that operates as a spell on the stack and as an attacking permanent (CR 113.6k, 508.3a).</summary>
internal sealed class SelfCastOrAttackRow : WatchedTriggerEventRow<TriggerDef.CastOrAttacksSelf>
{
    internal override string Id => "self-cast-or-attack";
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.None;
    internal override bool AcceptsPair(TriggerDef trigger, EffectDef effect) =>
        effect is EffectDef.PutCounters { Who: Affected.Each { Filter: ZoneSelector { Filter: var filter } } }
        && LiveColorlessGroup(filter);

    private static bool LiveColorlessGroup(ObjectFilter filter) => filter == TargetPhraseFamily.Colorless
        || filter is ObjectFilter.And(var left, var right) && (LiveColorlessGroup(left) || LiveColorlessGroup(right));
    internal override IEnumerable<TriggerDef> Examples => [new TriggerDef.CastOrAttacksSelf()];

    protected override string SourceIn(TriggerDef.CastOrAttacksSelf trigger, DefinitionSourceWriter writer) =>
        "new TriggerDef.CastOrAttacksSelf()";
}

public sealed class SelfCastOrAttackTriggerFamily : INodeFamily<TriggerDef.CastOrAttacksSelf>
{
    internal const string Head = "When you cast this spell and whenever this creature attacks";

    public string Id => "trigger.self-cast-or-attack";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.CastOrAttacksSelf);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 113.6k", "CR 508.3a", "CR 601.2i", "CR 603.2");

    public TriggerDef.CastOrAttacksSelf? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Head ? new() : null;
    public string Render(TriggerDef.CastOrAttacksSelf node, IRenderer renderer) => Head;
}
