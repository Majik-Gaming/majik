using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A singular creature's combat damage to a player (CR 510.2, 603.2c). A plain creature subtype you control
/// hitting a player keeps its existing spelling in <see cref="YourCreatureSubtypeHitsAPlayerTriggerFamily"/>.</summary>
public sealed class ObjectHitsAPlayerTriggerFamily : INodeFamily<TriggerDef.ObjectHitsAPlayer>
{
    private const string Prefix = "Whenever ";
    private const string PlayerSuffix = " deals combat damage to a player";
    private const string YouSuffix = " deals combat damage to you";
    private const string Creature = "a creature";
    private const string ThisOr = "this creature or ";
    private const string OpponentSuffix = " deals combat damage to an opponent";
    private const string YourOpponentsSuffix = " deals combat damage to one of your opponents";

    private const string EnchantedPlayerSuffix = " deals combat damage to enchanted player";
    private const string PlayerOrBattleSuffix = " deals combat damage to a player or battle";

    public string Id => "trigger.object-hits-a-player";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.ObjectHitsAPlayer);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 102.3", "CR 109.5", "CR 510.2", "CR 603.2", "CR 603.2c");

    public TriggerDef.ObjectHitsAPlayer? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (text == Prefix + Creature + YouSuffix)
            return new(ObjectFilter.Is(CardType.Creature), TriggerPlayer.You);
        if (!text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var recipient = text.EndsWith(YourOpponentsSuffix, StringComparison.Ordinal) ? CombatHitRecipient.OneOfYourOpponents
            : text.EndsWith(EnchantedPlayerSuffix, StringComparison.Ordinal) ? CombatHitRecipient.EnchantedPlayer
            : text.EndsWith(PlayerOrBattleSuffix, StringComparison.Ordinal) ? CombatHitRecipient.PlayerOrBattle
            : CombatHitRecipient.Player;
        var to = recipient == CombatHitRecipient.OneOfYourOpponents || text.EndsWith(OpponentSuffix, StringComparison.Ordinal)
            ? TriggerPlayer.AnOpponent : TriggerPlayer.APlayer;
        var suffix = DamageTo(to, recipient);
        if (text.Length <= Prefix.Length + suffix.Length || !text.EndsWith(suffix, StringComparison.Ordinal)) return null;
        var printed = text[Prefix.Length..^suffix.Length];
        var includesSource = printed.StartsWith(ThisOr, StringComparison.Ordinal);
        if (includesSource) printed = printed[ThisOr.Length..];
        if (printed.StartsWith("an equipped creature ", StringComparison.Ordinal)
            || PermanentPhrase.Read(printed, phrase.Card, either: true, atAttack: true) is not { } subject
            || includesSource && subject is not { Whose: TriggerPlayer.You, Another: true }
            || !ObjectAttacksTriggerFamily.IsAttacker(subject.What)
            || to == TriggerPlayer.APlayer && recipient == CombatHitRecipient.Player && subject is { Whose: TriggerPlayer.You, Another: false }
                && ObjectAttacksTriggerFamily.IsCreatureSubtype(subject.What)) return null;
        return new(subject.What, to, subject.Whose == TriggerPlayer.You ? null : subject.Whose,
            subject.Another, recipient, includesSource);
    }

    internal static string WordsOf(TriggerDef.ObjectHitsAPlayer node)
    {
        var subject = node.Subject;
        var noun = node.To == TriggerPlayer.You ? Creature
            : PermanentPhrase.Print(new(subject.What, subject.Whose, subject.Another), either: true, atAttack: true);
        return (node.IncludesSource ? ThisOr : "")
            + (noun ?? throw new InvalidOperationException("The combat damage trigger requires a printed permanent phrase."))
            + DamageTo(node.To, node.Recipient);
    }

    private static string DamageTo(TriggerPlayer to, CombatHitRecipient recipient) => recipient switch
    {
        CombatHitRecipient.OneOfYourOpponents => YourOpponentsSuffix,
        CombatHitRecipient.EnchantedPlayer => EnchantedPlayerSuffix,
        CombatHitRecipient.PlayerOrBattle => PlayerOrBattleSuffix,
        _ => DamageTo(to),
    };

    internal static string DamageTo(TriggerPlayer to) => to switch
    {
        TriggerPlayer.You => YouSuffix,
        TriggerPlayer.AnOpponent => OpponentSuffix,
        _ => PlayerSuffix,
    };

    public string Render(TriggerDef.ObjectHitsAPlayer node, IRenderer renderer) => Prefix + node.Words;
}
