using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What both bots make of a sweep on an entry, a step, an attack and a death, and the row beside a condition.</summary>
public sealed partial class GroupRemovalTriggerCardsInAGameTests
{
    // CR 607.2a: what the Dragon exiles is away for as long as it lives, the lands that paid for it included.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsKeepWorldgorgerInHandWhileTheyHaveABoard(int seats, bool clientBot)
    {
        using var game = Table(seats);
        var you = game.Alice;
        game.SetTurn(you);
        var dragon = game.Place(you, "Worldgorger Dragon", ZoneType.Hand);
        Put(game, game.Bob, "Scaled Wurm");
        Assert.True(EntryReturnPolicy.WorthCasting(dragon, you, game.Context(you)));

        for (var i = 0; i < 6; i++) Put(game, you, "Mountain");
        Assert.False(EntryReturnPolicy.WorthCasting(dragon, you, game.Context(you)));
        Assert.IsNotType<PriorityAction.CastSpell>(await Bot(you, clientBot).ChoosePriorityActionAsync(game.Context(you)));
    }

    // The upkeep takes the enchantment itself too, so an even trade is not enough.
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(1, 0, false)]
    [InlineData(1, 1, false)]
    [InlineData(0, 2, true)]
    [InlineData(1, 3, true)]
    public void SerenityIsCastOnlyForMoreThanItCosts(int own, int theirs, bool worth)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Table(seats);
            for (var i = 0; i < own; i++) Put(game, game.Alice, "Trusty Machete");
            for (var i = 0; i < theirs; i++) Put(game, game.Players[1 + i % (seats - 1)], "Trusty Machete");
            var serenity = game.Place(game.Alice, "Serenity", ZoneType.Hand);
            Assert.Equal(worth, EntryReturnPolicy.WorthCasting(serenity, game.Alice, game.Context(game.Alice)));
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsKeepNovablastHomeWhileItsAttackCostsThemMore(int seats, bool clientBot)
    {
        using var game = Table(seats);
        var you = game.Alice;
        game.SetTurn(you);
        var wurm = Put(game, you, "Novablast Wurm");
        var own = Put(game, you, "Scaled Wurm");
        var request = Attack(game, you);

        var plan = await Bot(you, clientBot).DeclareAttackersAsync(game.Context(you).Declaring(request), request.Eligible);
        Assert.DoesNotContain(plan.Attackers, attack => attack.Attacker == wurm);
        Assert.Contains(plan.Attackers, attack => attack.Attacker == own);

        // The other side loses more: the attack it would make stands.
        Put(game, game.Players[^1], "Scaled Wurm");
        Put(game, game.Bob, "Grizzly Bears");
        var all = new CombatPlan([.. request.Eligible.Select(attacker => new AttackerDeclaration(attacker, game.Bob))]);
        Assert.Same(all, GroupRemovalPolicy.KeepHome(game.Context(you).Declaring(request), all));
    }

    // Nobody is left to block it (CR 509.1a), so the last opponent dies; another opponent would still be there after it.
    [Theory]
    [InlineData(2, 7, true)]
    [InlineData(2, 8, false)]
    [InlineData(4, 7, false)]
    public void NovablastAttacksThroughItsOwnSideToEndTheGame(int seats, int life, bool attacks)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var wurm = Put(game, game.Alice, "Novablast Wurm");
        Put(game, game.Alice, "Scaled Wurm");
        game.Bob.SetLifeTotal(life);
        var plan = GroupRemovalPolicy.KeepHome(game.Context(game.Alice).Declaring(Attack(game, game.Alice)),
            new CombatPlan([new(wurm, game.Bob)]));
        Assert.Equal(attacks, plan.Attackers.Count == 1);
    }

    // CR 603.6c: giving up the smaller creature loses the larger one with it, unless the others lose more.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ADeathThatSweepsIsPricedWithTheBoardItTakes(int seats)
    {
        using var game = Table(seats);
        var prophet = Put(game, game.Alice, "False Prophet");
        var alone = SacrificeTradePolicy.CostOfGivingUp(prophet);
        var wurm = Put(game, game.Alice, "Scaled Wurm");
        Assert.True(SacrificeTradePolicy.CostOfGivingUp(prophet) > alone);
        Assert.Same(wurm, SacrificeTradePolicy.LeastValuableFirst([prophet, wurm])[0]);
        Assert.True(TokenTriggerValue.DeathBatchPoints(prophet) < 0);

        Put(game, game.Bob, "Scaled Wurm");
        Put(game, game.Players[^1], "Scaled Wurm");
        Assert.True(SacrificeTradePolicy.CostOfGivingUp(prophet) < alone);
        Assert.Same(prophet, SacrificeTradePolicy.LeastValuableFirst([prophet, wurm])[0]);

        // A land is no part of Child of Alara's group, and an indestructible permanent survives it (CR 702.12b).
        using var other = Table(seats);
        var child = Put(other, other.Alice, "Child of Alara");
        var before = SacrificeTradePolicy.CostOfGivingUp(child);
        Put(other, other.Alice, "Forest");
        Put(other, other.Alice, "Darksteel Myr");
        Assert.Equal(before, SacrificeTradePolicy.CostOfGivingUp(child));
    }

    [Fact]
    public void AReturnFromTheGraveyardAsksTheSameQuestion()
    {
        using var game = Table(2);
        var back = new EffectDef.ReturnFromGraveyard(new Affected.Target(0), new ReturnTo.Battlefield());
        var dragon = game.Place(game.Alice, "Worldgorger Dragon", ZoneType.Graveyard);
        Assert.True(GraveyardReturnPolicy.Value(back, dragon, game.Alice) > 0);
        Put(game, game.Alice, "Forest");
        Assert.Equal(0, GraveyardReturnPolicy.Value(back, dragon, game.Alice));
    }

    // CR 603.4: the first sweep leaves too few artifacts, so the second ability does nothing.
    [Theory]
    [InlineData(2, 3)]
    [InlineData(4, 3)]
    [InlineData(2, 2)]
    [InlineData(4, 2)]
    public async Task AConditionIsAskedBeforeTheGroupIsLookedAt(int seats, int artifacts)
    {
        using var game = Table(seats);
        var frame = TriggerProductGame.Frame("At the beginning of your end step",
            "if you control three or more artifacts, destroy all creatures your opponents control");
        Assert.True(TriggerProductGame.Allowed(frame));
        var source = CardDefinition.Creature("Sweep source", "", 1, 3).WithAbility(frame);
        game.Place(game.Alice, (Card)DefinitionBuild.Build(source.Build(), game.Alice));
        for (var i = 0; i < artifacts; i++) Put(game, game.Alice, "Darksteel Relic");
        var victim = Put(game, game.Players[^1], "Grizzly Bears");
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(artifacts == 3 ? ZoneType.Graveyard : ZoneType.Battlefield, victim.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheFirstSweepCanMakeTheSecondOnesConditionFalse(int seats)
    {
        using var game = Table(seats);
        for (var i = 0; i < 2; i++)
        {
            var source = CardDefinition.Creature("Sweep source", "", 1, 3).WithAbility(TriggerProductGame.Frame(
                "At the beginning of your end step", "if you control three or more artifacts, destroy all artifacts"));
            game.Place(game.Alice, (Card)DefinitionBuild.Build(source.Build(), game.Alice));
        }
        var own = Enumerable.Range(0, 3).Select(_ => Put(game, game.Alice, "Trusty Machete")).ToArray();
        Permanent? late = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.End, _ => PriorityAction.Pass);
        game.Services.EventBus.Subscribe<Events.CardMovedEvent>(move =>
        {
            // One artifact comes after the first sweep: the second would take it, and is not asked to.
            if (late is null && ReferenceEquals(move.Card, own[2]) && move.ToZone == ZoneType.Graveyard)
                late = Put(game, game.Bob, "Trusty Machete");
        });
        await game.RunTurnAsync(game.Alice);
        Assert.All(own, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        Assert.Equal(ZoneType.Battlefield, Assert.IsAssignableFrom<Permanent>(late).Zone);
    }

    private static IPlayerAgent Bot(Player seat, bool client) =>
        client ? BotSeat.Create(seat, "Midrange", seed: 1) : new HeuristicBotAgent();

    private static AttackRequest Attack(TestGame game, Player you)
    {
        var effects = game.Services.Effects;
        return new AttackRequest(you, CombatDeclarationRules.EligibleAttackers(you, game.Players, effects), game.Players, effects,
            game.Services.AttackRestrictions);
    }
}
