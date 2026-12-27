using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A single attacking creature: a creature subtype the firing controller controls, any player's goaded
/// creature, or the creature this permanent is attached to (CR 301.5f, 303.4m, 508.3a, 603.2, 701.15).</summary>
public sealed class ObjectAttacksTriggerFamily : INodeFamily<TriggerDef.ObjectAttacks>
{
    private const string Whenever = "Whenever ";
    private const string Attacks = " attacks";
    private const string GoadedCreature = "Whenever a goaded creature attacks";

    private const string EquippedCreature = "equipped creature";
    private const string EnchantedCreature = "enchanted creature";

    private static readonly TriggerDef.ObjectAttacks Goaded =
        new(ObjectFilter.Is(CardType.Creature), TriggerPlayer.APlayer, Goaded: true);

    public string Id => "trigger.object-attacks";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.ObjectAttacks);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 109.5", "CR 301.5f", "CR 303.4m", "CR 400.7", "CR 508.3a", "CR 603.2", "CR 603.3a", "CR 701.15");

    public TriggerDef.ObjectAttacks? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (text == GoadedCreature) return Goaded;
        if (text.Length <= Whenever.Length + Attacks.Length || !text.StartsWith(Whenever, StringComparison.Ordinal)
            || !text.EndsWith(Attacks, StringComparison.Ordinal))
            return null;
        var subject = text.AsSpan(Whenever.Length, text.Length - Whenever.Length - Attacks.Length);
        if (subject is EquippedCreature or EnchantedCreature)
            return grammar.Read<Affected.AttachedHost>(NodeKind.Filter, phrase with { Text = subject.ToString() }) is { } host
                ? new TriggerDef.ObjectAttacks(ObjectFilter.Is(CardType.Creature), TriggerPlayer.APlayer) { Host = host }
                : null;
        if (PermanentPhrase.Read(subject.ToString(), phrase.Card)
            is not { Whose: TriggerPlayer.You, Another: false } read || !IsCreatureSubject(read.What)) return null;
        return new TriggerDef.ObjectAttacks(read.What);
    }

    private static bool IsCreatureSubject(ObjectFilter what) =>
        what is ObjectFilter.HasCardType { Type: CardType.Creature } || IsCreatureSubtype(what);

    internal static bool IsCreatureSubtype(ObjectFilter what) =>
        what is ObjectFilter.HasCardSubtype(var subtype) && CreatureTypes.IsCreatureType(subtype);

    internal static string? Subject(ObjectFilter what) =>
        PermanentPhrase.Print(new PermanentPhrase(what, TriggerPlayer.You, Another: false));

    internal static string? AttachedSubject(TriggerDef.ObjectAttacks trigger) => trigger is
    {
        Whose: TriggerPlayer.APlayer, Goaded: false, What: ObjectFilter.HasCardType { Type: CardType.Creature },
        Host: { AnyPermanent: false } host,
    } ? host.Attachment switch
    {
        Attachment.Equipped => EquippedCreature,
        Attachment.Enchanted => EnchantedCreature,
        _ => null,
    } : null;

    public string Render(TriggerDef.ObjectAttacks node, IRenderer renderer)
    {
        if (node == Goaded) return GoadedCreature;
        if (AttachedSubject(node) is not null)
            return Whenever + renderer.Render(NodeKind.Filter, node.Host!) + Attacks;
        return node is { Whose: TriggerPlayer.You, Goaded: false, Host: null } && IsCreatureSubject(node.What) && Subject(node.What) is { } subject
            ? Whenever + subject + Attacks
            : throw new InvalidOperationException($"{Id} does not write {node}.");
    }
}
