using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>An intervening condition on the triggering spell's payment (CR 601.2h, 603.4).</summary>
internal sealed class NoManaSpentConditionRow : TriggerConditionRow
{
    internal override string Id => "no-mana-spent-on-cast";
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.NoManaSpentOnTriggeringSpell;
    internal override bool AcceptsEvent(TriggerDef trigger) => trigger is TriggerDef.SpellCast;
    internal override TriggerOffer Needs(ConditionDef condition) => TriggerOffer.CastManaSpent;
}

public sealed class NoManaSpentConditionFamily : INodeFamily<ConditionDef.NoManaSpentOnTriggeringSpell>
{
    internal const string ThatSpell = "No mana was spent to cast that spell";
    internal const string It = "No mana was spent to cast it";

    public string Id => "condition.no-mana-spent-on-cast";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.NoManaSpentOnTriggeringSpell);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 601.2h", "CR 603.4");

    public ConditionDef.NoManaSpentOnTriggeringSpell? Read(Phrase phrase, IGrammar grammar) => phrase.Text switch
    {
        ThatSpell => new(true),
        It => new(false),
        _ => null,
    };

    public string Render(ConditionDef.NoManaSpentOnTriggeringSpell node, IRenderer renderer) =>
        node.NamesThatSpell ? ThatSpell : It;
}
