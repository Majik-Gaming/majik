using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// The client's bot and "Sacrifice [a permanent]: Put +1/+1 counters on ..." (CR 701.21a): it weighs what it would give up,
/// whatever kinds of permanent the cost takes, so it keeps its creatures and lands and takes only a trade that gains.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class CounterSacrificeBotActivationTests
{
    private static readonly EmbeddedCardRepository Repo = new();

    [Theory]
    // Creatures only.
    [InlineData("Bloodflow Connoisseur", "Serra Angel", "Grizzly Bears")]
    [InlineData("Voracious Null", "Serra Angel", "Grizzly Bears")]
    [InlineData("Novice Dissector", "Serra Angel", "Grizzly Bears")]
    [InlineData("Deranged Outcast", "Champion of the Parish", "Forest")]
    [InlineData("Myr Scrapling", "Grizzly Bears", "Swamp")]
    // A noncreature artifact beside them also pays: the creatures and the artifact are still weighed.
    [InlineData("Bartolomé del Presidio", "Serra Angel", "Mind Stone")]
    [InlineData("Hammerhead, Maggia Boss", "Grizzly Bears", "Mind Stone")]
    [InlineData("Defiant Salvager", "Serra Angel", "Mind Stone")]
    [InlineData("Dreadmobile", "Serra Angel", "Mind Stone")]
    [InlineData("Dreadmalkin", "Serra Angel", "Chandra, Torch of Defiance")]
    // A land.
    [InlineData("Mire Shade", "Swamp", "Grizzly Bears")]
    public async Task ItGivesUpNothingWorthMoreThanTheCounters(string source, string kept, string beside)
    {
        var sacrificed = await Play(source, [source, kept, beside, "Swamp", "Swamp", "Swamp", "Forest"]);

        sacrificed.Should().BeEmpty();
    }

    // Undying: the Wolf comes back, once, so the trade is free once and the bot stops.
    [Theory]
    [InlineData("Bloodflow Connoisseur")]
    [InlineData("Hungry Ghoul")]
    [InlineData("Bartolomé del Presidio")]
    public async Task ItGivesUpACreatureThatReturns_Once(string source)
    {
        var sacrificed = await Play(source, [source, "Young Wolf", "Mind Stone", "Swamp", "Swamp", "Swamp"]);

        sacrificed.Should().Equal("Young Wolf");
    }

    /// <summary>One turn of the bot with <paramref name="battlefield"/>; what left it for the graveyard.</summary>
    private static async Task<List<string>> Play(string source, string[] battlefield)
    {
        static List<ICard> Deck(IEnumerable<string> names) =>
            names.Select(name => DeckCardShellBuilder.Build(Repo.GetByName(name)!)).ToList();
        using var facade = GameFacade.Create("Alice", "Bob", Deck(battlefield.Concat(Enumerable.Repeat("Swamp", 30))),
            Deck(Enumerable.Repeat("Wastes", 30)), cardRepo: Repo);
        facade.ReplaceAliceAgent(Majik.Bot.BotSeat.Create(facade.Alice, "Default", 1));
        facade.ReplaceBobAgent(Majik.Bot.BotSeat.Create(facade.Bob, "Default", 2));
        foreach (var name in battlefield)
        {
            var card = facade.Alice.Zones.Library.GetCards().First(c => c.Name == name);
            facade.Alice.Zones.Library.RemoveCard(card);
            StartingPosition.Put(facade, facade.Alice, card, ZoneType.Battlefield);
            ((Permanent)card).ClearSummoningSickness();
        }

        var gone = new List<string>();
        facade.EventBus.Subscribe<Majik.Core.Events.CardMovedEvent>(moved =>
        {
            if (moved.FromZone == ZoneType.Battlefield && moved.ToZone == ZoneType.Graveyard) lock (gone) gone.Add(moved.Card.Name);
        });
        await facade.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(3));
        await facade.FullGameTask!.WaitAsync(HangGuard.Bound);
        return gone;
    }
}
