using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class AttackingTokenBatchInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCastAndCopiedSourceBothFireForTheirControllerAfterTheOriginalLeaves(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Bob);
        var original = (Permanent)await ScenarioKit.Cast(game, game.Bob, Rite, "2RW");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, original.Zone);
        using (game.Game.EnterScope()) original.ChangeController(game.Alice);
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueFromPile(original);
        var copy = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Mirrormade", "1UU");
        await game.ResolveAsync();
        Assert.Equal(Rite, copy.GetEffectiveName());

        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(Attacker(game), game.Bob)]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Equal(2, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count());
            ScenarioKit.Leave(game, original);
            return PriorityAction.Pass;
        });
        for (var i = 0; seats == 4 && i < 2; i++)
            script.QueueChoice(options => [options.Single(o => o == game.Carol)]);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(2, Tokens(game).Length);
        Assert.DoesNotContain(game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
        Assert.Equal(ZoneType.Graveyard, original.Zone);
    }

    [Fact]
    public async Task TheFinalEntryControllerCannotJoinAnotherPlayersAttack()
    {
        using var game = Table(4);
        game.Place(game.Alice, Rite);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => intent.ToZone == ZoneType.Battlefield && intent.Card is Permanent { IsToken: true },
            (intent, _) => intent with { Controller = game.Carol }, step: ReplacementStep.IncomingControl));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(Attacker(game), game.Bob)]));
        game.Script(game.Alice).QueueChoice(_ => throw new InvalidOperationException("No defender choice is needed."));
        game.Script(game.Carol).QueueChoice(_ => throw new InvalidOperationException("No defender choice is needed."));

        await game.RunTurnAsync(game.Alice);

        var token = Assert.Single(game.Carol.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
        Assert.True(token.IsTapped);
        Assert.True(CombatAbilities.HasHaste(token));
        Assert.Equal(20, game.Carol.LifeTotal);
        Assert.Equal(18, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsAimTheBatchAtAnUnblockableKill(bool desktop)
    {
        using var game = Table(4);
        game.Place(game.Alice, Rite);
        Attacker(game);
        Attacker(game);
        game.Place(game.Bob, new Creature("Unhelpful Defender", "", 0, 6));
        game.Place(game.Carol, "Propaganda");
        game.Carol.LoseLife(18);
        game.SetAgent(game.Alice, desktop
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 19))
            : new HeuristicBotAgent());
        var aims = new List<Guid>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ToZone == ZoneType.Battlefield && e.Card is Permanent { IsToken: true } token)
                aims.Add(Assert.IsType<Attack>(game.Game.Combat!.AttackOf(token)).Target.DefendingPlayer);
        });

        await game.RunTurnAsync(game.Alice);

        Assert.NotEmpty(aims);
        Assert.Equal(game.Carol.Id, aims[0]);
        Assert.True(game.Carol.HasLost);
    }
}
