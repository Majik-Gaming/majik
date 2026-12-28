using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Api;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

/// <summary>
/// The built-in bot (<see cref="BotPlayerAgent"/>) suspends cards (CR 702.62)
/// in a real game, with deck-built cards, and they are cast when their last
/// time counter is removed.
/// </summary>
public sealed class SuspendBotTests
{
    private static readonly EmbeddedCardRepository Repo = new();

    private static List<ICard> Deck(params (string Name, int Count)[] cards) =>
        cards.SelectMany(c => Enumerable.Range(0, c.Count)
                .Select(_ => DeckCardShellBuilder.Build(Repo.GetByName(c.Name)
                    ?? throw new InvalidOperationException($"no card named {c.Name}"))))
            .ToList();

    // Bob plays lands only, so the game lasts until the suspended card is cast.
    private static async Task<(List<(string Name, bool FromSuspend)> Casts, List<string> Drained)> PlayAsync(
        List<ICard> alice, string archetype, int turns, string? inGraveyard = null, int seats = 2)
    {
        var setup = new List<SeatSetup> { new("Alice", alice), new("Bob", Deck(("Forest", 40))) };
        if (seats == 4)
        {
            setup.Add(new("Carol", Deck(("Forest", 40))));
            setup.Add(new("Dave", Deck(("Forest", 40))));
        }
        using var facade = GameFacade.Create(new GameSetup(setup, Repo, new()));
        if (inGraveyard is not null)
        {
            var card = facade.Alice.Zones.Library.GetCards().Single(c => c.Name == inGraveyard);
            facade.Alice.Game!.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Graveyard);
        }
        facade.ReplaceAliceAgent(new BotPlayerAgent(
            facade.Alice, new BotConfig(archetype, Strategy: "heuristic", RandomSeed: 1)));
        for (var i = 1; i < seats; i++)
        {
            var player = facade.Seats[i];
            facade.ReplaceAgent(player.Id, new BotPlayerAgent(
                player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: i + 1)));
        }
        var casts = new List<(string Name, bool FromSuspend)>();
        var drained = new List<string>();
        facade.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (ReferenceEquals(e.Spell.Controller, facade.Alice))
                lock (casts) casts.Add((e.Spell.Card.Name, (e.Spell as Majik.Core.Spells.Spell)?.WasCastFromSuspend == true));
        });
        facade.EventBus.Subscribe<SuspendCounterDrainedEvent>(e =>
        {
            if (ReferenceEquals(e.Owner, facade.Alice))
                lock (drained) drained.Add(e.Card.Name);
        });

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await facade.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: turns, ct: cts.Token, rng: new GameRandom(7));
        await facade.FullGameTask!;
        return (casts, drained);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Bot_SuspendsLivingEnd_AndCastsItIfItCanReturnACreature(bool returnCreature)
    {
        var (casts, drained) = await PlayAsync(Deck(("Swamp", 24), ("Living End", 16), ("Grizzly Bears", returnCreature ? 1 : 0)),
            "LivingEnd", 16, returnCreature ? "Grizzly Bears" : null);

        drained.Should().Contain("Living End");
        if (returnCreature) casts.Should().Contain(c => c.Name == "Living End" && c.FromSuspend);
        else casts.Should().NotContain(c => c.Name == "Living End");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Bot_SuspendsTheDefinedAncestralVisionAndCastsIt(int seats)
    {
        var (casts, drained) = await PlayAsync(
            Deck(("Island", 24), ("Ancestral Vision", 16)), "Default", 7 * seats, seats: seats);

        drained.Should().Contain("Ancestral Vision");
        casts.Should().Contain(c => c.Name == "Ancestral Vision" && c.FromSuspend);
        TriggeredAbility.CrossTargetReads.Should().BeEmpty();
    }

    [Fact]
    public async Task Bot_SuspendsLotusBloom_ForNoMana()
    {
        // Lotus Bloom: Suspend 3—{0}.
        var (casts, _) = await PlayAsync(Deck(("Plains", 24), ("Lotus Bloom", 16)), "Default", 10);

        casts.Should().Contain(c => c.Name == "Lotus Bloom" && c.FromSuspend);
    }

    [Theory]
    [InlineData("Plunder", "Forest", true, false)]
    [InlineData("Plunder", "Forest", false, false)]
    [InlineData("Shivan Meteor", "Grizzly Bears", true, false)]
    [InlineData("Shivan Meteor", "Grizzly Bears", false, false)]
    [InlineData("Plunder", "Forest", true, true)]
    [InlineData("Plunder", "Forest", false, true)]
    [InlineData("Shivan Meteor", "Grizzly Bears", true, true)]
    [InlineData("Shivan Meteor", "Grizzly Bears", false, true)]
    public async Task TheBotsCastFromSuspendOnlyWhenTheOpponentHasATarget(
        string name, string targetName, bool engineBot, bool opposingTarget)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        game.SetTurn(alice);
        var spell = (Card)game.Place(alice, name, ZoneType.Hand);
        var target = game.Place(opposingTarget ? game.Bob : alice, targetName);
        game.AddMana(alice, "{5}{R}{R}");

        var offers = LegalActionEnumerator.ForPriority(game.Context(alice), alice).OfType<PriorityAction.CastSpell>()
            .Where(cast => ReferenceEquals(cast.Card, spell)).ToArray();
        var suspend = offers.Single(cast => cast.AlternativeCost is SuspendAlternativeCost);
        if (!opposingTarget) offers.Should().ContainSingle("the special action does not need a worthwhile target");

        (await game.ActAsync(alice, suspend)).Should().BeTrue();
        spell.Zone.Should().Be(ZoneType.Exile);
        var turns = spell.SuspendTimeCounters!.Value;
        game.SetAgent(alice, engineBot ? new HeuristicBotAgent()
            : new BotPlayerAgent(alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1)));
        var drains = game.Record<SuspendCounterDrainedEvent>();
        var casts = game.Record<SpellCastEvent>();

        for (var upkeep = 1; upkeep <= turns; upkeep++)
        {
            game.SetTurn(alice, turn: upkeep * 2 + 1);
            await game.BeginStepAsync(StepStateType.Upkeep);
        }

        drains.Should().ContainSingle(e => ReferenceEquals(e.Card, spell));
        casts.Count(e => ReferenceEquals(e.Spell.Card, spell)).Should().Be(opposingTarget ? 1 : 0);
        spell.Zone.Should().Be(opposingTarget ? ZoneType.Graveyard : ZoneType.Exile);
        target.Zone.Should().Be(opposingTarget ? ZoneType.Graveyard : ZoneType.Battlefield);
    }
}
