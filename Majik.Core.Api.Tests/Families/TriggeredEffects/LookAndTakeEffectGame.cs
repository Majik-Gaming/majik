using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Each printed look takes one of the specified kind from the controller's library into their hand.</summary>
internal sealed partial class LookAndTakeEffectGame : TriggeredEffectGame
{
    private readonly ConditionalWeakTable<TestGame, TopTakeObserver> _observations = new();

    internal override string Id => "look-and-take";

    internal override (string Trigger, string Effect) Example => ("When ~ enters", LookAndTakeInstructionGame.Example);

    internal override TriggeredWords? Read(string trigger, string effect) => TopTakeObserver.Reads(effect)
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
        : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var observer = new TopTakeObserver(game, you, words.OwnWords!);
        _observations.AddOrUpdate(game, observer);
        for (var offer = 0; offer < 8; offer++) observer.Queue();
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        _observations.GetValue(game, _ => throw new InvalidOperationException("No arranged top-card look.")).Check(firings);
        var witnesses = Witnesses(words.OwnWords!);
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var taken = seat == mine ? firings : 0;
            if (seat != mine || !words.OwnWords!.StartsWith("reveal ", StringComparison.OrdinalIgnoreCase))
                Assert.Equal(was[seat].Library - taken, now[seat].Library);
            Assert.Equal(was[seat].Life, now[seat].Life);
            var added = now[seat].Hand.ToList();
            Assert.All(was[seat].Hand, card => Assert.True(added.Remove(card)));
            Assert.Equal(taken, added.Count);
            Assert.All(added, card => Assert.Contains(card, witnesses));
        }
    }

    internal static void Stock(TestGame game, Player player, string[] matching)
    {
        // Enough distinct objects to reach multiple firings, and an ineligible card between the candidates.
        var library = player.Zones.Library;
        foreach (var name in Enumerable.Range(0, 12).SelectMany(i => new[] { "Wastes", matching[i % matching.Length] }))
        {
            var card = game.Place(player, name, ZoneType.Library);
            library.RemoveCard(card);
            library.InsertCardAt(0, card);
        }
    }

    internal static string[] Witnesses(string words) => TopTakeObserver.Witnesses(words);
}
