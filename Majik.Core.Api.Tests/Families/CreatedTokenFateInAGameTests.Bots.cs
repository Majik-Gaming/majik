using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CreatedTokenFateInAGameTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BothBotsHoldATemporaryBlockerAndCastTheirHastyAttackers(bool shipped)
    {
        using var game = TableWithDeck(2);
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, "Island");
        game.Place(you, "Mountain");
        game.Place(you, "Mountain");
        game.Place(you, "Tidal Wave", ZoneType.Hand);
        game.AddMana(you, "4UR");
        IPlayerAgent agent = shipped ? new BotPlayerAgent(you, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent();
        game.SetAgent(you, agent);

        Assert.Equal(PriorityAction.Pass, await agent.ChoosePriorityActionAsync(game.Context(you)));
        var sorcery = game.Place(you, "Thatcher Revolt", ZoneType.Hand);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(sorcery, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Equal(3, Tokens(game).Length);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Empty(Tokens(game));
    }

    // CR 513.2: the Wall lasts through the caster's own turn, in which a defender does nothing.
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ATemporaryWallIsCastToBlockAndNotInTheEndStep(bool shipped, bool attacked)
    {
        using var game = TableWithDeck(2);
        var wave = game.Place(game.Alice, "Tidal Wave", ZoneType.Hand);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Island");
        game.SetAgent(game.Alice, Bot(game.Alice, shipped));
        if (!shipped) FloatEachStep(game, "2U");
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        giant.ClearSummoningSickness();
        if (attacked) game.Script(game.Bob).QueueAttackers(new CombatPlan([new(giant, game.Alice)]));

        await game.RunTurnAsync(game.Bob);

        Assert.Equal(attacked ? ZoneType.Graveyard : ZoneType.Hand, wave.Zone);
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(!attacked, giant.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HastyTokensAttackBeforeTheyAreGivenUp(bool shipped)
    {
        using var game = TableWithDeck(2);
        var feeder = (Permanent)game.Place(game.Alice, "Carrion Feeder");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Thatcher Revolt", ZoneType.Hand);
        if (!shipped) game.AddMana(game.Alice, "2R");
        game.SetAgent(game.Alice, Bot(game.Alice, shipped));
        game.SetTurn(game.Alice);

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        Assert.Equal(16, game.Bob.LifeTotal);
        Assert.Equal(2, feeder.GetEffectivePower());
        Assert.Empty(Tokens(game));
    }

    // Facing a lethal attack, a bot keeps blockers home; this token is gone before that attack comes.
    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    public async Task ATokenThatLeavesThisTurnIsNotKeptHomeToBlock(bool shipped, int seats)
    {
        using var game = TableWithDeck(seats);
        game.Alice.LoseLife(16);
        var maker = PlaceTrigger(game, StepStateType.BeginningOfCombat,
            new EffectDef.CreateCreatureTokens(QuantityDef.Of(1), 3, 6, ManaColor.Red, Seq.Of(CardSubtype.Elemental), Seq.Of("Haste"))
            { Fate = new(TokenFateAction.Sacrifice, TokenFateTiming.NextEndStep, TokenFateReference.It) });
        maker.Tap();
        foreach (var opponent in game.Players.Skip(1))
            for (var i = 0; i < 2; i++) ((Permanent)game.Place(opponent, "Hill Giant")).Tap();
        game.SetAgent(game.Alice, Bot(game.Alice, shipped));
        game.SetTurn(game.Alice);

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        Assert.Equal(3, game.Players.Skip(1).Sum(opponent => 20 - opponent.LifeTotal));
    }

    private static IPlayerAgent Bot(Player you, bool shipped) =>
        shipped ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();

    // The engine's own bot does not tap lands for a cast it proposes (board item 348966503).
    private static void FloatEachStep(TestGame game, string mana) => game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
    {
        if (step.StepType is not StepStateType.Untap and not StepStateType.Cleanup) game.AddMana(game.Alice, mana);
    });
}
