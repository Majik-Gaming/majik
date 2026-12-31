using Majik.Bot;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ReleasedSpellBotGames
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsCastNewSpellsAndKeepTheirAlternatePaymentWhenTheyHaveMana(int seats, bool shipped)
    {
        const int seed = 617;
        foreach (var (name, mana, land, paymentLand) in new[]
        {
            ("Gush", "4U", "Island", "Tropical Island"),
            ("Mogg Alarm", "1RR", "Mountain", "Taiga"),
            ("Eyes of Gitaxias", "2U", "Island", "Tropical Island"),
            ("Satyr's Cunning", "R", "Mountain", "Taiga"),
        })
        {
            var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 12).ToArray());
            var extra = seats == 4 ? seat : null;
            using var game = new TestGame(seat, seat, extra, dave: extra, seed: seed, playersGame: true);
            for (var i = 0; i < game.Players.Count; i++)
            {
                var player = game.Players[i];
                game.SetAgent(player, (i % 2 == 0) == shipped
                    ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: seed + i))
                    : new HeuristicBotAgent());
            }
            var you = game.Alice;
            game.SetTurn(you);
            var cards = Enumerable.Range(0, 3).Select(_ => game.Place(you, name, ZoneType.Hand)).ToArray();
            var materials = new[] { game.Place(you, paymentLand), game.Place(you, land) };
            game.AddMana(you, mana);
            var payments = new List<ZoneType[]>();
            game.Services.EventBus.Subscribe<SpellCastEvent>(cast =>
            {
                if (cards.Contains(cast.Spell.Card))
                    payments.Add(materials.Select(material => material.Zone).ToArray());
            });
            using var faults = EngineDiagnostics.Collect();

            await game.ResolveAsync().WaitAsync(HangGuard.Bound);

            Assert.NotEmpty(payments);
            Assert.Equal(new[] { ZoneType.Battlefield, ZoneType.Battlefield }, payments[0]);
            Assert.Empty(faults.Faults);
        }
    }
}
