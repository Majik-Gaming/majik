using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Look at the top cards of your library, keep at most one of them on top and exile the rest
/// (CR 608.2c, 701.20e).</summary>
public sealed class LookKeepOnTopEffectFamily : INodeFamily<EffectDef.ReorderLibraryTop>
{
    public string Id => "effect.look-keep-on-top";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.ReorderLibraryTop);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 401.2", "CR 608.2c", "CR 701.20e"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=361693457",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.ReorderLibraryTop? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text.EndsWith(". Exile the rest", StringComparison.Ordinal)
            && TopOrderPhrase.Read(phrase.Text, grammar) is { Owner: null } look && KeepsOne(look) ? look : null;

    public string Render(EffectDef.ReorderLibraryTop node, IRenderer renderer) =>
        KeepsOne(node) && TopOrderPhrase.Print(node, renderer) is { } words ? words
            : throw new InvalidOperationException($"{Id} does not print this look.");

    // The opening-hand line is the only one that reads its instruction as a bare effect.
    private static bool KeepsOne(EffectDef.ReorderLibraryTop look) =>
        look.Pick is { To: EffectDef.LookDestination.Top, Rest: EffectDef.LookRemainder.Exile };
}
