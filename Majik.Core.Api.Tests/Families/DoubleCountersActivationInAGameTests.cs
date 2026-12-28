using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Services;
using Majik.Core.Tokens;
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
        await game.ResolveAsync();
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
