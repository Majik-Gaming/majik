using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class BoundedAttackReselectionInAGameTests
{
    private const string Tuvok = "Tuvok, Chief Tactical Officer";
    private const string Planetar = "Windshaper Planetar";

    [Fact]
    public async Task ThePrintedTriggerMovesTwoAttacksIndependently()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var first = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var second = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var printed = EmbeddedCardRepository.Shared.GetByName(Tuvok)!;
        var line = PrintedLines.Of(printed).Single(line => line.Number == 2).RecordText;
        var family = new TriggeredLineFamily();
        var definition = CardDefinition.Creature(printed.Name, "2U", 2, 3);
        if (family.Read(printed, line) is { } reading)
            definition.WithAbility(Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!.Value)));
        var card = game.Place(game.Carol, DefinitionBuild.Build(definition.Build(), game.Carol), ZoneType.Hand);
        var changes = game.Record<AttackTargetChangedEvent>();

        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Bob)]));
        game.Script(game.Carol).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Script(game.Carol).QueueTargets([first, second]);
            game.Script(game.Carol).QueueChoice(_ => [game.Players[3]]);
            game.Script(game.Carol).QueueChoice(_ => [game.Carol]);
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, game.Carol);
            return PriorityAction.Pass;
        });

        var life = game.Bob.LifeTotal;
        await game.PlayOnAsync(game.Alice, 5, 5);

        changes.Select(e => e.DefendingPlayer).Should().Equal(game.Players[3], game.Carol);
        game.Players[3].LifeTotal.Should().Be(life - 6);
        game.Carol.LifeTotal.Should().Be(life - 2);
        game.Bob.LifeTotal.Should().Be(life);
    }

    [Theory]
    [InlineData("one", "", 1)]
    [InlineData("three", "s", 3)]
    [InlineData("ten", "s", 10)]
    public void ANewNameAndPrintedCapRoundTrip(string count, string plural, int cap)
    {
        var line = $"When Witness enters during the declare attackers step, choose up to {count} target attacking creature{plural}."
            + " For each of them, you may reselect which player or permanent that creature is attacking.";
        var row = new CardEntity { Name = "Witness", TypeLine = "Creature", OracleText = line };
        var family = Assert.Single(DefinitionGenerator.Readers, reader => reader.Read(row, line) is not null);
        var reading = family.Read(row, line)!;
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!.Value));
        var target = Assert.Single(frame.Targets);
        Assert.Equal((0, cap), (target.Min, target.Max));
        Assert.Equal(line, family.TryRender(reading));
        Assert.Equal(frame, Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, row, out _));
    }

    // CR 608.2b, 702.26b: each legal target survives the failure of the other target.
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 0, 1)]
    [InlineData(2, 1, 1)]
    [InlineData(2, 2, 0)]
    public async Task OnlyChosenAttackersStillInCombatCanMove(int chosen, int phaseOut, int moved)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var first = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var second = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Permanent[] attackers = [first, second];
        var source = game.Place(game.Carol, Tuvok, ZoneType.Hand);
        var script = game.Script(game.Carol);
        var changes = game.Record<AttackTargetChangedEvent>();
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Bob)]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(game.Carol, "2U");
            script.QueueTargets(attackers.Take(chosen).Cast<object>().ToArray());
            for (var i = 0; i < moved; i++) script.QueueChoice(_ => [game.Players[3]]);
            return new PriorityAction.CastSpell(source, []);
        });
        var phased = false;
        for (var i = 0; i < 5; i++)
        {
            game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                if (!phased && phaseOut > 0 && game.Services.Stack.Top is TriggeredAbility { Source: var card }
                    && ReferenceEquals(card, source))
                {
                    phased = true;
                    PhaseGroups.Apply(attackers.Take(phaseOut).ToArray(), []);
                    game.Leave(source, ZoneType.Exile);
                }
                return PriorityAction.Pass;
            });
        }

        await game.PlayOnAsync(game.Alice, 5, 5);

        Assert.Equal(phaseOut > 0, phased);
        var target = Assert.Single(script.TargetRequestsSeen);
        Assert.Equal((0, 2), (target.MinTargets, target.MaxTargets));
        target.LegalCandidates.Should().BeEquivalentTo(attackers);
        changes.Select(e => e.Attacker).Should().Equal(attackers.Take(chosen).Skip(phaseOut));
        Assert.Equal(moved, changes.Count);
    }

    [Theory]
    [InlineData(2, 0, 0)]
    [InlineData(2, 1, 0)]
    [InlineData(2, 100, 0)]
    [InlineData(4, 1, 1)]
    [InlineData(4, 100, 100)]
    public async Task PlanetarAsksOncePerAttackerWithAnotherDefender(int seats, int count, int expected)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var attackers = Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
        game.Bob.LifeTotal = 20 + 2 * count;
        var source = game.Place(game.Bob, Planetar, ZoneType.Hand);
        var script = game.Script(game.Bob);
        var asks = 0;
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(new CombatPlan(attackers.Select(a => new AttackerDeclaration(a, game.Bob)).ToArray()));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(game.Bob, "4W");
            return new PriorityAction.CastSpell(source, []);
        });
        script.OtherDeclarativeChoice = request =>
        {
            if (request.Reselects is not { } reselect) return null;
            Assert.Same(attackers[asks++], reselect.Attacker);
            Assert.Same(game.Bob, reselect.Current);
            return [];
        };
        var attacks = game.Record<CreatureAttacksEvent>();
        var moves = game.Record<AttackTargetChangedEvent>();

        await game.PlayOnAsync(game.Alice, 5, 5);

        Assert.Equal(count, attacks.Count);
        Assert.Equal(expected, asks);
        Assert.Empty(script.TargetRequestsSeen);
        Assert.Empty(moves);
        Assert.True(((Permanent)source).IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(2, true, Tuvok)]
    [InlineData(2, false, Tuvok)]
    [InlineData(4, true, Tuvok)]
    [InlineData(4, false, Tuvok)]
    [InlineData(2, true, Planetar)]
    [InlineData(2, false, Planetar)]
    [InlineData(4, true, Planetar)]
    [InlineData(4, false, Planetar)]
    public async Task BothBotsUseTheReselectionsThatProtectThem(int seats, bool heuristic, string name)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var bot = seats == 2 ? game.Bob : game.Carol;
        var first = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var second = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var walker = (Permanent)game.Place(bot, "Jace Beleren");
        var source = game.Place(bot, name, ZoneType.Hand);
        if (seats == 4) game.Place(game.Players[3], "Craw Wurm");
        var changes = game.Record<AttackTargetChangedEvent>();
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, walker), new(second, bot)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.SetAgent(bot, heuristic ? new HeuristicBotAgent()
                : new Majik.Bot.BotPlayerAgent(bot, new Majik.Bot.BotConfig("Burn", PrioritySearchEnabled: false)));
            game.Enter(bot, source);
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(game.Alice, 5, 5);

        changes.Select(change => change.Attacker).Should().Equal(seats == 2 ? [first] : [first, second]);
        foreach (var change in changes)
            Assert.Same(seats == 2 ? bot : game.Players[3], change.DefendingPlayerOrPlaneswalker);
    }
}
