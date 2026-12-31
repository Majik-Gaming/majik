using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The creature and side of one declared attack (CR 301.5f, 303.4m, 508.3a, 603.2, 701.15).</summary>
public sealed class ObjectAttacksTriggerFamily : INodeFamily<TriggerDef.ObjectAttacks>
{
    private const string Whenever = "Whenever ";
    private const string When = "When ";
    private const string Attacks = " attacks";
    private const string EquippedCreature = "equipped creature";
    private const string EnchantedCreature = "enchanted creature";
    private const string GoadedCreature = "a goaded creature";
    private static readonly ObjectFilter Creature = ObjectFilter.Is(CardType.Creature);

    public string Id => "trigger.object-attacks";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.ObjectAttacks);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 109.5", "CR 301.5f", "CR 303.4m", "CR 400.7", "CR 508.3a", "CR 603.2", "CR 603.3a", "CR 701.15");

    public TriggerDef.ObjectAttacks? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text.AsSpan();
        var saysWhen = text.StartsWith(When, StringComparison.Ordinal);
        if (!saysWhen && !text.StartsWith(Whenever, StringComparison.Ordinal)) return null;
        text = text[(saysWhen ? When.Length : Whenever.Length)..];
        var at = text.LastIndexOf(Attacks, StringComparison.Ordinal);
        if (at <= 0 || Side(text[(at + Attacks.Length)..]) is not { } side) return null;
        var noun = text[..at];
        var subject = noun is EquippedCreature or EnchantedCreature
            ? grammar.Read<Affected.AttachedHost>(NodeKind.Filter, phrase with { Text = noun.ToString() }) is { } host
                ? new TriggerDef.ObjectAttacks(Creature, TriggerPlayer.APlayer) { Host = host } : null
            : noun is GoadedCreature ? new(Creature, TriggerPlayer.APlayer, Goaded: true)
            : PermanentPhrase.Read(noun.ToString(), phrase.Card, either: true, atAttack: true) is { } read && IsAttacker(read.What)
                ? new(read.What, read.Whose) { Another = read.Another } : null;
        return subject is null ? null : subject with { SaysWhen = saysWhen, Against = side };
    }

    internal static bool IsAttacker(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(var left, var right) => IsAttacker(left) || IsAttacker(right),
        ObjectFilter.Or(var left, var right) => IsAttacker(left) && IsAttacker(right),
        ObjectFilter.HasCardType { Type: CardType.Creature } or ObjectFilter.IsCommander => true,
        ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Vehicle or CardSubtype.Mount } => true,
        _ => IsCreatureSubtype(filter),
    };

    internal static bool IsCreatureSubtype(ObjectFilter what) =>
        what is ObjectFilter.HasCardSubtype(var subtype) && CreatureTypes.IsCreatureType(subtype);

    internal static string? AttachedSubject(TriggerDef.ObjectAttacks trigger) => trigger is
    {
        Whose: TriggerPlayer.APlayer, Goaded: false, Another: false, What: ObjectFilter.HasCardType { Type: CardType.Creature },
        Host: { AnyPermanent: false } host,
    } ? host.Attachment switch
    {
        Attachment.Equipped => EquippedCreature,
        Attachment.Enchanted => EnchantedCreature,
        _ => null,
    } : null;

    private static string? Subject(TriggerDef.ObjectAttacks node) => node.Host is not null ? AttachedSubject(node)
        : node.Goaded ? node.Whose == TriggerPlayer.APlayer && !node.Another && node.What == Creature ? GoadedCreature : null
        : IsAttacker(node.What) ? PermanentPhrase.Print(new(node.What, node.Whose, node.Another), either: true, atAttack: true)
        : null;

    private static TriggerDef.AttackedSide? Side(ReadOnlySpan<char> words) => words switch
    {
        "" => TriggerDef.AttackedSide.Any,
        " you" => TriggerDef.AttackedSide.You,
        " you or a planeswalker you control" => TriggerDef.AttackedSide.YouOrYourPlaneswalker,
        " one of your opponents" => TriggerDef.AttackedSide.Opponent,
        " one of your opponents or a planeswalker an opponent controls" => TriggerDef.AttackedSide.OpponentOrTheirPlaneswalker,
        " enchanted player" => TriggerDef.AttackedSide.EnchantedPlayer,
        _ => null,
    };

    private static string Side(TriggerDef.AttackedSide side) => side switch
    {
        TriggerDef.AttackedSide.Any => "",
        TriggerDef.AttackedSide.You => " you",
        TriggerDef.AttackedSide.YouOrYourPlaneswalker => " you or a planeswalker you control",
        TriggerDef.AttackedSide.Opponent => " one of your opponents",
        TriggerDef.AttackedSide.OpponentOrTheirPlaneswalker => " one of your opponents or a planeswalker an opponent controls",
        TriggerDef.AttackedSide.EnchantedPlayer => " enchanted player",
        _ => throw new ArgumentOutOfRangeException(nameof(side)),
    };

    internal static string Body(TriggerDef.ObjectAttacks node) =>
        (Subject(node) ?? "a creature") + Attacks + Side(node.Against);

    public string Render(TriggerDef.ObjectAttacks node, IRenderer renderer) => Subject(node) is { } subject
        ? (node.SaysWhen ? When : Whenever) + subject + Attacks + Side(node.Against)
        : throw new InvalidOperationException($"{Id} does not write {node}.");
}
