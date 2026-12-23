using System.Globalization;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Keywords;

namespace Majik.Core.CardText.Families;

/// <summary>"Scry 2" and "surveil 1" as the instruction of an activated ability (CR 701.22, 701.25): the ability's
/// controller looks at their own library. A triggered ability or a whole line of one of these words is
/// <see cref="KeywordActionLineFamily"/>'s, so it is read only as a step, which no other frame takes: scry and surveil are
/// no step of several instructions.</summary>
public sealed class LibraryLookEffectFamily : INodeFamily<EffectDef.LibraryLook>
{
    private const string Scry = "scry ";
    private const string Surveil = "surveil ";

    public string Id => "effect.library-look";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.LibraryLook);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 701.22", "CR 701.25", "CR 608.2c", "CR 608.2h", "CR 109.5"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352462659",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.LibraryLook? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.AsStep) return null;
        var text = phrase.Text;
        var (operation, at) = text.StartsWith(Scry, StringComparison.Ordinal) ? (LibraryOperation.Scry, Scry.Length)
            : text.StartsWith(Surveil, StringComparison.Ordinal) ? (LibraryOperation.Surveil, Surveil.Length)
            : (LibraryOperation.Draw, 0);
        // A number the keyword action's proof covers, printed in digits: an X or a counted number is another reading.
        if (at == 0 || !int.TryParse(text.AsSpan(at), NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            || count < 1 || count > MostOf(operation)) return null;
        return grammar.Read<QuantityDef>(NodeKind.Quantity, phrase with { Text = text[at..] }) is { } amount
            ? new EffectDef.LibraryLook(operation, amount)
            : null;
    }

    private static int MostOf(LibraryOperation operation) => KeywordActionFamilies.Get(
        operation == LibraryOperation.Scry ? KeywordActionFamilies.Scry : KeywordActionFamilies.Surveil).MaxAmount;

    public string Render(EffectDef.LibraryLook node, IRenderer renderer) =>
        (node.Operation == LibraryOperation.Scry ? Scry : Surveil) + renderer.Render(NodeKind.Quantity, node.Count);
}
