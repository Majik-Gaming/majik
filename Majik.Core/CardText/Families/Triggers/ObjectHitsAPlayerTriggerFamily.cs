using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever a [noun] you control deals combat damage to a player" or "to an opponent" (CR 510.2, 603.2c).
/// Any creature hitting you also uses this event. A plain creature subtype you control hitting a player is read by
/// <see cref="YourCreatureSubtypeHitsAPlayerTriggerFamily"/>.</summary>
public sealed class ObjectHitsAPlayerTriggerFamily : INodeFamily<TriggerDef.ObjectHitsAPlayer>
{
    private const string Prefix = "Whenever ";
    private const string PlayerSuffix = " deals combat damage to a player";
    private const string YouSuffix = " deals combat damage to you";
    private const string Creature = "a creature";
    private const string OpponentSuffix = " deals combat damage to an opponent";

    public string Id => "trigger.object-hits-a-player";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.ObjectHitsAPlayer);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 102.3", "CR 109.5", "CR 510.2", "CR 603.2", "CR 603.2c");

    public TriggerDef.ObjectHitsAPlayer? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (text == Prefix + Creature + YouSuffix)
            return new(ObjectFilter.Is(CardType.Creature), TriggerPlayer.You);
        // The words a line must have are asked of the line as it is, before anything is built from it.
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || !text.Contains(" you control", StringComparison.Ordinal))
            return null;
        var to = text.EndsWith(OpponentSuffix, StringComparison.Ordinal) ? TriggerPlayer.AnOpponent : TriggerPlayer.APlayer;
        var suffix = DamageTo(to);
        if (text.Length <= Prefix.Length + suffix.Length || !text.EndsWith(suffix, StringComparison.Ordinal)) return null;
        return PermanentPhrase.Read(text[Prefix.Length..^suffix.Length], phrase.Card)
            is { Whose: TriggerPlayer.You, Another: false, What: var what }
            && !(to == TriggerPlayer.APlayer && ObjectAttacksTriggerFamily.IsCreatureSubtype(what)) ? new(what, to) : null;
    }

    internal static string Subject(ObjectFilter what, TriggerPlayer to) =>
        to == TriggerPlayer.You ? Creature : PermanentPhrase.Print(new PermanentPhrase(what, TriggerPlayer.You, Another: false))
        ?? throw new InvalidOperationException("The combat damage trigger requires a printed permanent phrase.");

    internal static string DamageTo(TriggerPlayer to) => to switch
    {
        TriggerPlayer.You => YouSuffix,
        TriggerPlayer.AnOpponent => OpponentSuffix,
        _ => PlayerSuffix,
    };

    public string Render(TriggerDef.ObjectHitsAPlayer node, IRenderer renderer) => Prefix + node.Words;
}
