using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The spell's chosen target is picked from the printed head, independently of the engine's predicate.</summary>
internal static class CastAtTargetGame
{
    internal const string Targeting = " that targets ";

    internal static bool IsTargetingHead(string head) => head.Contains(Targeting, StringComparison.Ordinal);

    internal static object Target(TestGame game, Player you, Permanent source, string head)
    {
        var noun = head[(head.IndexOf(Targeting, StringComparison.Ordinal) + Targeting.Length)..];
        return noun switch
        {
            "you" => you,
            "an opponent" => game.Players.Last(seat => seat != you),
            "a creature you don't control" or "a creature an opponent controls" or "an opponent or a creature an opponent controls" =>
                TriggerEventGame.Creature(game, game.Players.Last(seat => seat != you)),
            "a creature" or "a creature you control" or "you or a creature you control" or "one or more permanents" or "only a single creature"
                or "only a single creature you control" or "only a single artifact or creature you control" =>
                TriggerEventGame.Creature(game, you),
            "~" or "this creature" or "only ~" or "only this creature" => source,
            _ => throw new InvalidOperationException("The cast game needs a fixture for " + head),
        };
    }
}
