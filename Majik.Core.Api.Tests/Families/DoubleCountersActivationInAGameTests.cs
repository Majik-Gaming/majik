using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(DoubleCountersActivationFamily.FamilyName)]
public sealed class DoubleCountersActivationInAGameTests
{
    public static IPlaysLine LineGame => new CardLineGame(async (name, _) =>
    {
        foreach (var seats in new[] { 2, 4 }) await Play(name, seats);
    });

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static WholeLineFamily Family => FamilyRegistry.LineFamily(DoubleCountersActivationFamily.FamilyName);

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    [SecondEffectCase]
    public async Task EveryCardDoublesItsRecipients(string name)
    {
        await Play(name, 2);
        await Play(name, 4);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 4)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 4)]
    public async Task BothBotsTradeATokenToDoubleFourCounters(bool client, int counters)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        game.SetTurn(you);
        var cabinet = (Permanent)game.Place(you, "Arcade Cabinet");
        var target = (Permanent)game.Place(you, "Grizzly Bears");
        var fodder = TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(1, 1, [CardSubtype.Soldier]),
            you, game.Services.Zones);
        using (game.Game.EnterScope())
            CountersService.Add(target, CounterType.PlusOnePlusOne, counters);
        game.AddMana(you, "CC");
        var ability = Assert.Single(cabinet.Abilities.OfType<IActivatedAbility>());
        Assert.Equal(counters == 4, CreatureSacrificeActivationPolicy.WorthActivating(ability, you, game.Players) == true);
        IPlayerAgent bot = client
            ? new Majik.Bot.BotPlayerAgent(you, new Majik.Bot.BotConfig("Default", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent();
        game.SetAgent(you, bot);

        var action = await bot.ChoosePriorityActionAsync(game.Context(you));
        if (counters == 4)
        {
            var activate = Assert.IsType<PriorityAction.ActivateAbility>(action);
            Assert.Same(cabinet, activate.Ability.Source);
            Assert.True(await game.ActAsync(you, activate));
            await game.ResolveAsync();
        }
        else Assert.IsNotType<PriorityAction.ActivateAbility>(action);

        Assert.Equal(counters == 4 ? 8 : counters, target.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(counters != 4, fodder.Zone == ZoneType.Battlefield);
    }

    private static async Task Play(string name, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var target = TriggerEventGame.Creature(game, you);
        var other = TriggerEventGame.Creature(game, game.Bob);
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, name));
        source.ClearSummoningSickness();
        var activation = Assert.Single(source.Abilities.OfType<ActivatedAbility>(),
            activity => activity.Definition is ActivatedAbilityDef { Effect: EffectDef.DoubleCounters });
        var frame = Assert.IsType<ActivatedAbilityDef>(activation.Definition);
        // CR 704.5f: a printed 0/0 has its counters before state-based actions are checked.
        using (game.Game.EnterScope())
        {
            foreach (var permanent in new[] { source, target, other })
            {
                CountersService.Add(permanent, CounterType.PlusOnePlusOne, 2);
                CountersService.Add(permanent, CounterType.Charge, 3);
            }
            if (frame.Costs.Any(cost => cost is CostDef.Sacrifice))
                game.Place(you, TokenFactory.CreateTreasure(you));
        }
        await game.ResolveAsync();

        await ScenarioKit.PutReplacement(game, you, "Vorinclex, Monstrous Raider");
        game.AddMana(you, "CCCCCCGGUU");
        Assert.True(await game.ActivateAsync(you, activation, frame.Targets.Count > 0 ? [target] : []));
        await game.ResolveAsync();

        var effect = Assert.IsType<EffectDef.DoubleCounters>(frame.Effect);
        Assert.Equal(effect.Who is Affected.Target or Affected.Each ? 6 : 2, target.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(effect.Who is Affected.ThisObject or Affected.Each ? 6 : 2, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(effect.Who is Affected.Target && effect.Counter is null ? 9 : 3, target.Counters.Count(CounterType.Charge));
        Assert.Equal(2, other.Counters.Count(CounterType.PlusOnePlusOne));
    }
}
