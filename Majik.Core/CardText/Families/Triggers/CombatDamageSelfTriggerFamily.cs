using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever [this creature] deals combat damage to a player" and "to an opponent" (CR 510.2, 603.2): two
/// readings of one record, never one for the other.</summary>
public sealed class CombatDamageSelfTriggerFamily : INodeFamily<TriggerDef.CombatDamageSelf>
{
    private const string Prefix = "Whenever ";
    private const string Verb = " deals combat damage to ";
    private const string Player = "a player";
    private const string Opponent = "an opponent";

    public string Id => "trigger.combat-damage-self";

    public NodeKind Kind => NodeKind.Trigger;

    public Type NodeType => typeof(TriggerDef.CombatDamageSelf);

    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.1", "CR 603.2", "CR 510.2", "CR 102.1");

    public TriggerDef.CombatDamageSelf? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var at = text.IndexOf(Verb, StringComparison.Ordinal);
        if (at <= Prefix.Length) return null;
        var self = text[Prefix.Length..at];
        if (self == WholeLineFamily.OwnName || !SelfReference.IsWholeReference(self, phrase.Card)) return null;
        return text[(at + Verb.Length)..] switch
        {
            Player => new(TriggerPlayer.APlayer, self),
            Opponent => new(TriggerPlayer.AnOpponent, self),
            _ => null,
        };
    }

    public string Render(TriggerDef.CombatDamageSelf node, IRenderer renderer) =>
        $"{Prefix}{node.PrintedReference ?? SelfReference.Mark}{Verb}" +
        (node.To == TriggerPlayer.AnOpponent ? Opponent : Player);
}
