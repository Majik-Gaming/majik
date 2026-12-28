using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class OptionalTopRevealLifeLossInstructionGame : TriggerInstructionGame
{
    internal override string Id => OptionalTopRevealLifeLossRow.Name;
    internal override IReadOnlyList<string> Words => [OptionalTopRevealLifeLossRow.Words];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
        => LookAndTakeEffectGame.Stock(game, you, ["Wear // Tear"]);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var reveal = game.Record<CardRevealedEvent>();
        var opponents = Opponents(game, you).ToArray();
        var before = opponents.Select(p => p.LifeTotal).ToArray();
        return times =>
        {
            var shown = reveal.Where(e => e.Viewers is null && e.Reason == source.Name).ToArray();
            Assert.Equal(times, shown.Length);
            Assert.All(shown, e => Assert.Same(you, e.Player));
            Assert.All(shown, e => Assert.Equal(ZoneType.Library, e.Card.Zone));
            var lifeLost = shown.Sum(e => SpellManaValue.With(e.Card, x: 0));
            for (var i = 0; i < opponents.Length; i++) Assert.Equal(before[i] - lifeLost, opponents[i].LifeTotal);
        };
    }
}
