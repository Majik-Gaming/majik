using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The graveyard exile followed by loss of life for the creature cards exiled.</summary>
public sealed class GraveyardExileCountFamily : INodeFamily<EffectDef.ExileFromGraveyards>
{
    private const string Exile = "exile target player's graveyard. ";
    private const string Reward = "Each opponent loses life equal to the number of creature cards exiled this way";

    public string Id => "effect.graveyard-exile-count";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.ExileFromGraveyards);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 119.3", "CR 608.2b", "CR 608.2c", "CR 608.2h", "CR 614.6", "CR 701.13a"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350973142",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.ExileFromGraveyards? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith(Exile, StringComparison.OrdinalIgnoreCase)
            || !phrase.Text.AsSpan(Exile.Length).SequenceEqual(Reward)) return null;
        return new(new GraveyardCards.TargetPlayers(grammar.DeclareTarget(TargetSpec.Player())),
            new EffectDef.LoseLife(LifeLosers.EachOpponent, new QuantityDef.ExiledGraveyardCount(ExiledGraveyardFilter.Creature)));
    }

    internal static bool Reads(EffectDef.ExileFromGraveyards node) =>
        node.What is GraveyardCards.TargetPlayers && node.Then is EffectDef.LoseLife
        {
            Who: LifeLosers.EachOpponent,
            Amount: QuantityDef.ExiledGraveyardCount { Filter: ExiledGraveyardFilter.Creature },
        };

    public string Render(EffectDef.ExileFromGraveyards node, IRenderer renderer) =>
        Reads(node) && node.What is GraveyardCards.TargetPlayers { Slot: var slot } && renderer.Target(slot) == TargetSpec.Player()
            ? Exile + Reward : throw new InvalidOperationException($"{Id} does not write {node}.");
}
