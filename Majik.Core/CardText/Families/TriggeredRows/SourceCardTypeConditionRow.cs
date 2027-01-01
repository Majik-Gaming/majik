using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>An intervening condition that reads the card types of its own permanent (CR 603.4, 613.1d).</summary>
internal sealed class SourceCardTypeConditionRow : TriggerConditionRow
{
    internal override string Id => "source-card-type";
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.SourceCardType;
    internal override bool LooksBack => true;
    internal override TriggerOffer Needs(ConditionDef condition) => TriggerOffer.SourcePermanent;
}

public sealed class SourceCardTypeConditionFamily : INodeFamily<ConditionDef.SourceCardType>
{
    private const string Enchantment = " is an enchantment";
    private const string Creature = " is a creature";

    public string Id => "condition.source-card-type";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.SourceCardType);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 201.5", "CR 205.2a", "CR 603.4", "CR 613.1d");

    public ConditionDef.SourceCardType? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        var (ending, type) = text.EndsWith(Enchantment, StringComparison.Ordinal) ? (Enchantment, CardType.Enchantment)
            : text.EndsWith(Creature, StringComparison.Ordinal) ? (Creature, CardType.Creature) : default;
        if (ending is null || !text.StartsWith("This ", StringComparison.Ordinal)) return null;
        var subject = "t" + text[1..^ending.Length];
        return SelfReference.IsWholeReference(subject, phrase.Card) ? new(new Affected.ThisObject(subject), type) : null;
    }

    public string Render(ConditionDef.SourceCardType node, IRenderer renderer) =>
        SliceInfo.Sentence(node.Source.PrintedReference!) + (node.Type == CardType.Creature ? Creature : Enchantment);
}
