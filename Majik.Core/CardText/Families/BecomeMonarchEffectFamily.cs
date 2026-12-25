using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

public sealed class BecomeMonarchEffectFamily : INodeFamily<EffectDef.BecomeMonarch>
{
    private const string Text = "you become the monarch";

    public string Id => "effect.become-monarch";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.BecomeMonarch);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 109.5", "CR 726.3"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349352578",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.BecomeMonarch? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Text ? new EffectDef.BecomeMonarch() : null;

    public string Render(EffectDef.BecomeMonarch node, IRenderer renderer) => Text;
}
