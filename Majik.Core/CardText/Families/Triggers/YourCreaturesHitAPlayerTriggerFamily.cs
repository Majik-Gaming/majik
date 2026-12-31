using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever one or more [nouns] you control deal combat damage to a player" or "to an opponent"
/// (CR 510.2, 603.2c): once for each player hit at one time. A plain creature subtype is read by
/// <see cref="YourCreatureSubtypeGroupHitsAPlayerTriggerFamily"/> and not here.</summary>
public sealed class YourCreaturesHitAPlayerTriggerFamily : INodeFamily<TriggerDef.YourCreaturesHitAPlayer>
{
    private const string Prefix = "Whenever one or more ";
    private const string PlayerSuffix = " deal combat damage to a player";
    private const string OpponentSuffix = " deal combat damage to an opponent";

    public string Id => "trigger.your-creatures-hit";

    public NodeKind Kind => NodeKind.Trigger;

    public Type NodeType => typeof(TriggerDef.YourCreaturesHitAPlayer);

    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 102.3", "CR 109.5", "CR 510.2", "CR 603.1", "CR 603.2c");

    public TriggerDef.YourCreaturesHitAPlayer? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        // The words a line must have are asked of the line as it is, before anything is built from it.
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || !text.Contains(" you control", StringComparison.Ordinal))
            return null;
        var to = text.EndsWith(OpponentSuffix, StringComparison.Ordinal) ? TriggerPlayer.AnOpponent : TriggerPlayer.APlayer;
        var suffix = DamageTo(to);
        if (text.Length <= Prefix.Length + suffix.Length || !text.EndsWith(suffix, StringComparison.Ordinal)) return null;
        return PermanentPhrase.Read(text[Prefix.Length..^suffix.Length], phrase.Card, plural: true, atAttack: true)
            is { Whose: TriggerPlayer.You, What: var what }
            && !ObjectAttacksTriggerFamily.IsCreatureSubtype(what) ? new(what, to) : null;
    }

    private static string DamageTo(TriggerPlayer to) => to == TriggerPlayer.AnOpponent ? OpponentSuffix : PlayerSuffix;

    public string Render(TriggerDef.YourCreaturesHitAPlayer node, IRenderer renderer) =>
        PermanentPhrase.Print(new PermanentPhrase(node.Creatures, TriggerPlayer.You, Another: false), plural: true, atAttack: true) is { } subject
            ? Prefix + subject + DamageTo(node.To)
            : throw new InvalidOperationException($"{Id} does not write {node}.");
}
