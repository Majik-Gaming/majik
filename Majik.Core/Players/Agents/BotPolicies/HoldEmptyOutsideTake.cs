using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Keeps a spell that only takes a card from outside the game while there is none to take (CR 400.11b): its
/// other instructions exile it or cost life.</summary>
internal sealed class HoldEmptyOutsideTake() : CastHold(89)
{
    internal override bool Holds(ref CastHoldQuestion cast)
        => cast.Definition is { } spell && GainsNothing(spell, cast.Self);

    internal static bool GainsNothing(SpellDefinition spell, Player self) =>
        spell.Effect?.OnlyTakesFromOutside is { } take && take.Candidates(self).Count == 0;
}
