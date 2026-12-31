using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Observe when each look happens relative to the earlier draw or counter (CR 608.2b–c).</summary>
internal static class TopOrderJoinedSpells
{
    internal static bool Reads(string words) =>
        words.StartsWith("Draw ", StringComparison.Ordinal) && words.Contains(", then look at the top card of each player's library", StringComparison.Ordinal)
        || words.StartsWith("Counter target spell. Look at the top ", StringComparison.Ordinal)
            && words.Contains("put them back in any order", StringComparison.Ordinal);

    internal static async Task Play(string name, string words, int seats, bool loseTarget = false)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        foreach (var seat in game.Players)
        foreach (var card in new[] { "Island", "Forest", "Wastes", "Mountain", "Grizzly Bears" })
            game.Place(seat, card, ZoneType.Library);
        var before = you.Zones.Library.CardsView.ToArray();
        var drawn = game.Record<CardDrawnEvent>();
        var countered = game.Record<SpellCounteredEvent>();
        var looks = game.Record<CardRevealedEvent>();
        var mana = SpellLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost);
        if (words.StartsWith("Counter ", StringComparison.Ordinal))
        {
            var target = CounterSpellGame.Offer(game, you, game.Bob, words)!;
            game.Script(you).QueueChoice(options =>
            {
                Assert.Equal(before.Take(4), options.Cast<ICard>());
                Assert.Same(target, Assert.Single(countered).CounteredSpell);
                return [.. options.Reverse()];
            });
            await ScenarioKit.Cast(game, you, name, mana, target);
            if (loseTarget)
            {
                await ScenarioKit.Cast(game, game.Bob, "Cancel", "CUU", target);
                await game.ResolveAsync();
                Assert.Equal(before, you.Zones.Library.CardsView);
                Assert.Empty(looks);
                return;
            }
            await game.ResolveAsync();
            Assert.Equal(before.Take(4).Reverse().Concat(before.Skip(4)), you.Zones.Library.CardsView);
        }
        else
        {
            var observations = new List<int>();
            game.Services.EventBus.Subscribe<CardRevealedEvent>(_ => observations.Add(drawn.Count));
            await ScenarioKit.Cast(game, you, name, mana);
            await game.ResolveAsync();
            Assert.Equal(before.Take(2), drawn.Select(draw => draw.Card));
            Assert.Equal(game.Players, looks.Select(look => look.Player));
            Assert.All(looks, look =>
            {
                Assert.Equal(new[] { you }, look.Viewers);
                Assert.Same(look.Player.Zones.Library.CardsView[0], look.Card);
            });
            Assert.All(observations, observed => Assert.Equal(2, observed));
        }
    }
}
