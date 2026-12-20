using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The singular controlled creature subtype that dealt combat damage to a player (CR 109.5, 510.2, 603.2c).</summary>
public sealed class YourCreatureSubtypeHitsAPlayerTriggerFamily : INodeFamily<TriggerDef.YourCreatureSubtypeHitsAPlayer>
{
    private const string Prefix = "Whenever ";
    private const string Suffix = " deals combat damage to a player";

    public string Id => "trigger.your-creature-subtype-hits";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.YourCreatureSubtypeHitsAPlayer);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 109.5", "CR 510.2", "CR 603.2", "CR 603.2c");

    public TriggerDef.YourCreatureSubtypeHitsAPlayer? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (text.Length <= Prefix.Length + Suffix.Length || !text.StartsWith(Prefix, StringComparison.Ordinal)
            || !text.EndsWith(Suffix, StringComparison.Ordinal)) return null;
        return PermanentPhrase.Read(text[Prefix.Length..^Suffix.Length], phrase.Card)
            is { Whose: TriggerPlayer.You, Another: false, What: ObjectFilter.HasCardSubtype(var subtype) }
            && CreatureTypes.IsCreatureType(subtype) ? new(subtype) : null;
    }

    internal static string Subject(CardSubtype subtype) =>
        PermanentPhrase.Print(new PermanentPhrase(ObjectFilter.Is(subtype), TriggerPlayer.You, Another: false))
        ?? throw new InvalidOperationException("The combat damage trigger requires a printed creature subtype.");

    public string Render(TriggerDef.YourCreatureSubtypeHitsAPlayer node, IRenderer renderer) =>
        Prefix + Subject(node.Subtype) + Suffix;
}
