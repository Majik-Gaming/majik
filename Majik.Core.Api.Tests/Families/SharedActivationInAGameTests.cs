using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "Plays printed shared abilities at the table.")]
public sealed class SharedActivationInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WellOfKnowledgeDrawsForEachActivatorInTheirDrawStep(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        using var scope = game.Game.EnterScope();
        var card = Assert.IsType<CardEntity>(EmbeddedCardRepository.Shared.GetByName("Well of Knowledge"));
        var family = new SimpleActivationFamily();
        var definition = CardDefinition.Artifact(card.Name, "{3}");
        if (family.Read(card, Assert.Single(PrintedLines.Of(card), line => line.Number == 1).Text) is { } reading && family.From(reading) is { } frame)
            definition.WithAbility(frame);
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));

        foreach (var player in game.Players) game.AddMana(player, "{4}");
        foreach (var activator in game.Players.Reverse())
        {
            game.SetTurn(activator, StepStateType.Draw);
            Assert.Contains(PriorityLegalActions.Build(game.Context(activator)).ActivatableAbilities,
                offer => offer.PermanentInstanceId == source.InstanceId);
            var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
            foreach (var other in game.Players.Where(player => player != activator))
            {
                Assert.DoesNotContain(PriorityLegalActions.Build(game.Context(other)).ActivatableAbilities,
                    offer => offer.AbilityId == ability.Id);
                Assert.Contains("during your draw step", ActivationLegality.Check(ability, other, game.Context(other)).ErrorMessage);
                Assert.False(await game.ActivateAsync(other, ability));
            }

            game.SetTurn(activator);
            Assert.False(await game.ActivateAsync(activator, ability));
            game.SetTurn(activator, StepStateType.Draw);

            var before = activator.Zones.Hand.Count;
            for (var i = 0; i < 2; i++)
            {
                Assert.True(await game.ActivateAsync(activator, ability));
                Assert.Same(activator, Assert.Single(game.Services.Stack.GetAll()).Controller);
                await game.ResolveAsync();
            }
            Assert.Equal(before + 2, activator.Zones.Hand.Count);
            Assert.Equal(0, activator.ManaPool.Total);
        }
    }

    [Theory]
    [InlineData("", true, true, true)]
    [InlineData(" but only as a sorcery", true, false, false)]
    [InlineData(" but only during their turn", true, false, true)]
    [InlineData(" but only during their draw step", false, false, false)]
    [InlineData(" but only during any upkeep step", false, true, false)]
    public async Task EveryWindowUsesTheActivatorsTurnOrTheNamedStep(string window, bool main, bool otherUpkeep, bool busyMain)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var printed = "{1}: Draw a card. Any player may activate this ability" + window + ".";
        var card = new CardEntity { Name = "Timing fixture", TypeLine = "Artifact", OracleText = printed };
        var family = new SimpleActivationFamily();
        var definition = CardDefinition.Artifact(card.Name, "{3}");
        if (family.Read(card, printed) is { } row && family.From(row) is { } frame)
            definition.WithAbility(frame);
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var guest = game.Players.Last();

        bool Offered() => PriorityLegalActions.Build(game.Context(guest)).ActivatableAbilities.Any(offer => offer.AbilityId == ability.Id);
        game.AddMana(guest, "3");
        game.SetTurn(guest);
        Assert.Equal(main, Offered());
        var spell = game.Place(guest, "Divination", ZoneType.Hand);
        game.AddMana(guest, "U");
        Assert.True(await game.CastAsync(guest, spell));
        Assert.Equal(busyMain, Offered());
        await game.ResolveAsync();

        game.SetTurn(game.Bob, StepStateType.Upkeep);
        Assert.Equal(otherUpkeep, Offered());
        game.SetTurn(game.Bob, StepStateType.Draw);
        Assert.Equal(window.Length == 0, Offered());
        game.SetTurn(guest, StepStateType.Draw);
        Assert.Equal(window != " but only as a sorcery" && window != " but only during any upkeep step", Offered());
        var unsupported = printed[..^1] + " and only once each turn.";
        Assert.Null(family.Read(new CardEntity { Name = card.Name, TypeLine = card.TypeLine, OracleText = unsupported }, unsupported));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AGuestSacrificesTheirOwnLandAndOwnsTheTokenTheyMake(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var guest = game.Players.Last();
        var excavation = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Excavation"));
        var cluster = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Saproling Cluster"));
        var island = game.Place(game.Alice, "Island");
        var forest = game.Place(guest, "Forest");
        var discard = game.Place(guest, "Lightning Bolt", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(guest, "2");

        Assert.True(await game.ActivateAsync(guest, Assert.Single(excavation.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, forest.Zone);
        Assert.Equal(ZoneType.Battlefield, island.Zone);
        Assert.Equal(2, guest.Zones.Hand.Count);
        Assert.Empty(game.Alice.Zones.Hand.GetCards());

        game.Script(guest).QueueFromHand(discard);
        Assert.True(await game.ActivateAsync(guest, Assert.Single(cluster.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, discard.Zone);
        var token = Assert.Single(guest.Zones.Battlefield.CardsView.OfType<Permanent>());
        Assert.True(token.IsToken);
        Assert.Same(guest, token.Owner);
        Assert.Same(guest, token.Controller);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BotsUseAnOpponentsWellWithSpareManaInTheirDrawStep(int seats, bool client)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var guest = game.Players.Last();
        var well = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Well of Knowledge"));
        IPlayerAgent bot = client ? new BotPlayerAgent(guest, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 27))
            : new HeuristicBotAgent();
        game.AddMana(guest, "2");
        game.SetTurn(game.Alice, StepStateType.Draw);
        Assert.Equal(PriorityAction.Pass, await bot.ChoosePriorityActionAsync(game.Context(guest)));
        game.SetTurn(guest, StepStateType.Draw);
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(guest)));
        Assert.Same(well, action.Ability.Source);
        Assert.True(await game.ActAsync(guest, action));
        await game.ResolveAsync();
        Assert.Single(guest.Zones.Hand.GetCards());
    }
}
