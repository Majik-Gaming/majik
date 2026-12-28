using System.Collections;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class CommanderToHandSelectionScaleTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void EachCommandZoneObjectIsReadOnce(int count)
    {
        using var game = new TestGame();
        var you = game.Alice;
        Card? commander = null;
        if (count > 0)
        {
            commander = CommanderToHandInAGameTests.Designate(game, you);
            for (var i = 1; i < count; i++) game.Place(you, "Grizzly Bears", ZoneType.Command);
        }

        var cards = you.Zones.Command.CardsView;
        var input = new CountedCards(cards);
        var answer = EffectDef.PutOwnedCommander.OfferedCommanders(you, input);
        var fingerprint = Fingerprint();
        var samples = AllocationMeasurement.MeasureBytes(
            () => answer = EffectDef.PutOwnedCommander.OfferedCommanders(you, input),
            beforeEachPass: () => input = new CountedCards(cards));
        // An empty command zone allocates nothing; with a commander the bytes are only reported.
        var bytes = commander is null ? samples.AtMost(0) : samples.ObservedBytes;

        Assert.Equal(fingerprint, Fingerprint());
        Assert.Equal(count, input.Reads);
        if (commander is null)
        {
            Assert.Null(answer);
        }
        else Assert.Equal(commander.Ref, Assert.Single(answer!).Value);
        output.WriteLine($"{count} object reads, {answer?.Count ?? 0} choices, {bytes} bytes at equal fingerprints. CPU not measured.");

        string Fingerprint() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
    }

    private sealed class CountedCards(IReadOnlyList<ICard> cards) : IReadOnlyList<ICard>
    {
        public int Count => cards.Count;
        public int Reads { get; private set; }
        public ICard this[int index]
        {
            get
            {
                Reads++;
                return cards[index];
            }
        }

        public IEnumerator<ICard> GetEnumerator()
        {
            for (var i = 0; i < Count; i++) yield return this[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
