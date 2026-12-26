using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The combat hit to a player by the attachment's host (CR 301.5f, 303.4m, 510.2).</summary>
public sealed class AttachedCombatDamageTriggerFamily : INodeFamily<TriggerDef.AttachedCreatureHitsAPlayer>
{
    internal const string Suffix = " deals combat damage to a player";
    private const string Equipped = "equipped creature";
    private const string Enchanted = "enchanted creature";
    private const string Prefix = "Whenever ";

    public string Id => "trigger.attached-creature-hits-a-player";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.AttachedCreatureHitsAPlayer);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 301.5f", "CR 303.4m", "CR 510.2", "CR 603.3a");

    public TriggerDef.AttachedCreatureHitsAPlayer? Read(Phrase phrase, IGrammar grammar) => phrase.Text switch
    {
        Prefix + Equipped + Suffix => new(Attachment.Equipped),
        Prefix + Enchanted + Suffix => new(Attachment.Enchanted),
        _ => null,
    };

    internal static string Subject(Attachment attachment) => attachment == Attachment.Equipped ? Equipped : Enchanted;

    public string Render(TriggerDef.AttachedCreatureHitsAPlayer node, IRenderer renderer) => Prefix + node.Words;
}
