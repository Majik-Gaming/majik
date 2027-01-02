using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class KickedCastConditionRow : TriggerConditionRow
{
    internal override string Id => "triggering-spell-was-kicked";
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.TriggeringSpellWasKicked;
    internal override bool AcceptsEvent(TriggerDef trigger) => trigger is TriggerDef.SpellCast
    {
        Who: TriggerPlayer.You, Spell: null, Nth: null, SaysWhen: false, KickedOnly: false, PaidPrice: null, ManaValue: null,
        TargetsAtCast: TriggerDef.SpellCast.AnnouncedTargetTest.None,
    };
}

public sealed class KickedCastConditionFamily : INodeFamily<ConditionDef.TriggeringSpellWasKicked>
{
    private const string Printed = "That spell was kicked";

    public string Id => "condition.triggering-spell-was-kicked";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.TriggeringSpellWasKicked);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.4", "CR 702.33d");

    public ConditionDef.TriggeringSpellWasKicked? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Printed ? new() : null;

    public string Render(ConditionDef.TriggeringSpellWasKicked node, IRenderer renderer) => Printed;
}
