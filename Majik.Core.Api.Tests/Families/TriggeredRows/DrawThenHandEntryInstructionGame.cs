using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DrawThenHandEntryInstructionGame : TriggerInstructionGame
{
    internal override string Id => "draw-then-hand-entry";

    internal override IReadOnlyList<string> Words =>
    [
        DrawThenHandEntryEffectGame.Words,
    ];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is PlayerDrawsEventGame ? PlayerDrawsEventGame.DrawAgain(head) : null;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        for (var i = 0; i < 12; i++) game.Place(you, "Forest", ZoneType.Hand);
        for (var i = 0; i < 4; i++)
            game.Script(you).QueueChoice(options => options.OfType<Permanent>().Take(3).ToArray());
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var before = you.Zones.Library.CardsView.Count;
        var lands = you.Zones.Hand.CardsView.OfType<Permanent>().Where(card => card.Name == "Forest").ToArray();
        return times =>
        {
            Assert.Equal(before - 3 * times, you.Zones.Library.CardsView.Count);
            Assert.Equal(3 * times, lands.Count(card => card is { Zone: ZoneType.Battlefield, IsTapped: true }));
        };
    }
}
