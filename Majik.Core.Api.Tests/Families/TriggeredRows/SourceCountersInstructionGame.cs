using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SourceCountersInstructionGame : TriggerInstructionGame
{
    internal override string Id => "source-counters";

    private const string Plain = "put a +1/+1 counter on this creature";
    private const string Named = Plain + " for each land that player controls";
    private const string Attacked = Plain + " for each land the attacked player controls";
    internal const string Active = Plain + " for each land the player whose turn it is controls";

    internal override string? Excludes(TriggerEventGame at, string head, string words) => at.CannotChangeSource ?? (words switch
    {
        Named => at.NoNamedPlayer(head),
        Attacked when at is not SelfAttackEventGame => "CR 508.3a: the event does not name a direct defender.",
        Active when at is not (EachStepEventGame or EachPlayerStepEventGame) => "CR 603.2: the event does not name the player beginning the step.",
        _ => null,
    });

    internal override string? ExcludedByEvent(TriggerEventGame at, string head, string words) =>
        words == Plain && at is not SelfCastEventGame ? null : base.ExcludedByEvent(at, head, words);

    internal override IReadOnlyList<string> Words => [Plain, Named, Attacked, Active];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words == Plain) return;
        foreach (var seat in game.Players)
            game.Place(seat, "Forest");
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        return times => Assert.Equal(times, source.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne));
    }
}
