using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Bot.Tests;

public sealed class ReleasedCantripsInBotGamesTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AtFourSeats_CreatureCantripsAreCastOnTheirControllersCreatures(bool clientBot)
    {
        string[] cantrips = ["Accelerate", "Charge Through", "Expedite"];
        const int seed = 47;
        var shuffle = new Random(seed);
        TestSeat Seat()
        {
            string[] creatures = ["Grizzly Bears", "Goblin Piker", "Runeclaw Bear", "Hill Giant", "Rumbling Baloth"];
            var deck = Enumerable.Repeat("Mountain", 14).Concat(Enumerable.Repeat("Forest", 14))
                .Concat(creatures.Concat(cantrips).SelectMany(name => Enumerable.Repeat(name, 4))).ToArray();
            shuffle.Shuffle(deck);
            return new TestSeat(Deck: deck);
        }

        using var game = new TestGame(Seat(), Seat(), Seat(), seed, GameFormat.Vintage, dave: Seat(), playersGame: true);
        foreach (var player in game.Players)
        {
            game.SetAgent(player, clientBot
                ? new BotPlayerAgent(player, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: seed))
                : new HeuristicBotAgent());
        }

        var cast = new HashSet<string>(StringComparer.Ordinal);
        var misplays = new List<string>();
        var bothSidesHadCreatures = 0;
        game.Services.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            var spell = e.Spell;
            if (!cantrips.Contains(spell.Card.Name, StringComparer.Ordinal)) return;
            cast.Add(spell.Card.Name);
            if (spell is not Spell { ChosenTargets: [Permanent target] })
            {
                misplays.Add($"{spell.Card.Name} was cast without a creature target");
                return;
            }

            var caster = spell.Controller;
            if (!caster.Zones.Battlefield.GetCards().OfType<Creature>().Any()) return;
            if (target.Controller != caster) misplays.Add($"{spell.Card.Name} helped an opponent's creature");
            if (game.Players.Any(seat => seat != caster && seat.Zones.Battlefield.GetCards().OfType<Creature>().Any()))
                bothSidesHadCreatures++;
        });

        var result = await game.PlayFromStartAsync(turns: 160).WaitAsync(HangGuard.Bound);

        Assert.NotNull(result.Winner);
        Assert.Equal(cantrips, cast.Order(StringComparer.Ordinal));
        Assert.True(bothSidesHadCreatures > 0);
        Assert.Empty(misplays);
    }
}
