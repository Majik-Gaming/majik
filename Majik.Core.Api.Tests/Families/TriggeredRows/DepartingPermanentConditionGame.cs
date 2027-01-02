using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DepartingPermanentConditionGame : TriggerConditionGame
{
    internal override string Id => "departing-permanent";
    internal override IReadOnlyList<string> Texts =>
        ["it had a +1/+1 counter on it", "it had counters on it", "it had no time counters on it",
            "it had two or more +1/+1 counters on it", "its power was 3 or greater",
            "4 or more damage was dealt to it this turn", "it wasn't blocking", "it wasn't sacrificed",
            "it isn't a token", "it's not a token"];
    internal override bool HasDedicatedGame => true;

    internal override void Set(TestGame game, Player you, string text, bool met) =>
        throw new NotSupportedException("The predicate requires a departing permanent.");
}
