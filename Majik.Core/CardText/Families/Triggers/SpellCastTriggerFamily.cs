using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Unfiltered casts by a player or an opponent, and supported type-filtered casts by "you" (CR 601.2i, 603.2).</summary>
public sealed class SpellCastTriggerFamily : INodeFamily<TriggerDef.SpellCast>
{
    private const string Prefix = "Whenever you cast ";
    private const string Suffix = " spell";

    public string Id => "trigger.spell-cast";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.SpellCast);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 601.2i", "CR 603.2", "CR 603.3a", "CR 707.10");

    public TriggerDef.SpellCast? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (text == "Whenever an opponent casts a spell") return new(TriggerPlayer.AnOpponent, null);
        if (text == "Whenever a player casts a spell") return new(TriggerPlayer.APlayer, null);
        if (text.Length <= Prefix.Length + Suffix.Length || !text.StartsWith(Prefix, StringComparison.Ordinal)
            || !text.EndsWith(Suffix, StringComparison.Ordinal))
            return null;
        var subject = text[Prefix.Length..^Suffix.Length];
        var words = subject switch
        {
            "an artifact" => "artifact",
            "a creature" => "creature",
            "a noncreature" => "noncreature",
            "an enchantment" => "enchantment",
            "a noncreature or Dragon" => subject["a ".Length..],
            _ => null,
        };
        return words is not null && CostModifierFamily.ReadFilterWords(words, eachSpell: false) is { } filter
            ? new(TriggerPlayer.You, filter)
            : null;
    }

    public string Render(TriggerDef.SpellCast node, IRenderer renderer) => $"Whenever {WordsOf(node)}";

    internal static string WordsOf(TriggerDef.SpellCast node)
    {
        if (node.Who == TriggerPlayer.AnOpponent) return "an opponent casts a spell";
        if (node.Who == TriggerPlayer.APlayer) return "a player casts a spell";
        var article = node.Spell is CostSpellFilter.Type { Value: CardType.Creature }
            || node.IsNoncreature || node.IsNoncreatureOrDragon ? "a" : "an";
        return $"you cast {article} {CostModifierFamily.Print(node.Spell!)}{Suffix}";
    }
}
