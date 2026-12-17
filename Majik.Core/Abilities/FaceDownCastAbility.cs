using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.Abilities;

/// <summary>
/// CR 702.37a — the static ability of a face-down keyword on one object, holding the price that turns it face up
/// (CR 702.37e). A face-down permanent doesn't have it (CR 708.2) and a face-up copy of its card has one of its own
/// (CR 707.2). The cast and turn-up actions read the binding separately.
/// </summary>
public sealed class FaceDownCastAbility(ICard source, Player controller, FaceDownCastDef definition) : IStaticAbility
{
    public FaceDownCastDef Definition { get; } = definition;

    public object Source { get; } = source;

    public Player Controller { get; } = controller;

    public string Description => $"{Definition.KeywordName} {Definition.TurnUpCost.Cost}";

    public bool IsActive() => true;

    public void ApplyEffect() { /* the casting and turn-up paths read the definition */ }
}
