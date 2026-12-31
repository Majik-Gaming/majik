using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 201.5, 400.7. A card names its own battlefield entry as a condition.</summary>
public sealed class SourceEnteredThisTurnFamily : INodeFamily<ConditionDef.SourceEnteredThisTurn>
{
    private const string Positive = " entered ";
    private const string Negative = " didn't enter ";
    public string Id => "condition.source-entered-this-turn";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.SourceEnteredThisTurn);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 201.5", "CR 400.7", "CR 602.5", "CR 608.2h", "CR 611.3a"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350972447",
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.SourceEnteredThisTurn? Read(Phrase phrase, IGrammar grammar)
    {
        var at = phrase.Text.IndexOf(Positive, StringComparison.Ordinal);
        var negated = at < 0;
        if (negated) at = phrase.Text.IndexOf(Negative, StringComparison.Ordinal);
        if (at < 1 || EntryHistoryPhrase.Read("that entered "
                + phrase.Text[(at + (negated ? Negative.Length : Positive.Length))..]) is not { } entry) return null;
        var subject = phrase.Text[..at];
        if (subject.StartsWith("This ", StringComparison.Ordinal)) subject = SliceInfo.Lower(subject);
        if (subject == "It") subject = "it";
        return subject == "it" || SelfReference.IsWholeReference(subject, phrase.Card)
            ? new(subject, entry.SpellsOutBattlefield) { Negated = negated } : null;
    }

    public string Render(ConditionDef.SourceEnteredThisTurn node, IRenderer renderer) =>
        SliceInfo.Sentence(node.Subject) + (node.Negated ? Negative : Positive)
            + (node.SpellsOutBattlefield ? "the battlefield this turn" : "this turn");
}
