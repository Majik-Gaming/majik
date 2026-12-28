using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CombatDamageToOtherOpponentsInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotAttacksTheOpenSeatToFinishAnOpponentWhoCouldBlock(bool client)
    {
        using var game = Table(4);
        var source = (Permanent)game.Place(game.Alice, Prometheus);
        source.Counters.Add(CounterType.Charge, 8);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(source, 1, 0));
        source.ClearSummoningSickness();
        game.Carol.LifeTotal = 7;
        game.Place(game.Carol, "Air Elemental");
        game.Place(game.Players[3], "Air Elemental");
        Assert.True(AttackRewardPolicy.OnOpenHit(source, game.Bob) > 0);
        Assert.Equal(0, AttackRewardPolicy.OnOpenHit(source, game.Players[3]));
        var combat = game.Record<CombatDamageDealtEvent>();
        var damage = game.Record<DamageDealtEvent>();
        game.SetAgent(game.Alice, Bot(game.Alice, client));

        await game.RunTurnAsync(game.Alice);

        Assert.Same(game.Bob, Assert.Single(combat, hit => hit.Source == source).TargetPlayer);
        Assert.Equal(7, Assert.Single(damage, hit => hit.DamageType == DamageType.Ability && hit.TargetPlayer == game.Carol).Amount);
        Assert.True(game.Carol.HasLost);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotCreditsTheRecipientsWhenCastingTheShip(bool client)
    {
        using var game = Table(4);
        var card = game.Place(game.Alice, Prometheus, ZoneType.Hand);
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        for (var land = 0; land < 5; land++) game.Place(game.Alice, "Wastes");
        game.AddMana(game.Alice, "{C}{C}{C}{C}{C}");
        var context = game.Context(game.Alice);
        Assert.Equal(2, CastJudge.ExtraCombatDamageRecipients(context, card));
        var cast = Assert.IsType<PriorityAction.CastSpell>(await Bot(game.Alice, client).ChoosePriorityActionAsync(context));
        Assert.Same(card, cast.Card);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();
        Assert.True(card.IsPresentOnBattlefield);
    }

    private static IPlayerAgent Bot(Player player, bool client) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: 31, Strategy: "heuristic"))
        : new HeuristicBotAgent();
}
