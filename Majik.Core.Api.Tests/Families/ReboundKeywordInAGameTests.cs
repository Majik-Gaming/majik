using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ReboundKeywordInAGameTests
{
    [ProvesKeywordMechanism(KeywordEnforcement.ReboundReplacement, "Faithless Salvaging", "Rebound")]
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SalvagingDrawsEvenWithAnEmptyHandAndDrawsAgainAtUpkeep(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var alice = game.Alice;
        var card = game.Place(alice, "Faithless Salvaging", ZoneType.Hand);
        var firstDraw = game.Place(alice, "Mountain", ZoneType.Library);
        var upkeepDraw = game.Place(alice, "Island", ZoneType.Library);
        game.AddMana(alice, "1R");

        Assert.True(await game.CastAsync(alice, card));
        Assert.Empty(alice.Zones.Hand.CardsView);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, card.Zone);
        Assert.Same(firstDraw, Assert.Single(alice.Zones.Hand.CardsView));

        game.SetTurn(alice, turn: seats + 1);
        game.Script(alice).QueueYesNo(true);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Equal(ZoneType.Graveyard, firstDraw.Zone);
        Assert.Same(upkeepDraw, Assert.Single(alice.Zones.Hand.CardsView));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DistortionStrikePumpsAndMakesTwoDifferentCreaturesUnblockable(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        await PlayPump("Distortion Strike", 1);
    }

    internal static async Task PlayPump(string name, int power)
    {
        using var game = new TestGame(bob: new TestSeat(Deck: ScenarioKit.Library));
        var alice = game.Alice;
        var first = Assert.IsAssignableFrom<Permanent>(game.Place(alice, "Grizzly Bears"));
        var second = Assert.IsAssignableFrom<Permanent>(game.Place(alice, "Hill Giant"));
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var spell = await ScenarioKit.Cast(game, alice, name, SpellLines.Mana(row.ManaCost), first);
        await game.ResolveAsync();

        Assert.Equal(2 + power, first.GetEffectivePower());
        Assert.True(game.Services.Effects.HasRestriction(first, CombatRestriction.CannotBeBlocked));
        Assert.Equal(3, second.GetEffectivePower());
        Assert.Equal(ZoneType.Exile, spell.Zone);

        await game.RunTurnAsync(game.Bob);
        game.SetTurn(alice, turn: game.Players.Count + 1);
        game.Script(alice).QueueYesNo(true);
        game.Script(alice).QueueTargets([second]);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(2, first.GetEffectivePower());
        Assert.False(game.Services.Effects.HasRestriction(first, CombatRestriction.CannotBeBlocked));
        Assert.Equal(3 + power, second.GetEffectivePower());
        Assert.True(game.Services.Effects.HasRestriction(second, CombatRestriction.CannotBeBlocked));
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ElasticityCanChooseTheOtherModeAtUpkeep(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var alice = game.Alice;
        var bear = game.Place(game.Bob, "Grizzly Bears");
        var shock = game.Place(alice, "Shock", ZoneType.Graveyard);
        game.Script(alice).QueueMode(0);
        var spell = await ScenarioKit.Cast(game, alice, "Fantastic Elasticity", "2U", bear);
        await game.ResolveAsync();

        Assert.Contains(bear, game.Bob.Zones.Hand.CardsView);
        Assert.Equal(ZoneType.Graveyard, shock.Zone);
        Assert.Equal(ZoneType.Exile, spell.Zone);

        game.SetTurn(alice, turn: seats + 1);
        game.Script(alice).QueueYesNo(true);
        game.Script(alice).QueueMode(1);
        game.Script(alice).QueueTargets([shock]);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Contains(shock, alice.Zones.Hand.CardsView);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StaggershockDealsTwoToAPlayerAndThenTwoToACreature(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var alice = game.Alice;
        var victim = game.Place(game.Bob, "Grizzly Bears");
        var spell = await ScenarioKit.Cast(game, alice, "Staggershock", "2R", game.Bob);
        await game.ResolveAsync();

        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, victim.Zone);
        Assert.Equal(ZoneType.Exile, spell.Zone);

        game.SetTurn(alice, turn: seats + 1);
        game.Script(alice).QueueYesNo(true);
        game.Script(alice).QueueTargets([victim]);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task TheBotRecastsABlinkThatDrawsACard(string strategy)
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ScenarioKit.Library));
        var alice = game.Alice;
        var wall = game.Place(alice, "Wall of Omens");
        var spell = game.Place(alice, "Ephemerate", ZoneType.Hand);
        Assert.Equal(1, CastJudge.ReboundValue(game.Context(alice), spell));
        game.AddMana(alice, "W");
        Assert.True(await game.CastAsync(alice, spell, wall));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, spell.Zone);
        Assert.Single(alice.Zones.Hand.CardsView);
        game.SetAgent(alice, Majik.Bot.BotSeat.Create(alice, "Burn", 1, strategy));
        game.SetTurn(alice, turn: 3);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(2, alice.Zones.Hand.Count);
    }

    // CR 712.11. The entry ability of a two-faced card is on its front face, and the bots read it there.
    [Theory]
    [InlineData("heuristic", "Witch Enchanter", ZoneType.Graveyard)]
    [InlineData("mcts", "Witch Enchanter", ZoneType.Graveyard)]
    [InlineData("heuristic", "Hill Giant", ZoneType.Exile)]
    [InlineData("mcts", "Hill Giant", ZoneType.Exile)]
    public async Task TheBotRecastsABlinkOnlyForAnEntryThatHelps(string strategy, string creature, ZoneType end)
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ScenarioKit.Library));
        var alice = game.Alice;
        var own = game.Place(alice, creature);
        var spell = await ScenarioKit.Cast(game, alice, "Ephemerate", "W", own);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, spell.Zone);
        var stone = game.Place(game.Bob, "Mind Stone");

        game.SetAgent(alice, Majik.Bot.BotSeat.Create(alice, "Burn", 1, strategy));
        game.SetTurn(alice, turn: 3);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(end, spell.Zone);
        Assert.Equal(end == ZoneType.Graveyard ? ZoneType.Graveyard : ZoneType.Battlefield, stone.Zone);
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task TheBotSavesACreatureWithABlinkFromItsHand(string strategy)
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = game.Place(alice, "Grizzly Bears");
        game.Place(alice, "Plains");
        var spell = game.Place(alice, "Ephemerate", ZoneType.Hand);
        game.SetAgent(alice, Majik.Bot.BotSeat.Create(alice, "Burn", 1, strategy));

        await ScenarioKit.Cast(game, bob, "Lightning Bolt", "R", bears);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, bears.Zone);
        Assert.Equal(ZoneType.Exile, spell.Zone);
    }

    [Fact]
    public void WorldAtWarStillNeedsItsExtraCombatLine()
    {
        var repo = EmbeddedCardRepository.Shared;
        const string name = "World at War";
        Assert.Single(CardPlayability.RefusedIn([name], repo, seats: 2));
        Assert.Single(CardPlayability.RefusedIn([name], repo, seats: 4));
        var card = repo.GetByName(name)!;
        var generated = DefinitionGenerator.Generate(card);

        Assert.Null(generated.Card);
        Assert.Contains(generated.Refusals, reason => reason.StartsWith("line 1 ", StringComparison.Ordinal));
    }
}
