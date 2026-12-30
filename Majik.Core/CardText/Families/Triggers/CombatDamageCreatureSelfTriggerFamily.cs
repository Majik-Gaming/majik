using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever [this creature] deals combat damage to a creature" (CR 510.2, 603.2).</summary>
public sealed class CombatDamageCreatureSelfTriggerFamily : INodeFamily<TriggerDef.CombatDamageCreatureSelf>
{
    private const string Prefix = "Whenever ";
    private const string Words = " deals combat damage to a creature";

    public string Id => "trigger.combat-damage-creature-self";

    public NodeKind Kind => NodeKind.Trigger;

    public Type NodeType => typeof(TriggerDef.CombatDamageCreatureSelf);

    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.1", "CR 603.2", "CR 510.2");

    public TriggerDef.CombatDamageCreatureSelf? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || !text.EndsWith(Words, StringComparison.Ordinal)
            || text.Length <= Prefix.Length + Words.Length) return null;
        var self = text[Prefix.Length..^Words.Length];
        return self != WholeLineFamily.OwnName && SelfReference.IsWholeReference(self, phrase.Card) ? new(self) : null;
    }

    public string Render(TriggerDef.CombatDamageCreatureSelf node, IRenderer renderer) =>
        $"{Prefix}{node.PrintedReference ?? SelfReference.Mark}{Words}";
}
