using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 701.10e. Doublings counted by hand: with two replacements in either order, on permanents whose counters set
/// something off, and by a copy with a target of its own. And what a bot leaves alone.</summary>
public sealed class DoubleCountersByHandTests
{
    // CR 616.1: "one more" reads +1/+1 counters only. Three of them: (3 + 1) * 2 or 3 * 2 + 1 are added.
    [Theory]
    [InlineData(0, 11)]
    [InlineData(1, 10)]
    public async Task ThePlayerOrdersOneMoreAndTwiceThatMany(int order, int expected)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        var bears = (Permanent)game.Place(you, "Grizzly Bears");
        Put(game, bears, CounterType.PlusOnePlusOne, 3);
        Put(game, bears, CounterType.Charge, 1);
        Put(game, bears, CounterType.Flying, 2);
        await ScenarioKit.PutReplacement(game, you, "Hardened Scales");
        await ScenarioKit.PutReplacement(game, you, "Doubling Season");
        game.Script(you).QueueReplacementOrder(order);
        var placed = game.Record<CounterAddedEvent>();

        await Vorel(game, bears);

        Assert.Single(game.Script(you).ReplacementOrdersAsked);
        Assert.Equal(expected, bears.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(3, bears.Counters.Count(CounterType.Charge));
        Assert.Equal(6, bears.Counters.Count(CounterType.Flying));
        Assert.Equal(3, placed.Count);
    }

    // CR 306.5, 310.4, 702.63a, 704.5q, 715.2b: loyalty, defense, time and lore counters are counters like any other.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DeepglowSkateDoublesEveryKindOfPermanentItNames(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        var walker = await game.EnterAsync(you, new Planeswalker("Walker fixture", "{3}", 4));
        var both = (Permanent)game.Place(you, "Grizzly Bears");
        Put(game, both, CounterType.PlusOnePlusOne, 3);
        Put(game, both, CounterType.MinusOneMinusOne, 1);
        game.Script(game.Bob).QueueChoice(_ => [you]);
        var siege = await game.EnterAsync(game.Bob, new Battle("Siege fixture", "{2}{R}", 5, subtypes: [CardSubtype.Siege]));
        game.Script(game.Bob).QueueTargets([you]);
        var vanishing = (Permanent)await game.EnterAsync(game.Bob, "Keldon Marauders");
        var suspended = game.Place(you, "Rift Bolt", ZoneType.Exile);
        await game.ResolveAsync();
        object[] named = [walker, both, siege, vanishing];
        game.Script(you).OtherTargets = request =>
        {
            Assert.All(named, permanent => Assert.Contains(permanent, request.LegalCandidates));
            Assert.DoesNotContain(suspended, request.LegalCandidates);
            return named;
        };

        await game.EnterAsync(you, "Deepglow Skate");
        await game.ResolveAsync();

        Assert.Equal(8, walker.Counters.Count(CounterType.Loyalty));
        Assert.Equal(10, siege.Counters.Count(CounterType.Defense));
        Assert.Equal(4, vanishing.Counters.Count(CounterType.Time));
        Assert.Equal((4, 0), (both.Counters.Count(CounterType.PlusOnePlusOne), both.Counters.Count(CounterType.MinusOneMinusOne)));
    }

    // CR 714.2b: from two lore counters to four, a chapter that is passed over triggers too, and the Saga is done.
    [Fact]
    public async Task ASagaReachesTheChapterTheDoublingPasses()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        game.SetTurn(you);
        var saga = (Permanent)await game.EnterAsync(you, "The Huntsman's Redemption");
        await game.ResolveAsync();
        game.Script(you).QueueChoice(_ => []);
        Put(game, saga, CounterType.Lore, 1);
        await game.ResolveAsync();
        Assert.Equal(2, saga.Counters.Count(CounterType.Lore));
        var bears = (Permanent)game.Place(you, "Grizzly Bears");
        var skate = Assert.IsAssignableFrom<Permanent>(await game.EnterAsync(you, "Deepglow Skate"));
        game.Script(you).OtherTargets = request => request.LegalCandidates.Contains(saga) ? new object[] { saga } : new object[] { bears };

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, saga.Zone);
        Assert.Equal((4, 3), (bears.GetEffectivePower(), skate.GetEffectivePower()));
    }

    // CR 707.10c, 608.2b: "that creature" is the target of the spell or copy that resolves.
    [Fact]
    public async Task ACopyDoublesOnItsOwnTargetAndTheSpellFailsWithoutIts()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        game.SetTurn(you);
        var first = (Permanent)game.Place(you, "Grizzly Bears");
        var second = (Permanent)game.Place(you, "Hill Giant");
        Put(game, second, CounterType.PlusOnePlusOne, 2);
        var surge = game.Place(you, "Invigorating Surge", ZoneType.Hand);
        game.AddMana(you, "CCG");
        Assert.True(await game.CastAsync(you, surge, first));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        game.Script(you).QueueTargets([second]);
        using (game.Game.EnterScope())
        {
            await SpellCopier.PushCopyAsync(ResolutionContext.For(you, game.Script(you), game.Context(you), null),
                game.Services.Stack, spell);
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(you));
        }

        Assert.Equal((0, 6), (first.Counters.Count(CounterType.PlusOnePlusOne), second.Counters.Count(CounterType.PlusOnePlusOne)));
        game.Leave(first, ZoneType.Graveyard);
        var placed = game.Record<CounterAddedEvent>();
        await game.ResolveAsync();
        Assert.Empty(placed);
    }

    // CR 614.6, 614.11: a draw that is replaced is no draw, so it is not one of the two.
    [Fact]
    public async Task AReplacedDrawIsNotOneOfTheTwo()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        game.SetTurn(you);
        var bears = (Permanent)game.Place(you, "Grizzly Bears");
        Put(game, bears, CounterType.PlusOnePlusOne, 2);
        game.Place(you, "Chief Miles O'Brien");
        game.Script(you).OtherTargets = _ => new object[] { bears };
        var replaced = false;
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>((draw, _) => !replaced && draw.Player == you,
            (_, _) =>
            {
                replaced = true;
                return null;
            }));

        using (game.Game.EnterScope()) Fx.DrawCardsForTests(you, 2);
        await game.ResolveAsync();
        Assert.True(replaced);
        Assert.Equal(2, bears.Counters.Count(CounterType.PlusOnePlusOne));

        using (game.Game.EnterScope()) Fx.DrawCardsForTests(you, 1);
        await game.ResolveAsync();
        Assert.Equal(4, bears.Counters.Count(CounterType.PlusOnePlusOne));
    }

    public static TheoryData<bool, string> LeftAlone()
    {
        var rows = new TheoryData<bool, string>();
        foreach (var client in new[] { false, true })
            foreach (var board in new[] { "two keywords", "a burden of its own", "a bomb of an opponent" })
                rows.Add(client, board);
        return rows;
    }

    // A second counter of a keyword adds nothing (CR 122.1b), a burden costs as much life as it draws, and a fuse counter on
    // an opponent's permanent may be what that opponent wants.
    [Theory]
    [MemberData(nameof(LeftAlone))]
    public async Task ABotPaysForNoDoublingThatGivesItNothing(bool client, string board)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        game.SetTurn(you);
        ((Permanent)game.Place(you, "Vorel of the Hull Clade")).ClearSummoningSickness();
        if (board == "two keywords")
        {
            var bears = (Permanent)game.Place(you, "Grizzly Bears");
            Put(game, bears, CounterType.Flying, 1);
            Put(game, bears, CounterType.Trample, 1);
        }
        else if (board == "a burden of its own")
        {
            var ring = (Permanent)game.Place(you, "The One Ring");
            ring.Tap();
            Put(game, ring, CounterType.Burden, 6);
        }
        else Put(game, (Permanent)game.Place(game.Bob, "Sol Ring"), CounterType.Fuse, 3);
        IPlayerAgent bot = client ? new BotPlayerAgent(you, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1)) : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        game.AddMana(you, "GU");

        Assert.IsNotType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
    }

    private static async Task Vorel(TestGame game, Permanent target)
    {
        var vorel = (Permanent)game.Place(game.Alice, "Vorel of the Hull Clade");
        vorel.ClearSummoningSickness();
        game.AddMana(game.Alice, "GU");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(vorel.Abilities.OfType<IActivatedAbility>()), target));
        await game.ResolveAsync();
    }

    private static void Put(TestGame game, Permanent permanent, CounterType kind, int amount)
    {
        using var scope = game.Game.EnterScope();
        CountersService.Add(permanent, kind, amount);
    }
}
