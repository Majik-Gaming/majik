using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Each opponent sacrifices [a kind] of their choice" where a frame reads an effect of the grammar, a chapter
/// among them (CR 714.2): the words of <see cref="PlayerSacrificesRow"/> for the players it names with no target and no
/// event.</summary>
public sealed class PlayerSacrificesEffectFamily : INodeFamily<EffectDef.PlayerSacrifices>
{
    public string Id => "effect.player-sacrifices";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.PlayerSacrifices);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 101.4", "CR 701.21a"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985826",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.PlayerSacrifices? Read(Phrase phrase, IGrammar grammar) =>
        PlayerSacrificesRow.ReadGroup(phrase.Text);

    public string Render(EffectDef.PlayerSacrifices node, IRenderer renderer) =>
        PlayerSacrificesRow.PrintGroup(node) ?? throw new InvalidOperationException($"{Id} does not write {node}.");
}
