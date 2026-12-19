using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>#6296 — what the rules say of a triggered frame beyond what one line's words say.</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class TriggeredLineRulesTests
{
    // "Borderland Marauder: Whenever this creature attacks, it gets +2/+0 until end of turn."
    private const string Marauder = "Borderland Marauder";

    private static Permanent WithAbility(TestGame game, string line)
    {
        var host = new CardEntity { Name = "Fixture Bearer", OracleText = line, TypeLine = "Creature — Bird" };
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(line, host, out _)!;
        var card = (Card)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Bearer", "", 2, 2).WithAbility(frame).Build(), game.Alice);
        return (Permanent)game.Place(game.Alice, card);
    }

    private static async Task Attacks(TestGame game, Permanent attacker)
    {
        attacker.ClearSummoningSickness();
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        using var scope = game.Game.EnterScope();
        game.Services.Triggers.EvaluateTriggers(new CreatureAttacksEvent((Creature)attacker, game.Bob));
        await Task.CompletedTask;
    }

    // CR 603.2: on a trigger about another permanent "it" is that permanent, and the source is left as it was.
    [Fact]
    public async Task It_OnATriggerAboutAnotherPermanent_IsThatPermanent()
    {
        using var game = new TestGame();
        var bearer = WithAbility(game, "Whenever a land you control enters, it gains hexproof until end of turn.");

        var forest = (Permanent)game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();

        CombatAbilities.HasKeyword(forest, "Hexproof").Should().BeTrue();
        CombatAbilities.HasKeyword(bearer, "Hexproof").Should().BeFalse();
    }

    // CR 400.7: blinked with its attack trigger waiting, the source is a new object and gets nothing.
    [Fact]
    public async Task ASourceBlinkedInResponse_IsANewObject_AndGetsNothing()
    {
        using var game = new TestGame();
        var marauder = (Permanent)game.Place(game.Alice, Marauder);
        var power = marauder.GetEffectivePower();
        await Attacks(game, marauder);

        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(marauder, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(marauder, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }

        await game.ResolveAsync();

        marauder.GetEffectivePower().Should().Be(power);
    }

    [Fact]
    public async Task TheSourceAttacking_GetsItsPump_WhereItWasNotBlinked()
    {
        using var game = new TestGame();
        var marauder = (Permanent)game.Place(game.Alice, Marauder);
        var power = marauder.GetEffectivePower();
        await Attacks(game, marauder);

        await game.ResolveAsync();

        marauder.GetEffectivePower().Should().Be(power + 2);
    }

    // CR 113.7a, 400.7: the source dies with its attack triggers on the stack. A target is still affected; "it" was
    // that creature, which is gone, and the card in the graveyard is a new object that gets nothing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASourceThatDied_WithItsAttackTriggersStacked_StillPumpsATarget_AndItIsNothing(bool threeSeats)
    {
        using var game = new TestGame(carol: threeSeats ? new TestSeat() : null);
        var marauder = (Permanent)game.Place(game.Alice, Marauder);
        var bearer = WithAbility(game, "Whenever this creature attacks, target creature gets +1/+1 until end of turn.");
        var target = (Permanent)game.Place(game.Bob, "Craw Wurm");
        game.Script(game.Alice).QueueTargets([target]);
        var printed = ((Creature)marauder).Power;
        await Attacks(game, marauder);
        await Attacks(game, bearer);
        using (game.Game.EnterScope())
        {
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
            game.Services.Stack.Count.Should().Be(2);
            game.Services.Zones.MoveCardsTo([.. new[] { marauder, bearer }.Select(card =>
                new Majik.Core.Services.ZoneMove(card, ZoneType.Graveyard))]);
        }

        await game.ResolveAsync();

        target.GetEffectivePower().Should().Be(7);
        ((Creature)marauder).Power.Should().Be(printed);
        marauder.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 508.4: a creature put onto the battlefield attacking was never declared as an attacker.
    [Fact]
    public async Task ACreaturePutOntoTheBattlefieldAttacking_DoesNotTriggerItsAttackAbility()
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        bears.ClearSummoningSickness();
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        var marauder = (Permanent)game.Place(game.Alice, Marauder, ZoneType.Hand);
        var power = marauder.GetEffectivePower();
        using (game.Game.EnterScope())
            LiveAttack.Declare(game.Alice, game.Bob, bears);

        var spell = (Card)game.Game.CreateCard(game.Alice, "Giant Growth");
        game.PushSpell(game.Alice, spell, Effect.WithContext("put it onto the battlefield attacking",
            async ctx => await EntersAttacking.PutAsync(ctx, marauder,
                () => game.Services.Zones.MoveCard(marauder, ZoneType.Hand, ZoneType.Battlefield, game.Alice))));
        await game.ResolveAsync();

        marauder.Zone.Should().Be(ZoneType.Battlefield);
        CombatStatus.Of(game.Alice)!.AttackingCreatures().Should().Contain(marauder);
        marauder.GetEffectivePower().Should().Be(power);
    }

    // CR 800.4a: the triggered ability of a player who leaves the game leaves with them.
    [Fact]
    public async Task ItsControllerConceding_WithTheTriggerWaiting_TakesItOutOfTheGame()
    {
        using var game = new TestGame(carol: new TestSeat());
        var marauder = (Permanent)game.Place(game.Alice, Marauder);
        await Attacks(game, marauder);
        game.Services.Triggers.PendingCount.Should().Be(1);

        var conceded = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await conceded;

        game.Services.Triggers.PendingCount.Should().Be(0);
        game.Services.Stack.Count.Should().Be(0);
        marauder.Zone.Should().NotBe(ZoneType.Battlefield);
    }

    // CR 603.2c, 603.10a: five creatures dying at one time are five events for five abilities.
    [Fact]
    public async Task FiveCreaturesDyingAtOnce_TriggerOnceEach()
    {
        using var game = new TestGame();
        var bearers = Enumerable.Range(0, 5)
            .Select(_ => WithAbility(game, "When this creature dies, target creature gets +1/+1 until end of turn."))
            .ToArray();
        var target = (Permanent)game.Place(game.Bob, "Craw Wurm");
        foreach (var _ in bearers) game.Script(game.Alice).QueueTargets([target]);

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([.. bearers.Select(card => new Majik.Core.Services.ZoneMove(card, ZoneType.Graveyard))]);
        await game.ResolveAsync();

        target.GetEffectivePower().Should().Be(6 + 5);
    }

    // CR 603.2, 608.2c, 702.3b, 508.1c, 514.2. Landfall changes the attack permission
    // for the source alone. It keeps defender and cannot attack again after cleanup.
    [Fact]
    public async Task SkyclaveSquid_CanAttackOnlyAfterItsOwnLandfallResolves_ThisTurn()
    {
        using var game = Table.New(Variant.Plain);
        var table = Table.Of(game);
        var (you, foe) = (table.You, table.Foe);
        game.SetTurn(you);
        game.Place(you, "Island", ZoneType.Library);
        var squid = table.Put("Skyclave Squid");
        var wall = table.Put("Wall of Stone");
        game.Enter(foe, "Forest");
        game.Services.Triggers.PendingCount.Should().Be(0);
        game.Enter(you, "Island");
        game.Services.Triggers.PendingCount.Should().Be(1);
        BlockLegality.DefenderStopsAttack(squid).Should().BeTrue();
        await game.ResolveAsync();

        CombatAbilities.HasDefender(squid).Should().BeTrue();
        AttackPermissionProof.Request(game, you).Eligible.Should().Contain(squid).And.NotContain(wall);
        var fought = await CombatKeywordLinesInAGameTests.Fight(game, you, [squid]);
        fought.Refused.Should().BeEmpty();
        fought.Attacked(squid).Should().BeTrue();
        fought.DealtBy(squid, foe).Should().Be(3);
        BlockLegality.DefenderStopsAttack(squid).Should().BeTrue();
    }

    // CR 603.3d. The arriving Warrior can see itself, but "another" excludes that object.
    [Fact]
    public async Task AnotherWarrior_WithoutALegalTarget_RemovesTheTrigger()
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Arashin Foremost");
        game.Enter(game.Alice, "Arashin Foremost");
        game.Services.Triggers.PendingCount.Should().Be(1);
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(p => p, p => (IPlayerAgent)game.Script(p)), game.Context());
        game.Services.Stack.Count.Should().Be(0);
    }

    // CR 102.2-4, 603.2. A player includes the controller and a teammate. Neither is an opponent.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void CombatDamage_DistinguishesAPlayerFromAnOpponent(int seats)
    {
        using var game = new TestGame(carol: seats >= 3 ? new() : null, dave: seats == 4 ? new() : null,
            seatTeams: seats == 4 ? System.Collections.Immutable.ImmutableDictionary<int, int>.Empty
                .Add(0, 1).Add(1, 1).Add(2, 2).Add(3, 2) : null);
        var any = WithAbility(game, "Whenever this creature deals combat damage to a player, it gets +1/+1 until end of turn.");
        var foe = WithAbility(game, "Whenever this creature deals combat damage to an opponent, it gets +1/+1 until end of turn.");
        foreach (var player in game.Players)
        {
            var count = game.Services.Triggers.PendingCount;
            game.Services.Triggers.EvaluateTriggers(new CombatDamageDealtEvent(any, player, 1));
            game.Services.Triggers.PendingCount.Should().Be(count + 1);
            game.Services.Triggers.EvaluateTriggers(new CombatDamageDealtEvent(foe, player, 1));
            var friendly = player == game.Alice || seats == 4 && player == game.Bob;
            game.Services.Triggers.PendingCount.Should().Be(count + (friendly ? 1 : 2));
        }
    }

    // CR 603.3a-b, 603.10a. The deaths are simultaneous, in a different order from the seats.
    // A stolen Goblin's last controller chooses for it. A token copy (CR 707.2) triggers for
    // its own controller, even though it ceases to exist before the abilities reach the stack.
    [Fact]
    public async Task FourSimultaneousDeaths_AreStackedInTurnOrderStartingWithTheActivePlayer()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var fourth = game.Players[3];
        game.SetTurn(game.Carol);
        var target = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        var stolen = (Permanent)game.Place(game.Alice, "Festering Goblin");
        game.Services.Effects.Register(Majik.Core.Effects.ControlEffects.Gain(stolen, fourth));
        stolen.Controller.Should().BeSameAs(fourth);
        using var scope = game.Game.EnterScope();
        var copy = Majik.Core.Tokens.TokenFactory.CreateCopies(stolen, game.Alice, 1, game.Services.Zones).Single();
        var deaths = new[] { game.Bob, game.Carol }
            .Select(p => (Permanent)game.Place(p, "Festering Goblin")).Append(copy).Append(stolen).ToArray();
        foreach (var player in game.Players) game.Script(player).QueueTargets([target]);
        game.Services.Zones.MoveCardsTo([.. deaths.Select(card => new Majik.Core.Services.ZoneMove(card, ZoneType.Graveyard))]);
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Carol,
            game.Players.ToDictionary(p => p, p => (IPlayerAgent)game.Script(p)), game.Context());
        var stack = game.Services.Stack.GetAll().Cast<TriggeredAbility>().ToArray();
        stack.Select(a => a.Controller).Should().Equal(game.Carol, fourth, game.Alice, game.Bob);
        stack[1].Source.Should().BeSameAs(stolen);
        stack[2].Source.Should().BeSameAs(copy);
        await game.ResolveAsync();
        target.GetEffectivePower().Should().Be(2);
    }

    // CR 603.3d: a bot seat answers the trigger's target and the ability resolves. Which creature it picks is the bot's
    // target policy, which does not yet know a pump from outside a cast helps its target (Majik-Gaming/majik#6388).
    [Fact]
    public async Task ABotSeat_AnswersTheTriggersTarget()
    {
        using var game = new TestGame();
        var mine = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var theirs = (Permanent)game.Place(game.Bob, "Craw Wurm");
        game.SetAgent(game.Alice, new Majik.Bot.BotPlayerAgent(game.Alice, new Majik.Bot.BotConfig("midrange", RandomSeed: 1)));
        var bearer = WithAbility(game, "At the beginning of combat on your turn, target creature gets +1/+1 until end of turn.");
        game.SetTurn(game.Alice, StepStateType.BeginningOfCombat);
        using (game.Game.EnterScope())
            game.Services.Triggers.EvaluateTriggers(new StepStartedEvent(StepStateType.BeginningOfCombat, game.Alice));

        await game.ResolveAsync();

        game.Services.Triggers.PendingCount.Should().Be(0);
        (mine.GetEffectivePower() + theirs.GetEffectivePower() + bearer.GetEffectivePower()).Should().Be(6 + 6 + 2 + 1);
    }
}
