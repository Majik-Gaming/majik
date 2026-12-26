using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class MayTapInAGameTests
{
    private const string OnCast = "Whenever you cast an instant or sorcery spell";
    private const string DrawForTwo = "you may tap two untapped creatures you control. If you do, draw a card";

    private static TestGame New(int seats)
    {
        var deck = new TestSeat(Deck: ScenarioKit.Library);
        return new TestGame(deck, deck, seats >= 3 ? deck : null, dave: seats == 4 ? deck : null);
    }

    private static Permanent OnCasting(TestGame game, Player player, string instruction) =>
        (Permanent)game.Place(player, (Card)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Tapping", "", 2, 4)
                .WithAbility(TriggerProductGame.Frame(OnCast, instruction)).Build(), player));

    private static async Task CastShock(TestGame game, Player player) =>
        await ScenarioKit.Cast(game, player, "Shock", "R", player == game.Alice ? game.Bob : game.Alice);

    private static DecisionLog Watch(TestGame game)
    {
        var log = new DecisionLog();
        log.Attach(game.Game);
        return log;
    }

    [Theory]
    [InlineData(2, "pay")]
    [InlineData(2, "decline")]
    [InlineData(3, "pay")]
    [InlineData(4, "pay")]
    [InlineData(4, "decline")]
    [InlineData(4, "short")]
    public async Task TheWholeCostUsesOnlyUntappedCreaturesThePayerControls(int seats, string outcome)
    {
        using var game = New(seats);
        game.SetTurn(game.Alice);
        var source = OnCasting(game, game.Alice, DrawForTwo);
        var fresh = outcome == "short" ? null : (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
        var opponent = (Permanent)game.Place(game.Bob, "Hill Giant");
        var tapped = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        using (game.Game.EnterScope()) Fx.Tap(tapped, game.Alice);
        var log = Watch(game);
        var pay = outcome == "pay";
        if (outcome != "short") game.Script(game.Alice).QueueYesNo(pay);

        await CastShock(game, game.Alice);
        var before = game.Alice.Zones.Hand.Count;
        await game.ResolveAsync();

        var offers = log.Entries.Select(e => e.Decision).OfType<YesNo>().Where(q => q.Offer is not null);
        Assert.Equal(outcome == "short" ? 0 : 1, offers.Count());
        Assert.Equal(pay, source.IsTapped);
        if (fresh is not null)
        {
            Assert.True(fresh.HasSummoningSickness); // CR 302.6 restricts {T}, not this cost.
            Assert.Equal(pay, fresh.IsTapped);
        }
        Assert.True(tapped.IsTapped);
        Assert.False(opponent.IsTapped);
        Assert.Equal(before + (pay ? 1 : 0), game.Alice.Zones.Hand.Count);
    }

    // CR 613.1d, 603.3, 117.5: use the live types and put the tap trigger on the stack after the draw.
    [Fact]
    public async Task AnAnimatedArtifactPaysAndItsTapTriggerWaitsForTheDraw()
    {
        using var game = New(2);
        game.SetTurn(game.Alice);
        OnCasting(game, game.Alice, "you may tap an untapped artifact you control. If you do, draw a card");
        var city = (Permanent)game.Place(game.Alice, "City of Brass");
        await CastShock(game, game.Alice);
        game.Services.Effects.Register(TypeEffects.AddType(city, CardType.Artifact));
        game.Script(game.Alice).QueueYesNo(true);
        var hand = game.Alice.Zones.Hand.Count;
        var handAtTapTrigger = new List<int>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility ability && ReferenceEquals(city, ability.Source))
                handAtTapTrigger.Add(game.Alice.Zones.Hand.Count);
        });
        var life = game.Alice.LifeTotal;

        await game.ResolveAsync();

        Assert.True(city.IsTapped);
        Assert.Equal([hand + 1], handAtTapTrigger);
        Assert.Equal(life - 1, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFiringControllerStillPaysAfterItsSourceMovesOrChangesHands(bool leaves)
    {
        using var game = New(4);
        game.SetTurn(game.Bob);
        var source = OnCasting(game, game.Alice, DrawForTwo);
        using (game.Game.EnterScope()) source.ChangeController(game.Bob);
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Bob, "Goblin Piker");
        var ownersCreature = (Permanent)game.Place(game.Alice, "Hill Giant");
        await CastShock(game, game.Bob);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            if (leaves) game.Leave(source, ZoneType.Exile);
            else source.ChangeController(game.Alice);
            return PriorityAction.Pass;
        });
        game.Script(game.Bob).QueueYesNo(true);
        var log = Watch(game);
        var hand = game.Bob.Zones.Hand.Count;

        await game.ResolveAsync();

        Assert.Same(game.Bob, Assert.Single(log.Entries.Select(e => e.Decision).OfType<YesNo>(), q => q.Offer is not null).For);
        Assert.True(first.IsTapped);
        Assert.True(second.IsTapped);
        Assert.False(ownersCreature.IsTapped);
        Assert.Equal(hand + 1, game.Bob.Zones.Hand.Count);
    }

    // CR 707.2, 118.3: two copies trigger; the second cannot reuse the permanents tapped by the first.
    [Fact]
    public async Task ACopyAlsoTriggersAndTheSecondPaymentIsNoLongerAffordable()
    {
        using var game = New(4);
        game.SetTurn(game.Alice);
        var source = OnCasting(game, game.Alice, DrawForTwo);
        var copy = Assert.Single(TokenFactory.CreateCopies(source, game.Alice, 1, game.Services.Zones));
        var log = Watch(game);
        game.Script(game.Alice).QueueYesNo(true);
        await CastShock(game, game.Alice);
        var hand = game.Alice.Zones.Hand.Count;

        await game.ResolveAsync();

        Assert.Single(log.Entries.Select(e => e.Decision).OfType<YesNo>(), q => q.Offer is not null);
        Assert.True(source.IsTapped);
        Assert.True(copy.IsTapped);
        Assert.Equal(hand + 1, game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData("spare")]
    [InlineData("attacker")]
    [InlineData("blocker")]
    public async Task TheBotPaysOnlyWithCreaturesItCanSpare(string posture)
    {
        using var game = New(2);
        game.SetTurn(posture == "blocker" ? game.Bob : game.Alice, StepStateType.DeclareAttackers);
        var source = OnCasting(game, game.Alice, "you may tap an untapped creature you control. If you do, draw a card");
        await CastShock(game, game.Alice);
        if (posture == "blocker")
        {
            var attacker = (Permanent)game.Place(game.Bob, "Hill Giant");
            LiveAttack.Declare(game.Bob, game.Alice, attacker);
        }
        else LiveAttack.Declare(game.Alice, game.Bob, source);
        var spare = posture == "spare" ? (Permanent)game.Place(game.Alice, "Goblin Raider") : null;
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Burn", Strategy: "heuristic")));
        var hand = game.Alice.Zones.Hand.Count;

        await game.ResolveAsync();

        Assert.False(source.IsTapped);
        if (spare is not null) Assert.True(spare.IsTapped);
        Assert.Equal(hand + (spare is null ? 0 : 1), game.Alice.Zones.Hand.Count);
        Assert.True(game.Services.Stack.IsEmpty);
    }

    [Theory]
    [InlineData("you may tap an untapped creature. If you do, draw a card")]
    [InlineData("you may tap an untapped creature you control. When you do, draw a card")]
    [InlineData("you may tap X untapped creatures you control. If you do, draw a card")]
    [InlineData("you may tap any number of untapped creatures you control. If you do, draw a card")]
    [InlineData("you may tap two untapped creatures you control. If you do, draw a card. Otherwise, sacrifice this creature")]
    public void OtherCostsAndConsequencesAreRefusedWhole(string instruction) =>
        Assert.Null(TriggerProductGame.TryFrame(OnCast, instruction));
}
