namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Both bots hold a mana spell that would buy nothing: what is not spent is lost as the step ends (CR 106.4).
/// <see cref="CastJudge.AddsManaForNothing"/> asks it.</summary>
internal sealed class HoldUnspendableMana() : CastHold(89, 89)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Definition is { } spell && CastJudge.AddsManaForNothing(cast.Game, cast.Card, spell, alternative: cast.Alternative);
}
