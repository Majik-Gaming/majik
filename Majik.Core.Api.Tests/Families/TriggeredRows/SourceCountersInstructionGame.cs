using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SourceCountersInstructionGame : TriggerInstructionGame
{
    internal override string Id => "source-counters";

    private const string Plain = "put a +1/+1 counter on this creature";
    private const string WeakensSource = "put a -1/-1 counter on it";
    private const string Named = Plain + " for each land that player controls";
    private const string Attacked = Plain + " for each land the attacked player controls";
    internal const string Active = Plain + " for each land the player whose turn it is controls";

    internal override string? Excludes(TriggerEventGame at, string head, string words) => at.CannotChangeSource ?? (words switch
    {
        CapturedEventAmountInAGameTests.Counters when at is not (PlayerDiscardsEventGame or LifeGainEventGame) =>
            "CR 119.9, 603.2c: this line needs the actual discard or life gain amount.",
        WeakensSource when at is not AttacksOrBlocksSelfEventGame =>
            "CR 122.1a, 508.3a, 509.3a: the weakening counter is proved on the source's own combat declaration.",
        Named => at.NoNamedPlayer(head),
        Attacked when at is not SelfAttackEventGame => "CR 508.3a: the event does not name a direct defender.",
        Active when at is not (EachStepEventGame or EachPlayerStepEventGame) => "CR 603.2: the event does not name the player beginning the step.",
        _ => null,
    });

    internal override string? ExcludedByEvent(TriggerEventGame at, string head, string words) =>
        words == Plain && at is not SelfCastEventGame ? null : base.ExcludedByEvent(at, head, words);

    internal override IReadOnlyList<string> Words => [Plain, WeakensSource, Named, Attacked, Active, CapturedEventAmountInAGameTests.Counters];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (!words.Contains(" for each ", StringComparison.Ordinal)) return;
        foreach (var seat in game.Players)
            game.Place(seat, "Forest");
    }

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words)
    {
        if (words != CapturedEventAmountInAGameTests.Counters) return Watch(game, you, source, words);
        var amount = at is LifeGainEventGame ? LifeGainEventGame.GainSize : PlayerDiscardsEventGame.BatchSize;
        return times => Assert.Equal(amount * times, source.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne));
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var kind = words == WeakensSource ? CounterType.MinusOneMinusOne : CounterType.PlusOnePlusOne;
        var before = source.Counters.Count(kind);
        // CR 400.7: an ability still on the stack cannot add counters to its departed source.
        var added = source.IsPresentOnBattlefield ? TokenAndCounterMultiplier(you) : 0;
        return times => Assert.Equal(before + Number(words) * times * added, source.Counters.Count(kind));
    }
}
