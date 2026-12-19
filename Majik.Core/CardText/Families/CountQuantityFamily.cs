using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A whole number an instruction fixes as it resolves: the "2" of "deals 2 damage" and the "3" of "you gain 3 life"
/// (CR 608.2h). One to ninety-nine, in digits without a sign and without a leading zero; a power and toughness change is
/// <see cref="SignedQuantityFamily"/>'s. The node is <see cref="QuantityDef.Fixed"/>, which is what an effect's amount slot
/// holds, so an amount counted from the game (#3846) is another family of this kind and no effect that takes one changes.
/// </summary>
public sealed partial class CountQuantityFamily : INodeFamily<QuantityDef>
{
    /// <summary>The largest number read.</summary>
    public const int Largest = 99;

    [GeneratedRegex(@"^[1-9][0-9]?$")]
    private static partial Regex Printed();

    public string Id => "quantity.count";

    public NodeKind Kind => NodeKind.Quantity;

    public Type NodeType => typeof(QuantityDef);

    // Played by the lines that hold it: the triggered line's games say what an amount does, not a game of this family alone.
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 107.1", "CR 608.2h"],
        Item = "Majik-Gaming/majik#6546",
        Form = ProofForm.PerCardGames,
    };

    public QuantityDef? Read(Phrase phrase, IGrammar grammar) =>
        Printed().IsMatch(phrase.Text) ? new QuantityDef.Fixed(int.Parse(phrase.Text, CultureInfo.InvariantCulture)) : null;

    public string Render(QuantityDef node, IRenderer renderer) =>
        node is QuantityDef.Fixed { Value: >= 1 and <= Largest } count
            ? count.Value.ToString(CultureInfo.InvariantCulture)
            : throw new InvalidOperationException($"{Id} does not write {node}.");
}
