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

    private const string Single = "look at the top card of your library. If it's an artifact card, "
        + "you may reveal it and put it into your hand";

    internal override bool IsControllerOnlyInstruction(string words) => words == Single;

    internal override string Id => "look-and-take";

    internal override IReadOnlyList<string> Words => [Example, Single];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        LookAndTakeEffectGame.Stock(game, you, ["Memnite", "Pacifism"]);
        if (words == Single)
        {
            var library = (Zone)you.Zones.Library;
            var ordered = library.CardsView.OrderByDescending(card => card.Name == "Memnite").ToArray();
            library.ReorderLibraryTop(ordered);
        }
        for (var i = 0; i < 6; i++)
            game.Script(you).QueueLibraryPick(eligible =>
            {
                if (words == Single) return eligible.SingleOrDefault();
                Assert.Equal(you.Zones.Library.CardsView.Take(6).Where(card => card.Name is "Memnite" or "Pacifism"),
                    eligible);
                return eligible.FirstOrDefault();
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
            var shown = reveals.Where(reveal => reveal.Viewers is null).ToArray();
            Assert.Equal(times, shown.Length);
            Assert.All(shown, reveal =>
            {
                Assert.Null(reveal.Viewers);
                Assert.Contains(reveal.Card, you.Zones.Hand.GetCards());
            });
            if (times != 1) return;
            var taken = shown[0].Card;
            if (words == Single)
            {
                Assert.Same(before[0], taken);
                Assert.Equal(before.Skip(1), you.Zones.Library.CardsView);
                return;
            }
            Assert.Contains(taken, before.Take(6));
            var after = you.Zones.Library.CardsView;
            Assert.Equal(before.Skip(6), after.Take(before.Length - 6));
            Assert.Equal(before.Take(6).Where(card => card != taken).Select(card => card.InstanceId).Order(),
                after.Skip(before.Length - 6).Select(card => card.InstanceId).Order());
        };
    }
}
