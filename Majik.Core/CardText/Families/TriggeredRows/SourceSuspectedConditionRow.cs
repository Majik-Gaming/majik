using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.4, 701.60b. An intervening check of the source designation.</summary>
internal sealed class SourceSuspectedConditionRow : TriggerConditionRow
{
    internal override string Id => "source-suspected";
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.SourceSuspected;
    internal override TriggerOffer Needs(ConditionDef condition) => TriggerOffer.SourcePermanent;
}

internal sealed class SourceSuspectedConditionFamily : INodeFamily<ConditionDef.SourceSuspected>
{
    private const string Yes = " is suspected";
    private const string No = " is not suspected";
    public string Id => "condition.source-suspected";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.SourceSuspected);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 603.4", "CR 701.60b");

    public ConditionDef.SourceSuspected? Read(Phrase phrase, IGrammar grammar)
    {
        var words = phrase.Text;
        if (words is "It's suspected" or "It's not suspected")
            return new(new Affected.ThisObject("it"), words == "It's suspected");
        var positive = words.EndsWith(Yes, StringComparison.Ordinal);
        if (!positive && !words.EndsWith(No, StringComparison.Ordinal)) return null;
        var subject = words[..^(positive ? Yes.Length : No.Length)];
        return SelfReference.IsWholeReference(subject, phrase.Card) ? new(new Affected.ThisObject(subject.StartsWith("This ", StringComparison.Ordinal) ? SliceInfo.Lower(subject) : subject), positive) : null;
    }

    public string Render(ConditionDef.SourceSuspected node, IRenderer renderer) => node.Source.PrintedReference == "it"
        ? (node.Suspected ? "It's suspected" : "It's not suspected")
        : SliceInfo.Sentence(node.Source.PrintedReference ?? "this creature") + (node.Suspected ? Yes : No);
}
