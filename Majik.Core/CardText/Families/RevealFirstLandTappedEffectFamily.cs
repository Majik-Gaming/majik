using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The revealed land is determined by the top of the library, with no target or choice.</summary>
public sealed class RevealFirstLandTappedEffectFamily : INodeFamily<EffectDef.RevealFirstLandTapped>
{
    private const string Text = "reveal cards from the top of your library until you reveal a land card. "
        + "Put that card onto the battlefield tapped and the rest on the bottom of your library in a random order";

    public string Id => "effect.reveal-first-land-tapped";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.RevealFirstLandTapped);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 110.5b", "CR 401.4", "CR 608.2c", "CR 609.3", "CR 701.20a"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348989265",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.RevealFirstLandTapped? Read(Phrase phrase, IGrammar grammar) => phrase.Text == Text ? new() : null;

    public string Render(EffectDef.RevealFirstLandTapped node, IRenderer renderer) => Text;
}
