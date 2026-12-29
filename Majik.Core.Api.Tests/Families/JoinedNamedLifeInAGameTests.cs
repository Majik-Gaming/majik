using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A named player's life inside an ordered instruction, as both bots judge it (CR 119.3, 608.2c, 704.3).</summary>
public sealed class JoinedNamedLifeInAGameTests
{
    public static TheoryData<int, int, bool> Places()
    {
        var data = new TheoryData<int, int, bool>();
        foreach (var seats in new[] { 2, 4 })
            foreach (var client in new[] { false, true })
                for (var step = 0; step < 3; step++) data.Add(step, seats, client);
        return data;
    }

    [Theory]
    [MemberData(nameof(Places))]
    public async Task NoBotPaysForAnOpponentsGainInAnyStep(int step, int seats, bool client)
    {
        var (game, bot, ability) = Table(seats, client, Joined(step, new EffectDef.GainLife(QuantityDef.Of(4), new Drawers.Target(0)),
            Gain(1), Gain(1)), TargetSpec.Opponent());
        using var played = game;

        Assert.True(InstructionWorth.ActivationGain(ability, game.Context(game.Alice)) <= 0);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
    }

    [Theory]
    [MemberData(nameof(Places))]
    public async Task EitherBotNamesItselfForTheGainInAnyStep(int step, int seats, bool client)
    {
        var (game, _, ability) = Table(seats, client, Joined(step, new EffectDef.GainLife(QuantityDef.Of(4), new Drawers.Target(0)),
            Gain(1), Gain(1)), TargetSpec.Player());
        using var played = game;
        // A tie between the players would go to the one with the least life.
        game.Players[^1].LifeTotal = 3;
        Assert.Same(game.Alice, InstructionWorth.OfActivation((ActivatedAbility)ability, game.Context(game.Alice))?.Aim);

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateAbility(ability, [])));
        await game.ResolveAsync();

        Assert.Equal(26, game.Alice.LifeTotal);
        Assert.Equal(3, game.Players[^1].LifeTotal);
    }

    // CR 704.3: only the totals after the last step count, so the order of the loss and the gain doesn't matter.
    [Theory]
    [InlineData(1, 1, 20, 20, true)]
    [InlineData(1, 1, 8, 20, true)]
    [InlineData(1, 1, 1, 20, true)]
    [InlineData(2, 1, 20, 20, true)]
    [InlineData(2, 1, 9, 20, true)]
    [InlineData(2, 1, 8, 20, false)]
    [InlineData(2, 1, 2, 20, false)]
    [InlineData(2, 1, 2, 2, true)]
    [InlineData(2, 1, 1, 2, false)]
    public async Task EitherBotWeighsATableWideLossBesideAGainAtTheEnd(int loss, int gain, int life, int foeLife, bool worth)
    {
        foreach (var seats in new[] { 2, 4 })
            foreach (var client in new[] { false, true })
                foreach (var first in new[] { false, true })
                {
                    var everyone = new EffectDef.LoseLife(LifeLosers.EachPlayer, QuantityDef.Of(loss));
                    var (game, bot, ability) = Table(seats, client, first ? Steps(everyone, Gain(gain)) : Steps(Gain(gain), everyone));
                    using var played = game;
                    game.Alice.LifeTotal = life;
                    game.Players[^1].LifeTotal = foeLife;
                    var context = $"{seats} seats, client {client}, loss first {first}";

                    Assert.True(worth == InstructionWorth.ActivationGain(ability, game.Context(game.Alice)) > 0, context);
                    var chosen = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
                    if (!worth)
                    {
                        Assert.IsType<PriorityAction.PassAction>(chosen);
                        continue;
                    }
                    Assert.True(await game.ActAsync(game.Alice, Assert.IsType<PriorityAction.ActivateAbility>(chosen)));
                    await game.ResolveAsync();
                    Assert.False(game.Alice.HasLost, context);
                    Assert.Equal(life - loss + gain, game.Alice.LifeTotal);
                    Assert.Equal(foeLife <= loss, game.Players[^1].HasLost);
                }
    }

    // CR 704.5a, 704.3: an opponent whose life comes back in the same resolution has not lost.
    [Fact]
    public void AnOpponentWhoGainsTheLifeBackIsNotFinished()
    {
        var drain = new EffectDef.LoseLife(LifeLosers.EachOpponent, QuantityDef.Of(2));
        var (game, _, ability) = Table(4, client: false, Steps(drain, new EffectDef.GainLife(QuantityDef.Of(3), new Drawers.Target(0))),
            TargetSpec.Opponent());
        using var played = game;
        foreach (var player in game.Players.Skip(1)) player.LifeTotal = 2;
        var context = game.Context(game.Alice);

        Assert.InRange(InstructionWorth.ActivationGain(ability, context)!.Value, SacrificeGain.Win, 2 * SacrificeGain.Win);
    }

    // The target of a gain that a card draw follows (Healing Hands), also where a gain is a loss (Tainted Remedy, CR 614.6).
    [Theory]
    [InlineData(2, false, false)]
    [InlineData(4, false, false)]
    [InlineData(2, true, false)]
    [InlineData(4, true, false)]
    [InlineData(2, false, true)]
    [InlineData(4, false, true)]
    [InlineData(2, true, true)]
    [InlineData(4, true, true)]
    public async Task EitherBotAimsHealingHandsWhereItHelps(int seats, bool client, bool remedy)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var foe = game.Players[^1];
        var spell = game.Place(game.Alice, "Healing Hands", ZoneType.Hand);
        var drawn = game.Place(game.Alice, "Forest", ZoneType.Library);
        if (remedy) game.Place(game.Alice, "Tainted Remedy");
        game.Alice.LifeTotal = 8;
        foe.LifeTotal = 3;
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2W");
        Bot(game, client);

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [])));
        await game.ResolveAsync();

        Assert.Equal(remedy ? 8 : 12, game.Alice.LifeTotal);
        Assert.Equal(remedy, foe.HasLost);
        Assert.Equal(remedy ? -1 : 3, foe.LifeTotal);
        Assert.NotEqual(ZoneType.Library, drawn.Zone);
    }

    private static EffectDef.GainLife Gain(int amount) => new(QuantityDef.Of(amount));

    private static EffectDef.Instructions Joined(int place, EffectDef named, EffectDef one, EffectDef other) =>
        place switch { 0 => Steps(named, one, other), 1 => Steps(one, named, other), _ => Steps(one, other, named) };

    private static EffectDef.Instructions Steps(params EffectDef[] steps) =>
        new(new Seq<EffectDef>(steps)) { Joins = new(steps.Skip(1).Select(_ => EffectDef.StepJoin.Sentence)) };

    private static (TestGame Game, IPlayerAgent Bot, IActivatedAbility Ability) Table(int seats, bool client, EffectDef effect,
        params TargetSpec[] targets)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        var game = new TestGame();
        var definition = CardDefinition.Artifact("Fixture", "{1}").WithAbility(new ActivatedAbilityDef(
            Seq.Of<CostDef>(new CostDef.TapSelf()), new Seq<TargetSpec>(targets), effect, TimingDef.AnyTime)).Build();
        var source = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        game.SetTurn(game.Alice, turn: 2);
        return (game, Bot(game, client), Assert.Single(source.Abilities.OfType<IActivatedAbility>()));
    }

    private static IPlayerAgent Bot(TestGame game, bool client)
    {
        IPlayerAgent bot = client ? BotSeat.Create(game.Alice, "Default", 31, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        return bot;
    }
}
