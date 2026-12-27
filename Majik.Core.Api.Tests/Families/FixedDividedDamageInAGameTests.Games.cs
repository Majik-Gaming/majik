using FluentAssertions;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class FixedDividedDamageInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task CastsWithNoneOrOneTarget(int seats, bool choose)
    {
        using var game = Seats(seats);
        var spell = game.Place(game.Alice, "Boulderfall", ZoneType.Hand);
        game.AddMana(game.Alice, "6RR");
        game.Script(game.Alice).QueueTargets(choose ? [game.Bob] : []);
        if (choose) game.Script(game.Alice).QueueDamageDivision(5);
        else game.Script(game.Alice).QueueDamageDivision((_, _) => throw new InvalidOperationException("Nothing to divide"));
        Assert.True(await game.CastAsync(game.Alice, spell));
        var stack = Assert.IsType<StackSpell>(game.Services.Stack.Top);
        Assert.Equal(choose ? 1 : 0, stack.ChosenTargets.Count);
        if (choose) Assert.Equal(5, Assert.Single(stack.ChosenDamageDivision!).Amount);
        else Assert.Null(stack.ChosenDamageDivision);
        await game.ResolveAsync();
        Assert.Equal(choose ? 15 : 20, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task VolleyCanBeCastFromHandAndThenWithFlashback(int seats)
    {
        using var game = Seats(seats);
        var spell = game.Place(game.Alice, "Volley of Boulders", ZoneType.Hand);
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(wall, 1));
        await Cast(game, spell, "8R", [wall, game.Bob], [4, 2]);
        await game.ResolveAsync();
        Assert.Equal(3, wall.MarkedDamage);
        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);

        game.AddMana(game.Alice, "RRRRRR");
        var flashback = Assert.Single(GroupFlashbackInAGameTests.Offers(game, game.Alice, spell),
            action => action.AlternativeCost is FlashbackAlternativeCost);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueDamageDivision(6);
        Assert.True(await game.ActAsync(game.Alice, flashback));
        await game.ResolveAsync();
        Assert.Equal(12, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Exile, spell.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task ACopyRetargetsOnlyTheChosenPositionAndForksKeepTheShares(int seats)
    {
        using var game = Seats(seats);
        var spell = game.Place(game.Alice, "Pyrotechnics", ZoneType.Hand);
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var newTarget = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        await Cast(game, spell, "4R", [wall, game.Bob], [3, 1]);
        var original = Assert.IsType<StackSpell>(game.Services.Stack.Top);
        await ScenarioKit.Cast(game, game.Bob, "Twincast", "UU", original);
        game.Script(game.Bob).QueueTargets([newTarget]);
        game.Script(game.Bob).QueueTargets([]);
        using var scope = game.Game.EnterScope();
        var stack = game.Services.Stack;
        await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context(game.Bob));
        var copy = Assert.IsType<StackSpell>(stack.Top);
        Assert.Equal(new[] { ((object)newTarget, 3), (game.Bob, 1) },
            copy.ChosenDamageDivision!.Select(share => (share.Target, share.Amount)));
        Assert.Equal(new[] { ((object)wall, 3), (game.Bob, 1) },
            original.ChosenDamageDivision!.Select(share => (share.Target, share.Amount)));

        var before = Fork(game);
        ScenarioKit.Leave(game, wall, ZoneType.Exile);
        var after = Fork(game);
        foreach (var fork in new[] { before, after })
        {
            Assert.Empty(fork.State.StackCopyIssues);
            using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
            Assert.Equal(3, ((Permanent)fork.State.CardMap[newTarget.InstanceId]).MarkedDamage);
            Assert.Equal(18, fork.Game.PlayersAsSetUp[1].LifeTotal);
        }
        Assert.Equal(3, ((Permanent)before.State.CardMap[wall.InstanceId]).MarkedDamage);
        Assert.Equal(0, ((Permanent)after.State.CardMap[wall.InstanceId]).MarkedDamage);
        Assert.Equal(20, game.Bob.LifeTotal);
        await ScenarioKit.Cast(game, game.Alice, "Counterspell", "UU", original);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.Equal(3, newTarget.MarkedDamage);
        Assert.Equal(0, wall.MarkedDamage);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ItsDamageIsSimultaneousAcrossRecipientTypes(int seats)
    {
        using var game = Seats(seats);
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var walker = (Permanent)await game.EnterAsync(game.Bob, "Karn, the Great Creator");
        var battle = (Permanent)await game.EnterAsync(game.Bob, "Invasion of Gobakhan // Lightshield Array");
        await game.ResolveAsync();
        var loyalty = walker.Counters.Count(CounterType.Loyalty);
        var defense = battle.Counters.Count(CounterType.Defense);
        var spell = game.Place(game.Alice, "Volley of Boulders", ZoneType.Hand);
        await Cast(game, spell, "8R", [wall, walker, battle, game.Bob], [2, 2, 1, 1]);
        spell.AddAbility(new KeywordAbility("Lifelink", spell, game.Alice));
        game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(wall, 1));
        var seen = new List<(int Damage, int Loyalty, int Defense, int Life)>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(hit =>
        {
            Assert.Same(spell, hit.SourceCard);
            Assert.Equal(DamageType.Spell, hit.DamageType);
            seen.Add((wall.MarkedDamage, walker.Counters.Count(CounterType.Loyalty),
                battle.Counters.Count(CounterType.Defense), game.Bob.LifeTotal));
        });
        var lives = game.Record<LifeChangedEvent>();
        await game.ResolveAsync();
        Assert.Equal(4, seen.Count);
        Assert.All(seen, state => Assert.Equal((1, loyalty - 2, defense - 1, 19), state));
        Assert.Equal(25, game.Alice.LifeTotal);
        Assert.Equal(25, Assert.Single(lives, change => change.Player == game.Alice).NewLife);
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    [InlineData("engine")]
    public async Task BotsGiveLethalSharesWithoutTargetingTheirOwnSide(string kind)
    {
        using var game = Seats(kind == "mcts" ? 2 : 4);
        var spell = game.Place(game.Alice, "Pyrotechnics", ZoneType.Hand);
        var bear = game.Place(game.Bob, "Grizzly Bears");
        var elf = game.Place(game.Players[^1], "Llanowar Elves");
        for (var index = 0; index < 100; index++) game.Place(game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "4R");
        game.SetAgent(game.Alice, kind switch
        {
            "heuristic" => new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 183)),
            "mcts" => new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "mcts", RandomSeed: 183,
                MaxMctsIterations: 8, PrioritySearchEnabled: false)),
            _ => new HeuristicBotAgent(),
        });
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [])));
        var shares = Assert.IsType<StackSpell>(game.Services.Stack.Top).ChosenDamageDivision!;
        Assert.Equal(3, shares.Count);
        Assert.Equal(2, Assert.Single(shares, share => share.Target == bear).Amount);
        Assert.Equal(1, Assert.Single(shares, share => share.Target == elf).Amount);
        Assert.DoesNotContain(shares, share => share.Target == game.Alice
            || share.Target is ICard permanent && permanent.Controller == game.Alice);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, bear.Zone);
        Assert.Equal(ZoneType.Graveyard, elf.Zone);
    }

    private static TestGame Seats(int count)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var game = new TestGame(seat, seat, count == 4 ? seat : null, dave: count == 4 ? seat : null);
        game.SetTurn(game.Alice);
        return game;
    }

    private static async Task Cast(TestGame game, ICard spell, string mana, object[] targets, int[] split)
    {
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueTargets(targets);
        game.Script(game.Alice).QueueDamageDivision(split);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
    }

    private static SandboxGame Fork(TestGame game) => SandboxGame.From(game.Players, new GameRandom(183),
        _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, CardData.EmbeddedCardRepository.Shared);
}
