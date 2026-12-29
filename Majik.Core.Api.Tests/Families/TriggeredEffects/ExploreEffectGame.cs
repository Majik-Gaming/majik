using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ExploreEffectGame : TriggeredEffectGame
{
    private const string Target = "target creature you control explores";

    internal override string Id => "explore";
    internal override (string Trigger, string Effect) Example => ("Whenever ~ becomes tapped", "he explores");

    internal override TriggeredWords? Read(string trigger, string effect) => effect switch
    {
        "it explores" or "it explores, then it explores again" or "he explores" or "she explores" or "they explore"
            or "~ explores" or "this creature explores" or "that creature explores"
            => new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect },
        Target => new(trigger, "target creature you control", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect },
        _ => null,
    };

    internal override bool Aims => true;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        // CR 701.44a. Give the explorer public lands in order so a double firing takes two distinct cards.
        for (var i = 0; i < 4; i++)
        {
            var land = game.Place(you, "Forest", ZoneType.Library);
            you.Zones.Library.RemoveCard(land);
            you.Zones.Library.InsertCardAt(0, land);
        }

    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var lands = seat == mine ? firings * (words.OwnWords?.EndsWith("again", StringComparison.Ordinal) == true ? 2 : 1) : 0;
            Assert.Equal(was[seat].Hand.Count + lands, now[seat].Hand.Count);
            Assert.Equal(was[seat].Library - lands, now[seat].Library);
            Assert.Equal(was[seat].Life, now[seat].Life);
            Assert.Equal(lands, now[seat].Hand.Count(name => name == "Forest") - was[seat].Hand.Count(name => name == "Forest"));
        }
    }
}
