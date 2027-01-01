using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>An intervening condition that reads the tapped status of its own permanent (CR 603.4, 608.2h).</summary>
internal sealed class SourceTapStateConditionRow : TriggerConditionRow
{
    internal override string Id => "source-tap-state";
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.SourceTapState;
    internal override TriggerOffer Needs(ConditionDef condition) =>
        condition is ConditionDef.SourceTapState { ChecksEnchantedCreature: true } ? TriggerOffer.Host : TriggerOffer.SourcePermanent;
}

public sealed class SourceTapStateConditionFamily : INodeFamily<ConditionDef.SourceTapState>
{
    private const string Tapped = " is tapped";
    private const string Untapped = " is untapped";

    public string Id => "condition.source-tap-state";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.SourceTapState);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 201.5", "CR 603.4", "CR 608.2h");

    public ConditionDef.SourceTapState? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        var ending = text.EndsWith(Untapped, StringComparison.Ordinal) ? Untapped
            : text.EndsWith(Tapped, StringComparison.Ordinal) ? Tapped : null;
        if (ending is null || text.Length == ending.Length) return null;
        var subject = text[..^ending.Length];
        if (subject == "Enchanted creature") return new(new Affected.ThisObject(), ending == Tapped) { ChecksEnchantedCreature = true };
        if (subject.StartsWith("This ", StringComparison.Ordinal)) subject = "t" + subject[1..];
        return SelfReference.IsWholeReference(subject, phrase.Card) ? new(new Affected.ThisObject(subject), ending == Tapped) : null;
    }

    public string Render(ConditionDef.SourceTapState node, IRenderer renderer) =>
        (node.ChecksEnchantedCreature ? "Enchanted creature" : SliceInfo.Sentence(node.Source.PrintedReference!))
            + (node.Tapped ? Tapped : Untapped);
}

/// <summary>The firing checks the source's own attachments (CR 303.4b, 603.4).</summary>
internal sealed class SourceIsEnchantedConditionRow : TriggerConditionRow
{
    internal override string Id => "source-is-enchanted";
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.HasAttached { SaysThisCreature: true };
    internal override TriggerOffer Needs(ConditionDef condition) => TriggerOffer.SourcePermanent;
}
