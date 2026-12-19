using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "A library has twenty or fewer cards in it" (CR 401.1): some player still in the game, yours or an opponent's, has a library of
/// that many cards or fewer. The number is a word from one to twenty, as the cards print it. "Your library" and "each library" are
/// other conditions.
/// </summary>
public sealed partial class LibraryHasAtMostFamily : INodeFamily<ConditionDef.ALibraryHasAtMost>
{
    [GeneratedRegex(@"^A library has (?<count>[a-z]+) or fewer cards in it$")]
    private static partial Regex Printed();

    public string Id => "condition.a-library-has-at-most";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.ALibraryHasAtMost);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 401.1", "CR 603.4", "CR 602.5b", "CR 608.2c"],
        Item = "Majik-Gaming/majik#5662",
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.ALibraryHasAtMost? Read(Phrase phrase, IGrammar grammar)
    {
        if (Printed().Match(phrase.Text) is not { Success: true } m) return null;
        var count = Array.IndexOf(KeywordActionLineFamily.Words, m.Groups["count"].Value);
        return count >= 1 ? new ConditionDef.ALibraryHasAtMost(count) : null;
    }

    public string Render(ConditionDef.ALibraryHasAtMost node, IRenderer renderer) =>
        node.AtMost < KeywordActionLineFamily.Words.Length
            ? $"A library has {KeywordActionLineFamily.Words[node.AtMost]} or fewer cards in it"
            : throw new NotSupportedException("A number of cards above twenty has no printed word.");
}
