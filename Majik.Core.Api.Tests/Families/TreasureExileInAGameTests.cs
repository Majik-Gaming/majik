using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(TreasureExileActivationFamily.FamilyName)]
public sealed partial class TreasureExileInAGameTests
{
    private const string FaceBreaker = "Professional Face-Breaker";
    private const string FamilyId = "line." + TreasureExileActivationFamily.FamilyName;
    private const string Heroes = "Heroes for Hire";

    [Fact]
    public async Task ThePrintedCardCanUseOneTreasureForOneLand()
    {
        var row = EmbeddedCardRepository.Shared.GetByName(FaceBreaker)!;
        var generated = DefinitionGenerator.Generate(row);
        Assert.True(generated.Card is not null, string.Join("\n", generated.Refusals));

        using var game = Table(2, ["Forest"]);
        var source = game.Place(game.Alice, DefinitionBuild.Build(generated.Card.Definition, game.Alice));
        var treasure = TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());

        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.False(await game.ActivateAsync(game.Alice, ability));
        Assert.NotEqual(ZoneType.Battlefield, treasure.Zone);
        await game.ResolveAsync();

        var land = Assert.Single(game.Alice.Zones.Exile.CardsView);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land)));
        Assert.Equal(ZoneType.Battlefield, land.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public async Task AStolenSourceCanPayWithAStolenOrNewlyTypedNontokenTreasure(int seats, bool gainedSubtype)
    {
        using var game = Table(seats, ["Grizzly Bears"]);
        var source = (Permanent)game.Place(game.Bob, FaceBreaker);
        var builder = CardDefinition.Artifact("Treasure fixture", "{0}");
        if (!gainedSubtype) builder.WithSubtype(CardSubtype.Treasure);
        var payment = (Permanent)game.Place(game.Bob, DefinitionBuild.Build(builder.Build(), game.Bob));
        var opposingTreasure = TokenFactory.CreateTreasure(game.Bob, game.Services.Zones);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
        game.Services.Effects.Register(ControlEffects.Gain(payment, game.Alice));
        if (gainedSubtype) game.Services.Effects.Register(TypeEffects.AddSubtype(payment, CardSubtype.Treasure));

        Assert.True(await Activate(game, source));
        Assert.Contains(payment, game.Bob.Zones.Graveyard.CardsView);
        Assert.Contains(opposingTreasure, game.Bob.Zones.Battlefield.CardsView);
        game.Leave(source, ZoneType.Graveyard);
        if (seats == 4) game.Game.Leave(game.Carol, LeaveReason.Conceded);
        await game.ResolveAsync();

        var bear = Assert.IsAssignableFrom<Card>(Assert.Single(game.Alice.Zones.Exile.CardsView));
        var cast = new PriorityAction.CastSpell(bear, [], AlternativeCost:
            new ExileCastAlternativeCost("from exile", bear.RuntimeExileCastCost!));
        Assert.False(await game.ActAsync(game.Alice, cast));
        game.AddMana(game.Alice, "1G");
        game.SetTurn(game.Alice, StepStateType.BeginningOfCombat);
        Assert.False(await game.ActAsync(game.Alice, cast));
        game.SetTurn(game.Alice, StepStateType.PostCombatMain);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();
        Assert.Contains(bear, game.Alice.Zones.Battlefield.CardsView);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public async Task ACounterDoesNotRefundTheCostAndACopyDoesNotPayAgain(bool copy)
    {
        using var game = Table(4, ["Forest", "Island"]);
        var source = game.Place(game.Alice, FaceBreaker);
        var treasure = TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        Assert.True(await Activate(game, source));

        if (copy)
        {
            using var scope = game.Game.EnterScope();
            OntoTheStack.CopyActivation(game.Services.Stack, Assert.IsType<StackActivation>(game.Services.Stack.Top),
                game.Alice, game.Services.EventBus);
        }
        else
        {
            await ScenarioKit.Cast(game, game.Bob, "Disallow", "1UU", Assert.Single(game.Services.Stack.TargetableOnStack()));
        }

        await game.ResolveAsync();
        Assert.NotEqual(ZoneType.Battlefield, treasure.Zone);
        Assert.Equal(copy ? 2 : 0, game.Alice.Zones.Exile.CardsView.Count);
        Assert.Equal(copy ? 0 : 2, game.Alice.Zones.Library.Count);
        if (!copy) return;

        // Exile permissions are for the original objects (CR 400.7); cleanup ends the surviving grant (CR 514.2).
        var first = Assert.IsAssignableFrom<Card>(game.Alice.Zones.Exile.CardsView[0]);
        var second = Assert.IsAssignableFrom<Card>(game.Alice.Zones.Exile.CardsView[1]);
        Assert.Same(game.Alice, first.RuntimeExileLandPlayAllowedPlayer);
        Assert.Same(game.Alice, second.RuntimeExileLandPlayAllowedPlayer);
        game.Services.Zones.MoveCardTo(first, ZoneType.Graveyard);
        game.Services.Zones.MoveCardTo(first, ZoneType.Exile);
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(first)));

        var handLand = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(handLand)));
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(second)));
        await game.BeginStepAsync(StepStateType.End);
        Assert.Same(game.Alice, second.RuntimeExileLandPlayAllowedPlayer);
        await game.BeginStepAsync(StepStateType.Cleanup);
        Assert.Null(second.RuntimeExileLandPlayAllowedPlayer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(FamilyId, Scenario.Replacement)]
    public async Task NothingCanBePlayedWhenTheTopIsAbsentOrItsMoveIsReplaced(bool redirect)
    {
        using var game = Table(2, redirect ? ["Forest"] : []);
        var source = game.Place(game.Alice, FaceBreaker);
        TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        if (redirect)
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Exile,
                (move, _) => move with { ToZone = ZoneType.Graveyard }));
        Assert.True(await Activate(game, source));
        await game.ResolveAsync();
        Assert.Empty(game.Alice.Zones.Exile.CardsView);
        Assert.False(game.Alice.HasLost);
        if (redirect)
        {
            var land = Assert.IsAssignableFrom<Card>(game.Alice.Zones.Graveyard.CardsView.Single(c => c.Name == "Forest"));
            Assert.Null(land.RuntimeExileLandPlayAllowedPlayer);
        }
    }

    [Fact]
    public async Task ManaAndTheAbilityCannotUseTheSameTreasure()
    {
        using var game = Table(2, ["Forest"]);
        var source = game.Place(game.Alice, FaceBreaker);
        var treasure = TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        var mana = treasure.Abilities.OfType<IManaAbility>().First();
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(treasure, mana)));
        Assert.False(await Activate(game, source));

        treasure = TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        mana = treasure.Abilities.OfType<IManaAbility>().First();
        Assert.True(await Activate(game, source));
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(treasure, mana)));
    }

    [Fact]
    public async Task AChoiceAmongOneHundredTreasuresStillPaysWithOnlyTheChosenOne()
    {
        using var game = Table(2, ["Forest"]);
        var source = game.Place(game.Alice, FaceBreaker);
        var treasures = Enumerable.Range(0, 100).Select(_ => TokenFactory.CreateTreasure(game.Alice, game.Services.Zones)).ToArray();
        var chosen = treasures[^1];
        game.Script(game.Alice).QueueChoice(options =>
        {
            Assert.Equal(treasures.Length, options.Count);
            return [chosen];
        });
        Assert.True(await Activate(game, source));
        Assert.NotEqual(ZoneType.Battlefield, chosen.Zone);
        Assert.All(treasures[..^1], token => Assert.Equal(ZoneType.Battlefield, token.Zone));
        await game.ResolveAsync();
        Assert.Single(game.Alice.Zones.Exile.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachDamagedPlayerMakesOneTreasurePerDamageStep(int seats)
    {
        using var game = Table(seats, ["Forest", "Forest", "Forest"]);
        var source = Attacker(game, FaceBreaker);
        var twice = Attacker(game, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.Grant(twice, "Double strike"));
        var attacks = new List<AttackerDeclaration>
        {
            new(source, game.Bob), new(Attacker(game, "Grizzly Bears"), game.Bob), new(twice, game.Bob),
        };
        if (seats == 4) attacks.Add(new(Attacker(game, "Grizzly Bears"), game.Carol));
        game.Script(game.Alice).QueueAttackers(new CombatPlan(attacks));
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(seats == 4 ? 3 : 2, game.Alice.Zones.Battlefield.CardsView.Count(c => c.Name == "Treasure Token"));
        Assert.Equal(12, game.Bob.LifeTotal);
        if (seats == 4) Assert.Equal(18, game.Carol.LifeTotal);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    public async Task BothBotsPreserveNeededManaAndPlayTheirExiledCard(bool clientBot, bool spell, bool neededFromExile)
    {
        string[] cards = [spell ? "Grizzly Bears" : "Forest", .. Enumerable.Repeat("Forest", 8)];
        using var game = Table(4, neededFromExile ? ["Goblin Guide", .. cards] : cards);
        var you = game.Alice;
        var source = game.Place(you, FaceBreaker);
        ICard needed;
        if (neededFromExile)
        {
            TokenFactory.CreateTreasure(you, game.Services.Zones);
            Assert.True(await Activate(game, source));
            await game.ResolveAsync();
            needed = Assert.Single(you.Zones.Exile.CardsView);
        }
        else
        {
            needed = game.Place(you, "Goblin Guide", ZoneType.Hand);
        }
        var treasure = TokenFactory.CreateTreasure(you, game.Services.Zones);
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Default", 1, "heuristic") : new HeuristicBotAgent();

        var activation = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        Assert.False(TreasureExileActivationPolicy.Worth(activation, game.Context(you)));
        var first = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(needed, first.Card);
        Assert.Contains(treasure, you.Zones.Battlefield.CardsView);
        game.SetAgent(you, bot);
        Assert.True(await game.ActAsync(you, first));
        game.SetAgent(you, game.Script(you));
        await game.ResolveAsync();
        Assert.NotEqual(ZoneType.Battlefield, treasure.Zone);

        TokenFactory.CreateTreasure(you, game.Services.Zones);
        if (spell)
        {
            Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(game.Place(you, "Forest", ZoneType.Hand))));
            Assert.IsNotType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
            game.Place(you, "Forest");
        }

        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        var exiled = Assert.Single(you.Zones.Exile.CardsView);
        var play = await bot.ChoosePriorityActionAsync(game.Context(you));
        Assert.Same(exiled, spell ? Assert.IsType<PriorityAction.CastSpell>(play).Card
            : Assert.IsType<PriorityAction.PlayLand>(play).Land);
        game.SetAgent(you, bot);
        Assert.True(await game.ActAsync(you, play));
        game.SetAgent(you, game.Script(you));
        await game.ResolveAsync();
        Assert.Contains(exiled, you.Zones.Battlefield.CardsView);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsCountOtherTreasuresAsAvailableMana(bool clientBot)
    {
        using var game = Table(4, ["Grizzly Bears", .. Enumerable.Repeat("Forest", 8)]);
        var you = game.Alice;
        var source = game.Place(you, FaceBreaker);
        var land = (Permanent)game.Place(you, "Forest", ZoneType.Hand);
        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(land)));
        land.Tap();
        TokenFactory.CreateTreasure(you, game.Services.Zones);
        TokenFactory.CreateTreasure(you, game.Services.Zones);
        var activation = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        Assert.False(TreasureExileActivationPolicy.Worth(activation, game.Context(you)));
        TokenFactory.CreateTreasure(you, game.Services.Zones);

        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Default", 1, "heuristic") : new HeuristicBotAgent();
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(Assert.Single(you.Zones.Exile.CardsView), cast.Card);
        game.SetAgent(you, bot);
        Assert.True(await game.ActAsync(you, cast));
        game.SetAgent(you, game.Script(you));
        await game.ResolveAsync();
        Assert.Contains(cast.Card, you.Zones.Battlefield.CardsView);
        Assert.DoesNotContain(you.Zones.Battlefield.CardsView, card => card.Name == "Treasure Token");
    }

    private static Task<bool> Activate(TestGame game, ICard source) =>
        game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>()));

    private static Permanent Attacker(TestGame game, string name)
    {
        var creature = (Permanent)game.Place(game.Alice, name);
        creature.ClearSummoningSickness();
        return creature;
    }

    private static TestGame Table(int seats, string[] cards)
    {
        var other = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest"]);
        var game = new TestGame(new TestSeat(Deck: cards), other,
            seats >= 3 ? other : null, dave: seats == 4 ? other : null);
        game.SetTurn(game.Alice);
        return game;
    }
}
