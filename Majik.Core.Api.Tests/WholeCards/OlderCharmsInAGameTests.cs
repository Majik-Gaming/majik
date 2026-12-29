using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class OlderCharmsInAGameTests
{
    // CR 400.3 — a stolen creature goes to its owner's library.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BantCharmPutsTheCreatureAtTheBottomOfItsOwnersLibrary(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var owner = game.Players[^1];
        var creature = (Permanent)game.Place(owner, "Grizzly Bears");
        var next = game.Place(owner, "Forest", ZoneType.Library);
        creature.ChangeController(game.Alice);
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueMode(1);
        await ScenarioKit.Cast(game, game.Alice, "Bant Charm", "GWU", creature);
        await game.ResolveAsync();

        Assert.Equal(new[] { next, creature }, owner.Zones.Library.GetCards());
        Assert.DoesNotContain(creature, game.Alice.Zones.Library.GetCards());
    }

    // CR 701.8c, 704.5b — an unsuccessful required draw loses the game.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EsperCharmsEmptyDrawLosesTheGame(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueMode(1);
        await ScenarioKit.Cast(game, game.Alice, "Esper Charm", "WUB");
        await game.ResolveAsync();

        Assert.True(game.Alice.HasLost);
    }

    // CR 609.3 — the player discards as many cards as they can.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EsperCharmDiscardsTheLoneCardInTheTargetsHand(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var target = game.Players[^1];
        var discarded = game.Place(target, "Plains", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueMode(2);
        await ScenarioKit.Cast(game, game.Alice, "Esper Charm", "WUB", target);
        await game.ResolveAsync();

        Assert.Empty(target.Zones.Hand.GetCards());
        Assert.Contains(discarded, target.Zones.Graveyard.GetCards());
    }

    // CR 700.2e — both choices are required and have to be distinct.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KolaghansCommandOffersExactlyTwoDistinctModes(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var creature = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Bob, "Plains", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueModes([0, 1]);
        var log = new DecisionLog();
        log.Attach(game.Game);
        await ScenarioKit.Cast(game, game.Alice, "Kolaghan's Command", "1BR", creature, game.Bob);
        var prompt = Assert.Single(log.Entries.Select(entry => entry.Decision).OfType<ChooseOption>()
            .Where(option => option.Context.Reason == DecisionReason.Modes));

        Assert.Equal(4, prompt.Options.Count);
        Assert.False(prompt.Check([0]).IsLegal);
        Assert.False(prompt.Check([0, 0]).IsLegal);
        Assert.True(prompt.Check([0, 1]).IsLegal);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, creature.Zone);
    }

    // CR 608.2c — the modes happen in printed order, even if they were announced in another order.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KolaghansCommandDiscardsBeforeItDealsDamage(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var target = game.Players[^1];
        game.Place(target, "Plains", ZoneType.Hand);
        var command = game.Place(game.Alice, "Kolaghan's Command", ZoneType.Hand);
        game.SetTurn(game.Alice);
        var context = game.Context(game.Alice);
        var modes = context.SpellDefinitions!(command, game.Alice)!.Modes.ToList();
        var damage = modes.FindIndex(mode => mode.Contains("deals 2 damage", StringComparison.Ordinal));
        var discard = modes.FindIndex(mode => mode.Contains("discards a card", StringComparison.Ordinal));
        Assert.True(damage >= 0 && discard >= 0);
        game.Script(game.Alice).QueueModes([damage, discard]);
        game.AddMana(game.Alice, "1BR");
        var seen = new List<string>();
        game.Services.EventBus.Subscribe<DiscardedEvent>(_ => seen.Add("discard"));
        game.Services.EventBus.Subscribe<DamageDealtEvent>(_ => seen.Add("damage"));

        Assert.True(await game.CastAsync(game.Alice, command, target, target));
        await game.ResolveAsync();

        Assert.Equal(new[] { "discard", "damage" }, seen);
    }
}
