using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Each printed look takes one of the specified kind from the controller's library into their hand.</summary>
internal sealed partial class LookAndTakeEffectGame : TriggeredEffectGame
{
    private sealed record Observation(TopTakeObserver Observer, Func<Permanent?> Source);
    private readonly ConditionalWeakTable<TestGame, Observation> _observations = new();

    [GeneratedRegex(@"If you didn't put a card into your hand this way, you gain (\d+) life$")]
    private static partial Regex GainOnMiss();

    internal override string Id => "look-and-take";

    internal override (string Trigger, string Effect) Example => ("When ~ enters", LookAndTakeInstructionGame.Example);

    internal override TriggeredWords? Read(string trigger, string effect) => TopTakeObserver.Reads(effect)
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
        : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var observer = new TopTakeObserver(game, you, words.OwnWords!, decline: words.DeclinesTopTake);
        _observations.AddOrUpdate(game, new(observer, source));
        for (var offer = 0; offer < 8; offer++) observer.Queue();
        if (words.OwnWords!.EndsWith(", proliferate", StringComparison.Ordinal))
            you.GainEnergy(1);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var reading = _observations.GetValue(game, _ => throw new InvalidOperationException("No arranged top-card look."));
        reading.Observer.Check(firings);
        var text = words.OwnWords!;
        var witnesses = Witnesses(text);
        var mine = game.Players.ToList().IndexOf(you);
        var misses = words.DeclinesTopTake ? firings : 0;
        var life = GainOnMiss().Match(text);
        var gain = life.Success ? int.Parse(life.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var taken = seat == mine ? firings - misses : 0;
            if (seat != mine || !text.StartsWith("reveal ", StringComparison.OrdinalIgnoreCase))
                Assert.Equal(was[seat].Library - taken, now[seat].Library);
            Assert.Equal(was[seat].Life + (seat == mine ? gain * misses : 0), now[seat].Life);
            var added = now[seat].Hand.ToList();
            Assert.All(was[seat].Hand, card => Assert.True(added.Remove(card)));
            Assert.Equal(taken, added.Count);
            Assert.All(added, card => Assert.Contains(card, witnesses));
        }

        if (text.EndsWith(", proliferate", StringComparison.Ordinal))
            Assert.Equal(1 + misses, you.EnergyCounters);
        if (text.Contains("If you didn't put a card into your hand this way, put a +1/+1 counter on ", StringComparison.Ordinal)
            && reading.Source() is { Zone: ZoneType.Battlefield } source)
            Assert.Equal(misses, source.Counters.Count(CounterType.PlusOnePlusOne));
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
