using System.Collections.Immutable;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class GroupedCombatDamageOpponentInAGameTests
{
    [Fact]
    public async Task SimultaneousOpponentHitsKeepTheirOwnTotalsAndResolveInAFork()
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), carol: new(), dave: new());
        var you = game.Alice;
        var protectedPlayer = game.Players[3];
        var source = Source(game, "an opponent");
        var first = Creature(game, you, "First Dragon", 3);
        var second = Creature(game, you, "Second Dragon", 2);
        var other = Creature(game, you, "Bear", 5, CardSubtype.Bear);
        var third = Creature(game, you, "Third Dragon", 4);
        var prevented = Creature(game, you, "Prevented Dragon", 6);
        var shield = (Permanent)game.Place(protectedPlayer, "Sol Ring");
        game.Services.Replacements.Register(new PreventAllDamageToPlayerShield(shield));

        AttackerDeclaration[] attackers =
            [new(first, game.Bob), new(second, game.Bob), new(other, game.Bob), new(third, game.Carol), new(prevented, protectedPlayer)];
        foreach (var attack in attackers) attack.Attacker.ClearSummoningSickness();
        game.Script(you).QueueAttackers(new CombatPlan(attackers));

        SandboxGame? fork = null;
        game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var firings = game.Services.Stack.GetAll().OfType<TriggeredAbility>().ToArray();
            firings.Select(firing => (firing.TriggeringPlayer!.Id, firing.TriggeringAmount!.Value))
                .Should().BeEquivalentTo([(game.Bob.Id, 5), (game.Carol.Id, 4)]);
            firings.Should().OnlyContain(firing => firing.SourceObject == source.Ref && firing.ControllerWhenTriggered == you);

            fork = SandboxGame.From(game.Players, new GameRandom(19), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
            Assert.True(fork.State.IsComplete);
            var copied = fork.Game.Services.Stack.GetAll().OfType<TriggeredAbility>().ToArray();
            Assert.Equal(firings.Select(Context), copied.Select(Context));
            foreach (var firing in copied)
                Assert.Same(fork.Game.Players.Single(player => player.Id == firing.TriggeringPlayer!.Id), firing.TriggeringPlayer);

            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);
        var copy = Assert.IsType<SandboxGame>(fork);
        Assert.Equal(10, game.Bob.LifeTotal);
        Assert.Equal(16, game.Carol.LifeTotal);
        Assert.Equal(20, protectedPlayer.LifeTotal);
        Assert.Equal(22, you.LifeTotal);
        Assert.Equal(20, copy.Game.Players[0].LifeTotal);
        using (copy.UncheckedDriver.Open()) await copy.UncheckedDriver.PriorityRoundAsync();
        Assert.Equal(22, copy.Game.Players[0].LifeTotal);
        Assert.Equal(22, you.LifeTotal);

        static (Guid Id, ObjectRef? Source, Guid Controller, Guid Damaged, int? Amount) Context(TriggeredAbility firing) =>
            (firing.Id, firing.SourceObject, firing.ControllerWhenTriggered!.Id, firing.TriggeringPlayer!.Id, firing.TriggeringAmount);
    }

    [Theory]
    [InlineData("a player", true)]
    [InlineData("an opponent", false)]
    public void RecipientQualificationUsesTheSourcesCurrentControllerAndTeams(string recipient, bool includesOwnTeam)
    {
        using var game = new TestGame(carol: new(), dave: new(),
            seatTeams: ImmutableDictionary<int, int>.Empty.Add(0, 1).Add(1, 2).Add(2, 2).Add(3, 1));
        var source = Source(game, recipient);
        var ally = game.Carol;
        var you = game.Bob;
        var dragon = Creature(game, you, "Controlled Dragon", 2);
        var foreign = Creature(game, ally, "Another player's Dragon", 5);
        game.Services.Effects.Register(ControlEffects.Gain(source, you));

        // An attack cannot be declared against your own team. Send these receipts through the damage funnel
        // to exercise the trigger's own recipient check, independently of attack declaration legality.
        using (game.Game.EnterScope())
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(game.Alice, 2, dragon, combat: true);
            DamageFunnel.Deal(game.Alice, 5, foreign, combat: true);
            DamageFunnel.Deal(you, 3, dragon, combat: true);
            DamageFunnel.Deal(ally, 4, dragon, combat: true);
        }

        (Player, int)[] expected = includesOwnTeam ? [(game.Alice, 2), (you, 3), (ally, 4)] : [(game.Alice, 2)];
        var firings = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().ToArray();
        firings.Select(firing => (firing.TriggeringPlayer!, firing.TriggeringAmount!.Value)).Should().BeEquivalentTo(expected);
        firings.Should().OnlyContain(firing => firing.SourceObject == source.Ref && firing.ControllerWhenTriggered == you);
        Assert.Equal(13, game.Alice.LifeTotal);
        Assert.Equal(17, you.LifeTotal);
        Assert.Equal(16, ally.LifeTotal);
    }

    private static Permanent Source(TestGame game, string recipient)
    {
        var trigger = Assert.IsType<TriggerDef.YourCreatureSubtypeGroupHitsAPlayer>(Grammar.Engine.Start().Read<TriggerDef>(
            NodeKind.Trigger, new Phrase("Whenever one or more Dragons you control deal combat damage to " + recipient)));
        var definition = CardDefinition.Creature("Trigger bearer", "", 1, 5)
            .WithAbility(new TriggeredAbilityDef(trigger, new EffectDef.GainLife(QuantityDef.Of(1)))).Build();
        return (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
    }

    private static Permanent Creature(TestGame game, Player controller, string name, int power, CardSubtype subtype = CardSubtype.Dragon)
    {
        var definition = CardDefinition.Creature(name, "", power, 5).WithSubtype(subtype).Build();
        return (Permanent)game.Place(controller, DefinitionBuild.Build(definition, controller));
    }
}
