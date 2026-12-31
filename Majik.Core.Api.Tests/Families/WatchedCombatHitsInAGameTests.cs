using Majik.Bot;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class WatchedCombatHitsInAGameTests
{
    private const string EdricLine =
        "Whenever a creature deals combat damage to one of your opponents, its controller may draw a card.";

    [Theory]
    [InlineData(false, null, false)]
    [InlineData(false, "Edric, Spymaster of Trest", false)]
    [InlineData(false, "Fynn, the Fangbearer", false)]
    [InlineData(false, "Fynn, the Fangbearer", true)]
    [InlineData(true, null, false)]
    [InlineData(true, "Edric, Spymaster of Trest", false)]
    [InlineData(true, "Fynn, the Fangbearer", false)]
    [InlineData(true, "Fynn, the Fangbearer", true)]
    public async Task BothBotsChumpOnlyWhenTheWatchedPoisonHitIsLethal(bool shipped, string? watcher, bool shielded)
    {
        using var game = WatchedAttackCohortInAGameTests.Seats(2);
        if (watcher is not null) game.Place(game.Alice, watcher);
        var fynn = watcher == "Fynn, the Fangbearer";
        if (watcher == "Edric, Spymaster of Trest") game.Script(game.Alice).QueueYesNo(true);
        var attacker = CombatDamageHits.Attacker(game, game.Alice, "with deathtouch");
        var blocker = new WatchedCreatureFixtures.Creature(Power: 0, Toughness: 1).Place(game, game.Bob);
        game.Bob.AddPoisonCounters(8);
        if (shielded) game.Services.Replacements.Register(new FiniteDamageShield(game.Bob, 1));
        game.SetAgent(game.Bob, shipped ? BotSeat.Create(game.Bob, "Midrange", seed: 7570) : new HeuristicBotAgent());
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(8, game.Bob.PoisonCounters);
        Assert.Equal(fynn ? 20 : 19, game.Bob.LifeTotal);
        Assert.Equal(!fynn || shielded, blocker.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsSendTheAttackerToAPlayerThatPaysEdric(bool shipped)
    {
        using var game = WatchedAttackCohortInAGameTests.Seats(4);
        ((Permanent)game.Place(game.Bob, "Edric, Spymaster of Trest")).Tap();
        var attacker = CombatDamageHits.Attacker(game, game.Alice, "");
        game.Bob.LoseLife(1);
        var damage = game.Record<CombatDamageDealtEvent>();
        var choices = game.Record<TriggeredAbilityTriggeredEvent>();
        var draws = game.Record<CardDrawnEvent>();
        game.SetAgent(game.Alice, shipped ? BotSeat.Create(game.Alice, "Midrange", seed: 7570) : new HeuristicBotAgent());

        await game.RunTurnAsync(game.Alice);

        var hit = Assert.Single(damage.Where(hit => hit.Source == attacker));
        Assert.Contains(hit.TargetPlayer, new[] { game.Carol, game.Players[3] });
        Assert.Single(choices.Where(record => record.Ability.Source is Permanent { Name: "Edric, Spymaster of Trest" }));
        Assert.Contains(draws, draw => draw.Player == game.Alice && !draw.FirstOfDrawStep);
        Assert.DoesNotContain(draws, draw => draw.Player == game.Bob);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsCastKeenSenseOnTheCreatureThatCanConnect(bool shipped)
    {
        using var game = WatchedAttackCohortInAGameTests.Seats(2);
        game.Place(game.Alice, "Forest");
        new WatchedCreatureFixtures.Creature(Power: 4, Toughness: 5, Keyword: "Defender").Place(game, game.Alice);
        var flyer = new WatchedCreatureFixtures.Creature(Keyword: "Flying").Place(game, game.Alice);
        flyer.ClearSummoningSickness();
        new WatchedCreatureFixtures.Creature(Power: 4, Toughness: 5).Place(game, game.Bob);
        var aura = (Permanent)game.Place(game.Alice, "Keen Sense", ZoneType.Hand);
        game.SetAgent(game.Alice, shipped ? BotSeat.Create(game.Alice, "Midrange", seed: 7570) : new HeuristicBotAgent());

        await game.RunTurnAsync(game.Alice);

        Assert.Same(flyer, aura.AttachedTo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsKeepTheAttackerHomeWhenAHitWouldDeckThem(bool shipped)
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ["Island"]), bob: new TestSeat(Deck: ["Mountain"]));
        var attacker = CombatDamageHits.Attacker(game, game.Alice, "");
        ((Permanent)game.Place(game.Alice, "Goggles of Night")).AttachTo(attacker);
        game.SetAgent(game.Alice, shipped ? BotSeat.Create(game.Alice, "Midrange", seed: 7570) : new HeuristicBotAgent());
        var damage = game.Record<CombatDamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Empty(game.Alice.Zones.Library.CardsView);
        Assert.False(game.Alice.HasLost);
        Assert.Empty(damage);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BroodSliverLetsTheHittingSliversControllerChooseAndOwnTheToken(int seats)
    {
        using var game = WatchedAttackCohortInAGameTests.Seats(seats);
        game.Place(game.Alice, "Brood Sliver");
        var bob = game.Bob;
        var defender = seats == 2 ? game.Alice : game.Carol;
        var sliver = new WatchedCreatureFixtures.Creature(Type: CardSubtype.Sliver);
        var first = sliver.Place(game, bob);
        var second = sliver.Place(game, bob);
        var other = CombatDamageHits.Attacker(game, bob, "");
        first.ClearSummoningSickness();
        second.ClearSummoningSickness();
        game.Script(bob).QueueAttackers(new CombatPlan([new(first, defender), new(second, defender), new(other, defender)]));
        game.Script(bob).QueueYesNo(true);
        game.Script(bob).QueueYesNo(false);

        await game.RunTurnAsync(bob);

        Assert.Equal(["Create a 1/1 colorless Sliver creature token?", "Create a 1/1 colorless Sliver creature token?"],
            game.Script(bob).YesNoAsked);
        Assert.Empty(game.Script(game.Alice).YesNoAsked);
        var token = Assert.Single(bob.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken));
        Assert.Same(bob, token.Owner);
        Assert.Contains(CardSubtype.Sliver, token.Subtypes);
        Assert.Equal((1, 1), (token.GetEffectivePower(), token.GetEffectiveToughness()));
        Assert.Empty(token.GetEffectiveColors());
    }

    // CR 603.2c, 603.5: each creature that hits Carol gives Bob an independent choice.
    [Fact]
    public async Task TwoHitsOnAnotherOpponentGiveTheirControllerTwoChoices()
    {
        using var game = WatchedAttackCohortInAGameTests.Seats(4);
        var watcher = CardDefinition.Creature("Fixture Watcher", "{1}{G}{U}", 2, 2);
        if (new TriggeredFrameFamily().Read(new Phrase(EdricLine), Grammar.Engine.Start()) is { } frame)
            watcher.WithAbility(frame);
        game.Place(game.Alice, (Permanent)DefinitionBuild.Build(watcher.Build(), game.Alice));

        var bob = game.Bob;
        var carol = game.Players[2];
        game.SetTurn(bob);
        game.Script(bob).QueueAttackers(new CombatPlan([
            new AttackerDeclaration(CombatDamageHits.Attacker(game, bob, ""), carol),
            new AttackerDeclaration(CombatDamageHits.Attacker(game, bob, ""), carol),
            new AttackerDeclaration(CombatDamageHits.Attacker(game, bob, ""), game.Alice),
        ]));

        game.Script(bob).QueueYesNo(true);
        game.Script(bob).QueueYesNo(false);
        var bobHand = 0;
        var aliceHand = 0;
        game.Script(bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            bobHand = bob.Zones.Hand.Count;
            aliceHand = game.Alice.Zones.Hand.Count;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(bob);

        Assert.Equal((19, 18), (game.Alice.LifeTotal, carol.LifeTotal));
        Assert.Equal(["Draw a card?", "Draw a card?"], game.Script(bob).YesNoAsked);
        Assert.Empty(game.Script(game.Alice).YesNoAsked);
        Assert.Equal(bobHand + 1, bob.Zones.Hand.Count);
        Assert.Equal(aliceHand, game.Alice.Zones.Hand.Count);
    }

    [Fact]
    public async Task TheFiringKeepsItsDamagedPlayerWhileTheDealerChangesControllerOrLeaves()
    {
        using var game = WatchedAttackCohortInAGameTests.Seats(4);
        var alice = game.Alice;
        var bob = game.Bob;
        var carol = game.Carol;
        var dave = game.Players[3];
        var watcher = CardDefinition.Enchantment("Fixture Watcher", "");
        var frame = Assert.IsType<TriggeredAbilityDef>(
            new TriggeredFrameFamily().Read(new Phrase(EdricLine), Grammar.Engine.Start()));
        var edric = (Permanent)game.Place(alice, DefinitionBuild.Build(watcher.WithAbility(frame).Build(), alice));
        var transferred = CombatDamageHits.Attacker(game, bob, "");
        var removed = CombatDamageHits.Attacker(game, bob, "");
        game.SetTurn(bob);
        game.Script(bob).QueueAttackers(new CombatPlan([new(transferred, carol), new(removed, carol)]));
        game.Script(bob).QueueYesNo(true);
        game.Script(dave).QueueYesNo(true);
        var checkedStack = false;
        game.Script(bob).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var firings = game.Services.Stack.GetAll().OfType<TriggeredAbility>().ToArray();
            Assert.Equal(2, firings.Length);
            Assert.All(firings, firing =>
            {
                Assert.Same(alice, firing.Controller);
                Assert.Same(carol, firing.TriggeringPlayer);
            });
            transferred.ChangeController(dave);
            game.Leave(removed, ZoneType.Exile);
            game.Leave(edric, ZoneType.Graveyard);
            checkedStack = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(bob);

        Assert.True(checkedStack);
        Assert.Single(game.Script(bob).YesNoAsked);
        Assert.Single(game.Script(dave).YesNoAsked);
        Assert.Empty(game.Script(alice).YesNoAsked);
        Assert.Empty(game.Script(carol).YesNoAsked);
    }

    [Fact]
    public async Task AFilteredGroupFiresOncePerRecipientAndDamageStep()
    {
        using var game = WatchedAttackCohortInAGameTests.Seats(4);
        var you = game.Alice;
        const string line = "Whenever one or more creatures you control with +1/+1 counters on them deal combat damage to a player, draw a card.";
        var frame = Assert.IsType<TriggeredAbilityDef>(
            new TriggeredFrameFamily().Read(new Phrase(line), Grammar.Engine.Start()));
        game.Place(you, DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Watcher", "").WithAbility(frame).Build(), you));
        var doubleStrike = new WatchedCreatureFixtures.Creature(Power: 1, Keyword: "Double strike").Place(game, you);
        var regular = CombatDamageHits.Attacker(game, you, "");
        var another = CombatDamageHits.Attacker(game, you, "");
        var excluded = CombatDamageHits.Attacker(game, you, "");
        foreach (var counted in new[] { doubleStrike, regular, another })
        {
            counted.Counters.Add(CounterType.PlusOnePlusOne, 1);
            counted.ClearSummoningSickness();
        }
        game.Script(you).QueueAttackers(new CombatPlan([
            new(doubleStrike, game.Bob), new(regular, game.Bob), new(another, game.Carol),
            new(excluded, game.Players[3]),
        ]));
        var hand = 0;
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            hand = you.Zones.Hand.Count;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.Equal(hand + 3, you.Zones.Hand.Count);
        Assert.Equal((14, 18, 19), (game.Bob.LifeTotal, game.Carol.LifeTotal, game.Players[3].LifeTotal));
    }
}
