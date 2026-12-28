using Majik.Core.Cards;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class LandfallCastValue() : FutureCastValue(20, 20)
{
    internal override double Score(GameContext game, ICard card, bool client)
        => CastJudge.ExtraLandfallFirings(game, card) * (client ? 0.5 : 1);
}
