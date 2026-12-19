using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever you cast a creature spell" and the artifact and enchantment variants (CR 601.2i, 603.2).</summary>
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
        if (text.Length <= Prefix.Length + Suffix.Length || !text.StartsWith(Prefix, StringComparison.Ordinal)
            || !text.EndsWith(Suffix, StringComparison.Ordinal))
            return null;
        var subject = text[Prefix.Length..^Suffix.Length];
        var words = subject switch
        {
            "an artifact" => "artifact",
            "a creature" => "creature",
            "an enchantment" => "enchantment",
            _ => null,
        };
        return words is not null && CostModifierFamily.ReadFilterWords(words, eachSpell: false) is CostSpellFilter.Type filter
            ? new(TriggerPlayer.You, filter)
            : null;
    }

    public string Render(TriggerDef.SpellCast node, IRenderer renderer) => $"Whenever {WordsOf(node)}";

    internal static string WordsOf(TriggerDef.SpellCast node)
    {
        var article = node.Spell is CostSpellFilter.Type { Value: CardType.Creature } ? "a" : "an";
        return $"you cast {article} {CostModifierFamily.Print(node.Spell)}{Suffix}";
    }
}
