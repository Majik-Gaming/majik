using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class RecentEntrantTargetInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsPreferToGiveCountersToTheirEntrantThatCanAttack(int seats, bool clientBot)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var you = game.Alice;
        var source = game.Place(you, EnteredThisTurnInAGameTests.Build(game, "Drannith Ruins"));
        var ability = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        var waiting = (Permanent)await game.EnterAsync(you, "Colossal Dreadmaw");
        var ready = (Permanent)await game.EnterAsync(you, "Grizzly Bears");
        var opposing = (Permanent)await game.EnterAsync(game.Players[^1], "Colossal Dreadmaw");
        game.Services.Effects.Register(AbilityEffects.Grant(ready, "Haste"));
        game.SetTurn(you);
        game.AddMana(you, "2");
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.Script(you).OtherTargets = request => bot.ChooseTargetsAsync(game.Context(you), request).GetAwaiter().GetResult();

        Assert.True(await game.ActivateAsync(you, ability));
        await game.ResolveAsync();

        Assert.Equal(2, ready.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, waiting.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, opposing.Counters.Count(CounterType.PlusOnePlusOne));
    }

    // The bots go by the target's filter: neither the prompt's label nor the candidates put in place of the filter change the choice.
    [Fact]
    public async Task ThePromptsWordsDoNotDecideWhoTheCountersServe()
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(2);
        var source = game.Place(game.Alice, EnteredThisTurnInAGameTests.Build(game, "Drannith Ruins"));
        var ready = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.Grant(ready, "Haste"));
        game.SetTurn(game.Alice);
        var printed = Assert.Single(Assert.IsType<ActivatedAbility>(
            Assert.Single(source.Abilities.OfType<IActivatedAbility>())).TargetRequests);

        var relabelled = printed.WithCandidates([ready]) with { Description = "the creature you choose" };

        Assert.True(TurnChangePolicy.ServesNow(relabelled, ready, game.Context(game.Alice)));
    }

    // Fighting now makes a creature worth the counters only on the bot's own side, whichever wording asks for the target.
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task AnOpponentsAttackerIsNotWhoTheCountersServe(bool recent, bool clientBot)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(2);
        var you = game.Alice;
        var source = game.Place(you, EnteredThisTurnInAGameTests.Build(game, "Drannith Ruins"));
        var own = (Permanent)await game.EnterAsync(you, "Grizzly Bears");
        var attacker = (Permanent)await game.EnterAsync(game.Bob, "Colossal Dreadmaw");
        game.Services.Effects.Register(AbilityEffects.Grant(attacker, "Haste"));
        game.SetTurn(game.Bob);
        LiveAttack.Declare(game.Bob, you, attacker);
        var request = recent
            ? Assert.Single(Assert.IsType<ActivatedAbility>(Assert.Single(source.Abilities.OfType<IActivatedAbility>())).TargetRequests)
                .WithCandidates([attacker, own])
            : new TargetRequest("up to two target creatures", 0, 2, [attacker, own])
            {
                Effect = new EffectDef.PutCounters(new Affected.Target(0, Distributive: true), CounterType.PlusOnePlusOne, 1),
            };
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();

        Assert.Same(own, Assert.Single(await bot.ChooseTargetsAsync(game.Context(you), request)));
        Assert.False(TurnChangePolicy.ServesNow(request, attacker, game.Context(you)));

        LiveAttack.Block(own, attacker);
        Assert.True(TurnChangePolicy.ServesNow(request, own, game.Context(you)));
        Assert.False(TurnChangePolicy.ServesNow(request, attacker, game.Context(you)));
    }
}
