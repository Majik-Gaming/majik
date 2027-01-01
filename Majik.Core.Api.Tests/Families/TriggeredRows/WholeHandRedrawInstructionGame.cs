using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class WholeHandRedrawInstructionGame : TriggerInstructionGame
{
    private const string Fixed = "discard your hand, then draw three cards";
    private const string Optional = "you may discard your hand. If you do, draw a card for each card discarded this way";

    private const string Damaged = "that player discards all the cards in their hand, then draws that many cards";

    internal override string Id => "whole-hand-redraw";
    internal override IReadOnlyList<string> Words => [Fixed, Optional, Damaged];

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        words == Damaged ? at is WatchedDamageEventGame ? [WatchedDamageEventGame.SelfHitsPlayer] : []
            : base.HeadsFor(at, words);

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is PlayerDrawsEventGame ? PlayerDrawsEventGame.DrawAgain(head) : null;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        // Two cards, so that "a card for each card discarded" differs from "a card".
        var drawer = words == Damaged ? Opponents(game, you)[^1] : you;
        game.Place(drawer, "Forest", ZoneType.Hand);
        game.Place(drawer, "Forest", ZoneType.Hand);
        foreach (var player in game.Players)
            for (var i = 0; i < 24; i++) game.Place(player, "Island", ZoneType.Library);
    }

    [GeneratedRegex(@"\bdraw (?<count>a|three|four) cards?$")]
    private static partial Regex FixedDraw();

    private static int Drawn(string words) => FixedDraw().Match(words).Groups["count"].Value switch
    {
        "a" => 1,
        "three" => 3,
        "four" => 4,
        var other => throw new InvalidOperationException($"No number of cards is read in '{words}' ({other})."),
    };

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var drawer = words == Damaged ? Opponents(game, you)[^1] : you;
        var held = drawer.Zones.Hand.Count;
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        return times =>
        {
            var perTrigger = words is Optional or Damaged ? held : Drawn(words);
            Assert.Equal(times * perTrigger, drawn.Count(e => e.Player == drawer));
            if (words == Damaged) Assert.All(drawn, draw => Assert.Same(drawer, draw.Player));
            var batches = discarded.Where(e => e.Source == source).GroupBy(e => e.Together)
                .Select(batch => batch.Count()).ToArray();
            if (times == 0)
                Assert.Empty(batches);
            else if (held > 0)
                Assert.Equal(new[] { held }.Concat(Enumerable.Repeat(perTrigger, times - 1)), batches);
            else
                Assert.Equal(Enumerable.Repeat(perTrigger, times - 1).Where(count => count > 0), batches);
        };
    }
}
