using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Return this [permanent] to its owner's hand" (CR 201.5, 400.3, 400.7).</summary>
public sealed class ReturnSelfToOwnersHandEffectFamily : INodeFamily<EffectDef.ReturnSelfToOwnersHand>
{
    private const string Prefix = "return ";
    private const string Suffix = " to its owner's hand";

    public string Id => "effect.return-self-to-owners-hand";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.ReturnSelfToOwnersHand);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 201.5", "CR 400.3", "CR 400.7", "CR 608.2c");

    public EffectDef.ReturnSelfToOwnersHand? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || !text.EndsWith(Suffix, StringComparison.Ordinal)
            || text.Length <= Prefix.Length + Suffix.Length) return null;
        var self = text[Prefix.Length..^Suffix.Length];
        return (self == "it" && phrase.Referent == Referent.Source) || SelfReference.IsWholeReference(self, phrase.Card)
            ? new(self) : null;
    }

    public string Render(EffectDef.ReturnSelfToOwnersHand node, IRenderer renderer) => Prefix + node.PrintedReference + Suffix;
}
