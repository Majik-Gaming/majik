using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CreatedTokenFateInAGameTests
{
    public static TheoryData<TokenFateAction, TokenFateTiming, string> ControlChanges()
    {
        var rows = new TheoryData<TokenFateAction, TokenFateTiming, string>();
        foreach (var action in Enum.GetValues<TokenFateAction>())
            foreach (var timing in Enum.GetValues<TokenFateTiming>())
                foreach (var change in new[] { "stolen", "given back", "source gone", "source stolen" })
                    rows.Add(action, timing, change);
        return rows;
    }

    // CR 603.7d-e, 701.21a: the instruction belongs to the player who made the tokens. A sacrifice takes
    // only the tokens that player still controls when the ability resolves.
    [Theory]
    [MemberData(nameof(ControlChanges))]
    public async Task TheBatchGoesByWhoControlsItAtThatMoment(TokenFateAction action, TokenFateTiming timing, string change)
    {
        using var game = TableWithDeck(4);
        var source = PlaceTrigger(game, StepStateType.BeginningOfCombat, MakeBatch(2, action, timing));
        game.SetTurn(game.Alice);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        var batch = Tokens(game);
        Assert.Equal(2, batch.Length);
        if (change is "stolen" or "given back") game.Services.Effects.Register(ControlEffects.Gain(batch[0], game.Bob));
        if (change == "given back") game.Services.Effects.Register(ControlEffects.Gain(batch[0], game.Alice));
        if (change == "source gone") game.Leave(source, ZoneType.Graveyard);
        if (change == "source stolen") game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        var moves = game.Record<CardMovedEvent>();

        await game.BeginStepAsync(timing == TokenFateTiming.EndOfCombat ? StepStateType.EndOfCombat : StepStateType.End);

        var stays = change == "stolen" && action == TokenFateAction.Sacrifice;
        Assert.Equal(stays, batch[0].IsPresentOnBattlefield);
        Assert.False(batch[1].IsPresentOnBattlefield);
        var destination = action switch
        {
            TokenFateAction.Exile => ZoneType.Exile,
            TokenFateAction.ReturnToHand => ZoneType.Hand,
            TokenFateAction.PutOnTop => ZoneType.Library,
            _ => ZoneType.Graveyard,
        };
        Assert.Equal(stays ? 1 : 2, moves.Count(move => batch.Contains(move.Card) && move.ToZone == destination));
        Assert.Empty(Waiting(game));
    }

    // CR 800.4a: the tokens and the delayed ability are the departed player's.
    [Theory]
    [InlineData(TokenFateAction.Exile, TokenFateTiming.EndOfCombat)]
    [InlineData(TokenFateAction.Sacrifice, TokenFateTiming.NextEndStep)]
    [InlineData(TokenFateAction.Sacrifice, TokenFateTiming.YourNextEndStep)]
    public async Task EverythingLeavesWithThePlayerWhoMadeTheTokens(TokenFateAction action, TokenFateTiming timing)
    {
        using var game = TableWithDeck(4);
        PlaceTrigger(game, StepStateType.BeginningOfCombat, MakeBatch(2, action, timing));
        game.SetTurn(game.Alice);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        game.Services.Effects.Register(ControlEffects.Gain(Tokens(game)[0], game.Bob));
        var departure = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await departure.WaitAsync(HangGuard.Bound);

        Assert.Empty(Tokens(game));
        Assert.Empty(Waiting(game));
        game.SetTurn(game.Bob, StepStateType.PostCombatMain);
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        await game.BeginStepAsync(StepStateType.End);
    }

    // CR 614.1a, 616.1: a batch doubled and raised as it is made goes whole, and no other token with it.
    [Theory]
    [InlineData(War)]
    [InlineData(Navy)]
    public async Task ARaisedAttackingBatchGoesWholeAndNothingElseDoes(string name)
    {
        using var game = TableWithDeck(4);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, name);
        var bystander = (Permanent)game.Place(game.Alice, new Creature("Bystander Token", "", 1, 1) { IsToken = true });
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (intent, _) => intent.Controller == game.Alice, (intent, _) => intent with { Count = intent.Count * 2 + 1 }));
        AttackWith(game, (Permanent)game.Place(game.Alice, "Grizzly Bears"));
        for (var i = 0; i < 3; i++) game.Script(game.Alice).QueueChoice(_ => [game.Carol]);
        var attacking = 0;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            attacking = Tokens(game).Count(token => token.IsTapped && game.Game.Combat!.AttackOf(token) is not null);
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        Assert.Equal(3, attacking);
        Assert.Equal([bystander], Tokens(game));
        Assert.Empty(Waiting(game));
    }
}
