using Majik.Core.Cards;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class CombatRecipientsCastValue() : FutureCastValue(30, 30)
{
    internal override double Score(GameContext game, ICard card, bool client)
        => CastJudge.ExtraCombatDamageRecipients(game, card);
}
