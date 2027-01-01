using Majik.Core.Cards;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldEmptyCountedTokenCast() : CastHold(240, 240)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Definition is { Effect: { IsVariableTokenBatch: true, OnlyMakesAnnouncedTokens: false } } spell
        && spell.WouldChangeSomething?.Invoke(new SpellEmptinessProbe(cast.Game, cast.Self, null)
            { Spell = cast.Card as Card }) == false;
}
