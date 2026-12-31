using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The damage to a player by the attachment's host (CR 120.3, 301.5f, 303.4m, 510.2): "combat" or any, and to
/// a player or to an opponent.</summary>
public sealed class AttachedCombatDamageTriggerFamily : INodeFamily<TriggerDef.AttachedCreatureHitsAPlayer>
{
    private const string Equipped = "equipped creature";
    private const string Enchanted = "enchanted creature";
    private const string Prefix = "Whenever ";

    public string Id => "trigger.attached-creature-hits-a-player";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.AttachedCreatureHitsAPlayer);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 301.5f", "CR 303.4m", "CR 510.2", "CR 603.3a");

    /// <summary>Every shape the family reads and prints.</summary>
    internal static IEnumerable<TriggerDef.AttachedCreatureHitsAPlayer> Events()
    {
        foreach (var attachment in (Attachment[])[Attachment.Equipped, Attachment.Enchanted])
            foreach (var damage in (DealtDamage[])[DealtDamage.Combat, DealtDamage.Any])
                foreach (var damaged in (TriggerPlayer[])[TriggerPlayer.APlayer, TriggerPlayer.AnOpponent])
                    yield return new(attachment, damage, damaged);
        yield return new(Attachment.Equipped, recipient: CombatHitRecipient.PlayerOrBattle);
        yield return new(Attachment.Enchanted, recipient: CombatHitRecipient.DefendingPlayer);
    }

    public TriggerDef.AttachedCreatureHitsAPlayer? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || !text.Contains(" damage to ", StringComparison.Ordinal))
            return null;
        foreach (var candidate in Events())
            if (text == Prefix + WordsOf(candidate)) return candidate;
        return null;
    }

    internal static string WordsOf(TriggerDef.AttachedCreatureHitsAPlayer node) =>
        (node.Attachment == Attachment.Equipped ? Equipped : Enchanted)
        + (node.Damage == DealtDamage.Combat ? " deals combat damage to " : " deals damage to ")
        + (node.Recipient switch
        {
            CombatHitRecipient.DefendingPlayer => "defending player",
            CombatHitRecipient.PlayerOrBattle => "a player or battle",
            _ => node.Damaged == TriggerPlayer.AnOpponent ? "an opponent" : "a player",
        });

    public string Render(TriggerDef.AttachedCreatureHitsAPlayer node, IRenderer renderer) => Prefix + node.Words;
}
