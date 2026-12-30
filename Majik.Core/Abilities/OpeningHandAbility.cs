using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.Abilities;

/// <summary>The action a card in an opening hand allows (CR 103.6), as the printed words give it.
/// <see cref="Game.OpeningHandActions"/> offers it to the card's owner after mulligans; it does nothing anywhere
/// else.</summary>
public sealed class OpeningHandAbility(OpeningHandActionDef action, ICard source) : IStaticAbility
{
    public OpeningHandActionDef Action { get; } = action ?? throw new ArgumentNullException(nameof(action));

    public object Source { get; } = source ?? throw new ArgumentNullException(nameof(source));

    Player IStaticAbility.Controller => ((ICard)Source).Owner!;

    public string Description => Action.Effect is null
        ? "You may begin the game with this card on the battlefield."
        : "You may reveal this card from your opening hand.";

    public bool IsActive() => true;

    public void ApplyEffect() { }
}
