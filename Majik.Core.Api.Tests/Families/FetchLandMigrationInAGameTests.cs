using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class FetchLandMigrationInAGameTests
{
    [Theory]
    [InlineData(3, true, false, 0)]
    [InlineData(3, false, true, 2)]
    [InlineData(2, true, true, 1)]
    public async Task TheSearcherAnswersTheFetchedLandsEntryChoice(int life, bool pay, bool tapped, int remaining)
    {
        using var game = new TestGame(alice: new(Life: life, Deck: ["Hallowed Fountain"]));
        var fetch = game.Place(game.Alice, "Flooded Strand");
        var shock = (Permanent)game.Alice.Zones.Library.GetCards().Single();
        game.Script(game.Alice).QueueYesNo(pay);
        var questions = new List<YesNo>();
        game.Services.Decisions.Decided += entry =>
        {
            if (entry.Decision is YesNo { Context.Reason: DecisionReason.AsEnters } offered) questions.Add(offered);
        };
        var paidFrom = new List<ZoneType>();
        bool? arrivedTapped = null;
        game.Services.EventBus.Subscribe<LifePaidEvent>(e =>
        {
            if (e.Amount == 2) paidFrom.Add(shock.Zone);
        });
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.Card == shock && e.ToZone == ZoneType.Battlefield) arrivedTapped = shock.IsTapped;
        });

        (await game.ActivateAsync(game.Alice, Activation(fetch))).Should().BeTrue();
        var stackAbility = game.Services.Stack.Top.Should().BeAssignableTo<IActivatedAbility>().Subject;
        StateSnapshotter.BuildActivatedAbilityDescription(stackAbility, game.Alice).Should()
            .Be("Flooded Strand: {T}, Pay 1 life, Sacrifice this land: Search your library for a Plains or Island card, put it onto the battlefield, then shuffle.");
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(remaining);
        arrivedTapped.Should().Be(tapped);
        shock.Controller.Should().BeSameAs(game.Alice);
        if (life == 3)
        {
            var question = questions.Should().ContainSingle().Which;
            question.For.Should().BeSameAs(game.Alice);
            question.Context.Prompt.Should().Be("Pay 2 life for Hallowed Fountain to enter untapped?");
        }
        else questions.Should().BeEmpty("Rule 119.4 precludes paying 2 life with 1 life left");
        paidFrom.Should().Equal(life == 3 && pay ? [ZoneType.Library] : [],
            "Rule 614.12a puts the choice and payment before entry");
    }

    [Fact]
    public async Task PayingTheFetchCostAtOneLifeLosesBeforeTheSearch()
    {
        using var game = new TestGame(alice: new(Life: 1, Deck: ["Hallowed Fountain"]));
        var land = game.Place(game.Alice, "Flooded Strand");

        (await game.ActivateAsync(game.Alice, Activation(land))).Should().BeTrue("Rule 119.4 allows its entire life total");
        await game.ResolveAsync();

        game.Alice.HasLost.Should().BeTrue("Rule 704.5a is checked before the ability can resolve");
        game.Script(game.Alice).LibraryPicksSeen.Should().BeEmpty();
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
    }

    [Fact]
    public async Task AForbiddenSearchStillShuffles_AndTheCostsStayPaid()
    {
        using var game = new TestGame(alice: new(Deck: ["Island", "Swamp"]));
        var restriction = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(RuleEffects.LimitLibrarySearch(restriction, topCards: 0));
        var fetch = game.Place(game.Alice, "Flooded Strand");
        var shuffled = game.Record<LibraryShuffledEvent>();

        (await game.ActivateAsync(game.Alice, Activation(fetch))).Should().BeTrue();
        await game.ResolveAsync();

        fetch.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(19);
        game.Alice.Zones.Library.GetCards().Should().HaveCount(2);
        game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
        game.Script(game.Alice).LibraryPicksSeen.Should().BeEmpty();
        shuffled.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice,
            "Rules 101.2, 609.3 and 701.24a still carry out the unconditional shuffle");
    }

    [Fact]
    public async Task WhoeverControlsItPaysAndSearchesTheirOwnLibrary()
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]), bob: new(Deck: ["Plains", "Swamp"]));
        var fetch = ControlledNotOwned.Put(game, owner: game.Alice, controller: game.Bob, "Flooded Strand");
        var shuffled = game.Record<LibraryShuffledEvent>();

        (await game.ActivateAsync(game.Bob, Activation(fetch))).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Graveyard.GetCards().Should().Equal([fetch], "Rule 701.21a: it goes to its owner's graveyard");
        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((20, 19));
        game.Bob.Zones.Battlefield.GetCards().Select(card => card.Name).Should().Equal(["Plains"]);
        game.Alice.Zones.Library.GetCards().Should().ContainSingle();
        shuffled.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Bob);
    }

    [Theory]
    [InlineData("Blood Moon", false)]
    [InlineData("Urborg, Tomb of Yawgmoth", true)]
    public async Task ALandTypeEffectTakesTheSearchOnlyWhenItReplacesTheTypes(string effect, bool canSearch)
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]));
        var fetch = game.Place(game.Alice, "Flooded Strand");
        var search = Activation(fetch);
        await game.EnterAsync(game.Bob, effect);

        (await game.ActivateAsync(game.Alice, search)).Should().Be(canSearch,
            "Rule 305.7: a land set to a basic type loses its abilities, one that gains a type keeps them");
        game.Alice.LifeTotal.Should().Be(canSearch ? 19 : 20);
    }

    [Fact]
    public async Task AForbiddenSacrificeMakesTheEntireActivationUnpayable()
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]));
        var fetch = (Permanent)game.Place(game.Alice, "Flooded Strand");
        game.Services.Effects.Register(RuleEffects.CantBeSacrificed(fetch, Selector.Source));

        (await game.ActivateAsync(game.Alice, Activation(fetch))).Should().BeFalse("Rule 118.3 requires the entire cost");

        fetch.Zone.Should().Be(ZoneType.Battlefield);
        fetch.IsTapped.Should().BeFalse();
        game.Alice.LifeTotal.Should().Be(20);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task AStackedFetchCanEnterTheSameShockLandDifferentlyInAFork()
    {
        using var game = new TestGame(alice: new(Life: 3, Deck: ["Hallowed Fountain"]), carol: new(), dave: new());
        var fetch = game.Place(game.Alice, "Flooded Strand");
        var shock = (Permanent)game.Alice.Zones.Library.GetCards().Single();
        (await game.ActivateAsync(game.Alice, Activation(fetch))).Should().BeTrue();
        var fork = SandboxGame.From(game.Players, new GameRandom(17), _ =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            script.QueueYesNo(false);
            return script;
        }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        shock.Zone.Should().Be(ZoneType.Library);
        game.Alice.LifeTotal.Should().Be(2);
        var copy = (Permanent)fork.State.CardMap[shock.InstanceId];
        copy.Zone.Should().Be(ZoneType.Battlefield);
        copy.IsTapped.Should().BeTrue();
        fork.State.PlayerFor(game.Alice).LifeTotal.Should().Be(2);
    }

    private static ActivatedAbility Activation(ICard land) => land.Abilities.OfType<ActivatedAbility>().Single();
}
