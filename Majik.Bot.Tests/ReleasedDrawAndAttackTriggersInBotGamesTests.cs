using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Bot.Tests;

public sealed class ReleasedDrawAndAttackTriggersInBotGamesTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AtFourSeats_TheCardsAreCastAndAimedAway(bool clientBot)
    {
        string[] named = ["Curiosity", "Faerie Mastermind", "Glorybringer", "Mask of Memory", "Orcish Bowmasters"];
        const int seed = 47;
        var shuffle = new Random(seed);
        TestSeat Seat()
        {
            string[] creatures = ["Grizzly Bears", "Goblin Piker", "Walking Corpse", "Hill Giant"];
            var deck = Enumerable.Repeat("Mountain", 11).Concat(Enumerable.Repeat("Swamp", 9))
                .Concat(Enumerable.Repeat("Island", 9))
                .Concat(creatures.Concat(named).SelectMany(name => Enumerable.Repeat(name, 4))).ToArray();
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
        var struck = 0;
        game.Services.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            var spell = e.Spell;
            if (!named.Contains(spell.Card.Name, StringComparer.Ordinal)) return;
            cast.Add(spell.Card.Name);
            if (spell.Card.Name != "Curiosity") return;
            if (spell is Spell { ChosenTargets: [Permanent host] } && host.Controller != spell.Controller)
                misplays.Add("Curiosity enchanted an opponent's creature");
        });
        game.Services.EventBus.Subscribe<DamageDealtEvent>(e =>
        {
            if (e.SourceCard is not Permanent { Name: "Orcish Bowmasters" or "Glorybringer" } source
                || e.DamageType == DamageType.Combat) return;
            struck++;
            if (e.TargetPlayer == source.Controller || e.TargetCard is Permanent own && own.Controller == source.Controller)
                misplays.Add($"{source.Name} damaged its own controller's side");
        });

        var result = await game.PlayFromStartAsync(turns: 160).WaitAsync(HangGuard.Bound);

        Assert.NotNull(result.Winner);
        Assert.Equal(named, cast.Order(StringComparer.Ordinal));
        Assert.True(struck > 0);
        Assert.Empty(misplays);
    }
}
