using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Every event offers its ability's controller the same private look (CR 603.3a, 701.20).</summary>
internal sealed class LookAndTakeInstructionGame : TriggerInstructionGame
{
    internal const string Example = "look at the top six cards of your library. "
        + "You may reveal an artifact or enchantment card from among them and put it into your hand. "
        + "Put the rest on the bottom of your library in a random order";

    internal override string Id => "look-and-take";

    internal override IReadOnlyList<string> Words => [Example];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        LookAndTakeEffectGame.Stock(game, you, ["Memnite", "Pacifism"]);
        for (var i = 0; i < 6; i++)
            game.Script(you).QueueLibraryPick(eligible =>
            {
                Assert.Equal(you.Zones.Library.CardsView.Take(6).Where(card => card.Name is "Memnite" or "Pacifism"),
                    eligible);
                return eligible.First();
            });
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var before = you.Zones.Library.CardsView.ToArray();
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        return times =>
        {
            Assert.Empty(draws);
            Assert.Equal(times, reveals.Count);
            Assert.All(reveals, reveal =>
            {
                Assert.Null(reveal.Viewers);
                Assert.Contains(reveal.Card, you.Zones.Hand.GetCards());
            });
            if (times != 1) return;
            var taken = reveals[0].Card;
            Assert.Contains(taken, before.Take(6));
            var after = you.Zones.Library.CardsView;
            Assert.Equal(before.Skip(6), after.Take(before.Length - 6));
            Assert.Equal(before.Take(6).Where(card => card != taken).Select(card => card.InstanceId).Order(),
                after.Skip(before.Length - 6).Select(card => card.InstanceId).Order());
        };
    }
}
