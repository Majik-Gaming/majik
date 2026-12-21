using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 510.2, 603.2c. One or more creatures of a named subtype deal damage together to the same player.</summary>
public sealed class YourCreatureSubtypeGroupHitsAPlayerTriggerFamily : INodeFamily<TriggerDef.YourCreatureSubtypeGroupHitsAPlayer>
{
    private const string Trigger = "Whenever ";
    private const string Prefix = "one or more ";
    private const string PlayerSuffix = " deal combat damage to a player";
    private const string OpponentSuffix = " deal combat damage to an opponent";

    public string Id => "trigger.your-creature-subtype-group-hits";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.YourCreatureSubtypeGroupHitsAPlayer);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 102.3", "CR 109.5", "CR 510.2", "CR 603.2c");

    public TriggerDef.YourCreatureSubtypeGroupHitsAPlayer? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Trigger + Prefix, StringComparison.Ordinal)) return null;
        var to = text.EndsWith(OpponentSuffix, StringComparison.Ordinal) ? TriggerPlayer.AnOpponent : TriggerPlayer.APlayer;
        var suffix = DamageTo(to);
        if (text.Length <= Trigger.Length + Prefix.Length + suffix.Length
            || !text.EndsWith(suffix, StringComparison.Ordinal)) return null;
        return PermanentPhrase.Read(text[(Trigger.Length + Prefix.Length)..^suffix.Length], phrase.Card, plural: true)
            is { Whose: TriggerPlayer.You, What: ObjectFilter.HasCardSubtype(var subtype) }
            && CreatureTypes.IsCreatureType(subtype) ? new(subtype, to) : null;
    }

    internal static string Subject(CardSubtype subtype) => Prefix
        + (PermanentPhrase.Print(new PermanentPhrase(ObjectFilter.Is(subtype), TriggerPlayer.You, Another: false), plural: true)
            ?? throw new InvalidOperationException("The combat damage group requires a printed creature subtype."));

    internal static string DamageTo(TriggerPlayer to) => to == TriggerPlayer.AnOpponent ? OpponentSuffix : PlayerSuffix;

    public string Render(TriggerDef.YourCreatureSubtypeGroupHitsAPlayer node, IRenderer renderer) => Trigger + node.Words;
}
