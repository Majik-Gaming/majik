using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ExileThatCreatureInstructionGame : TriggerInstructionGame
{
    internal const string Instruction = "exile that creature";

    internal override string Id => "exile-that-creature";
    internal override IReadOnlyList<string> Words => [Instruction];

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        at is BecomesTappedEventGame ? [.. at.Heads, BecomesTappedEventGame.AnotherCreature] : base.HeadsFor(at, words);

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is WatchedEntryEventGame or SelfMeetsCreatureInCombatEventGame or WatchedCombatDamageEventGame or ObjectAttackEventGame or AttachedAttackEventGame
            || head == BecomesTappedEventGame.AnotherCreature
            || at is WatchedDamageEventGame && WatchedDamageEventGame.NamesCreature(head)
            || at is BlockChangeEventGame && BlockChangeEventGame.NamesOtherCreature(head)
            || at is SelfBecomesTargetEventGame && SelfBecomesTargetEventGame.NamesCreature(head) ? null
            : "CR 400.7, 608.2c: the event must name one creature on the battlefield.";

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words)
    {
        if (at is BlockChangeEventGame)
        {
            var named = BlockChangeEventGame.NamedCreatures(game, source, head).ToArray();
            var blockMoves = game.Record<CardMovedEvent>();
            return times => ExpectExile(blockMoves, named, times);
        }
        if (at is BecomesTappedEventGame)
        {
            var tapped = Assert.Single(you.Zones.Battlefield.GetCards().OfType<Permanent>(),
                creature => creature != source && creature.IsTapped);
            var tapMoves = game.Record<CardMovedEvent>();
            return times => ExpectExile(tapMoves, [tapped], times);
        }
        if (at is WatchedDamageEventGame)
        {
            var creature = WatchedDamageEventGame.NamedCreature(game, source);
            var movesFromDamage = game.Record<CardMovedEvent>();
            return times => ExpectExile(movesFromDamage, [creature], times);
        }
        if (at is not WatchedEntryEventGame) return Watch(game, you, source, words);

        // This event game starts the watch before any creature enters. The entrants are each owned by the seat they
        // enter under, including the one whose entry should leave it alone.
        var moves = game.Record<CardMovedEvent>();
        var opponents = head.Contains("an opponent controls", StringComparison.Ordinal);
        return times =>
        {
            var named = moves.Where(move => move.ToZone == ZoneType.Battlefield && (move.Card.Owner != you) == opponents)
                .Select(move => move.Card).ToArray();
            ExpectExile(moves, named, times);
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var named = game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed).OfType<TriggeredAbility>()
            .Where(firing => firing.Source == source).Distinct()
            .Select(firing => Assert.IsAssignableFrom<Permanent>(firing.TriggeringObject?.Card)).ToArray();
        Assert.All(named, creature => Assert.Equal(ZoneType.Battlefield, creature.Zone));
        var moves = game.Record<CardMovedEvent>();
        return times => ExpectExile(moves, named, times);
    }

    private static void ExpectExile(List<CardMovedEvent> moves, IReadOnlyList<ICard> named, int times)
    {
        Assert.Equal(times, named.Count);
        var exiled = moves.Where(move => move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Exile)
            .Select(move => move.Card).ToArray();
        Assert.Equal(times, exiled.Length);
        Assert.All(named, creature => Assert.Contains(creature, exiled));
    }
}
