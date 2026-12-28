namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldAttackerUntapPhasePair() : CastHold(90)
{
    internal override bool Holds(ref CastHoldQuestion cast)
        => cast.Definition is { } spell && AttackerUntapPhasePairPolicy.HoldsSpell(cast.Game, spell);
}
