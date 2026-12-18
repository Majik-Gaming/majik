using FluentAssertions;
using Majik.Core.Api;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Integration;

/// <summary>#6297: the bot answers every question a "whenever ... enters" line asks. The lines that are proved ask for a target and,
/// when several wait together, for their order (CR 603.3b, 603.3d); in these games it has both to answer.</summary>
[Trait("NotAGuard", "seeded games of one mechanism")]
public sealed class ObjectEntersBotGameTests
{
    private static List<ICard> Deck()
    {
        (string Name, int Count)[] list =
        [
            ("Forest", 22), ("Ivy Lane Denizen", 10), ("Grizzly Bears", 14), ("Llanowar Elves", 14),
        ];
        return [.. list.SelectMany(entry => Enumerable.Range(0, entry.Count)
            .Select(_ => (ICard)DeckCardShellBuilder.Build(EmbeddedCardRepository.Shared.GetByName(entry.Name)!)))];
    }

    [Fact]
    public async Task TheBot_TargetsAndOrdersTheAbilitiesOfCreaturesThatEnter()
    {
        var triggered = 0;
        var counters = 0;
        foreach (var seed in new[] { 1, 2, 3 })
        {
            using var facade = GameFacade.Create("A", "B", Deck(), Deck(), cardRepo: EmbeddedCardRepository.Shared);
            facade.ReplaceAliceAgent(new BotPlayerAgent(facade.Alice, new BotConfig("Burn", RandomSeed: seed)));
            facade.ReplaceBobAgent(new BotPlayerAgent(facade.Bob, new BotConfig("Burn", RandomSeed: seed + 100)));
            facade.EventBus.SubscribeObserver(e =>
            {
                if (e is TriggeredAbilityTriggeredEvent) triggered++;
                if (e is CounterAddedEvent) counters++;
            });

            using var hang = new CancellationTokenSource(HangGuard.Bound);
            await facade.StartFullGameAsync(maxTurns: 20, ct: hang.Token, rng: new GameRandom(seed));
            await facade.FullGameTask!;
        }

        triggered.Should().BeGreaterThan(5, "another green creature enters beside an Ivy Lane Denizen many times");
        counters.Should().BeGreaterThan(5, "the bot names a target, and the counter is put on it");
    }
}
