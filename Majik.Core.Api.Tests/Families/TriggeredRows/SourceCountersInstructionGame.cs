using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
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
        CapturedEventAmountInAGameTests.Counters when at is not (PlayerDiscardsEventGame or LifeGainEventGame) =>
            at.NoDamageAmount(head),
        Named => at.NoNamedPlayer(head),
        Attacked when at is not (SelfAttackEventGame or ObjectAttackEventGame) => "CR 508.3a: the event does not name a direct defender.",
        Active when at is not (EachStepEventGame or EachPlayerStepEventGame) => "CR 603.2: the event does not name the player beginning the step.",
        _ => null,
    });

    internal override string? ExcludedByEvent(TriggerEventGame at, string head, string words) =>
        words == Plain && at is not SelfCastEventGame ? null : base.ExcludedByEvent(at, head, words);

    internal override IReadOnlyList<string> Words => [Plain, Named, Attacked, Active, CapturedEventAmountInAGameTests.Counters];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (!words.Contains(" for each ", StringComparison.Ordinal)) return;
        foreach (var seat in game.Players)
            game.Place(seat, "Forest");
    }

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words)
    {
        var counted = words.StartsWith("put that many ", StringComparison.Ordinal);
        var dealerCounters = at is WatchedCombatDamageEventGame && (words.EndsWith(" on it", StringComparison.Ordinal)
            || words.EndsWith(" on that creature", StringComparison.Ordinal));
        // The land plays leave the player the event names with more lands than the one every seat is given.
        if (words == Named && at is LandPlayedEventGame)
        {
            var (before, rival) = (source.Counters.Count(CounterType.PlusOnePlusOne), game.Players.Last(player => player != you));
            var lands = rival.Zones.Battlefield.GetCards().Count(card => card.HasType(CardType.Land));
            var added = source.IsPresentOnBattlefield ? lands * TokenAndCounterMultiplier(you) : 0;
            return times => Assert.Equal(before + times * added, source.Counters.Count(CounterType.PlusOnePlusOne));
        }
        if (!counted && !dealerCounters) return Watch(game, you, source, words);
        // "That many" is the damage dealt. Read it off the board, so that a line that never fires is seen to be missing.
        if (counted && at is DamageReceivedSelfEventGame)
        {
            var (dealt, held) = (source.MarkedDamage, source.Counters.Count(CounterType.PlusOnePlusOne));
            return times => Assert.Equal(
                held + (times > 0 && source.IsPresentOnBattlefield ? dealt * TokenAndCounterMultiplier(you) : 0),
                source.Counters.Count(CounterType.PlusOnePlusOne));
        }
        var firings = game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed)
            .OfType<Majik.Core.Abilities.TriggeredAbility>().Where(firing => firing.Source == source).ToArray();
        var counter = CounterWords.Of(words.Split(' ')[counted ? 3 : 2])?.Counter ?? CounterType.PlusOnePlusOne;
        var changes = firings.Select(firing => (Who: firing.TriggeringObject?.Card is Permanent dealer
                && head != DamageReceivedSelfEventGame.Head
                && (words.EndsWith(" on it", StringComparison.Ordinal) || words.EndsWith(" on that creature", StringComparison.Ordinal))
                ? dealer : source, Count: counted ? firing.TriggeringAmount ?? 0 : Number(words)))
            .GroupBy(change => change.Who)
            .Select(group => (Who: group.Key, Before: group.Key.Counters.Count(counter),
                Amount: group.Sum(change => change.Count))).ToArray();
        return times =>
        {
            if (dealerCounters || at is WatchedCombatDamageEventGame) Assert.Equal(times, firings.Length);
            foreach (var (recipient, before, amount) in changes)
                Assert.Equal(before + (times > 0 && recipient.IsPresentOnBattlefield ? amount * TokenAndCounterMultiplier(you) : 0),
                    recipient.Counters.Count(counter));
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var before = source.Counters.Count(CounterType.PlusOnePlusOne);
        // CR 400.7: an ability still on the stack cannot add counters to its departed source.
        var added = source.IsPresentOnBattlefield ? TokenAndCounterMultiplier(you) : 0;
        return times => Assert.Equal(before + Number(words) * times * added, source.Counters.Count(CounterType.PlusOnePlusOne));
    }
}
