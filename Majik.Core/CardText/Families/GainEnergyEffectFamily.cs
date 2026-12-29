using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"you get {E}{E}" (CR 107.14, 122.1b): the controller gets the energy counters.</summary>
public sealed class GainEnergyEffectFamily : INodeFamily<EffectDef.GainEnergy>
{
    private const string Head = "you get ";
    private const string Symbol = "{E}";

    public string Id => "effect.gain-energy";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.GainEnergy);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 107.14", "CR 122.1b"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=362009945",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.GainEnergy? Read(Phrase phrase, IGrammar grammar)
    {
        // The line splitter keeps the space before reminder text it takes out, as in "you get {E} ." (#6046).
        var text = phrase.Text.TrimEnd();
        if (!text.StartsWith(Head, StringComparison.Ordinal)) return null;
        var energy = Regex.Matches(text, @"\{E\}").Count;
        return energy > 0 && text == Words(energy) ? new EffectDef.GainEnergy(energy) : null;
    }

    public string Render(EffectDef.GainEnergy node, IRenderer renderer) => Words(node.Amount);

    private static string Words(int amount) => Head + string.Concat(Enumerable.Repeat(Symbol, amount));
}
