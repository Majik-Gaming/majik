using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A declaration's intervening condition about the attackers still attacking you (CR 603.4, 508.4).</summary>
public sealed class DeclaredAttackersAgainstYouFamily : INodeFamily<ConditionDef.DeclaredAttackersAgainstYou>
{
    private const string Rest = " or more of those creatures are attacking you and/or planeswalkers you control";

    public string Id => "condition.declared-attackers-against-you";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.DeclaredAttackersAgainstYou);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 508.3", "CR 508.4", "CR 508.7", "CR 603.4"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350947785",
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.DeclaredAttackersAgainstYou? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text.EndsWith(Rest, StringComparison.Ordinal)
        && LineText.NumberOf(phrase.Text[..^Rest.Length].ToLowerInvariant()) is > 0 and var minimum
            ? new(minimum) : null;

    public string Render(ConditionDef.DeclaredAttackersAgainstYou node, IRenderer renderer) =>
        LineText.NumberWord(node.Minimum) is { } number
            ? SliceInfo.Sentence(number) + Rest
            : throw new InvalidOperationException($"{Id} does not write {node}.");
}
