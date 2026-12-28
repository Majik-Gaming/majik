using Majik.Core.Cards;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class ReboundCastValue() : FutureCastValue(10, 10)
{
    internal override double Score(GameContext game, ICard card, bool client)
        => CastJudge.ReboundValue(game, card);
}
