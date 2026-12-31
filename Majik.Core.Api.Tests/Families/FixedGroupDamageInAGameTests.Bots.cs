using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class FixedGroupDamageInAGameTests
{
    private static IPlayerAgent Bot(TestGame game, bool client) => client
        ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 173))
        : new HeuristicBotAgent();

    /// <summary>One activation at a time, but as many as the win needs: never when the bot would fall too, and
    /// never when its mana ends before.</summary>
    [Theory]
    [InlineData(false, 3, 10, 0, 7)]
    [InlineData(true, 3, 10, 0, 7)]
    [InlineData(false, 3, 3, 3, 3)]
    [InlineData(true, 3, 3, 3, 3)]
    [InlineData(false, 6, 10, 6, 10)]
    [InlineData(true, 6, 10, 6, 10)]
    public async Task ABotRepeatsTheSweepOnlyWhenAllOfItWins(bool client, int foe, int own, int foeAfter, int ownAfter)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Pestilence Demon");
        game.Place(game.Alice, "Llanowar Elves");
        for (var i = 0; i < 5; i++) game.Place(game.Alice, "Swamp");
        (game.Alice.LifeTotal, game.Bob.LifeTotal) = (own, foe);
        game.SetAgent(game.Alice, Bot(game, client));

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal((foeAfter, ownAfter), (game.Bob.LifeTotal, game.Alice.LifeTotal));
    }

    /// <summary>The other creatures die each upkeep: with nobody beside it the same creature is cast.</summary>
    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    public async Task ABotHoldsACreatureWhoseUpkeepTakesItsOwnSide(bool client, int others)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var giant = game.Place(game.Alice, "Cinder Giant", ZoneType.Hand);
        for (var i = 0; i < others; i++) game.Place(game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "RRRR");
        game.SetAgent(game.Alice, Bot(game, client));

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(others == 0 ? ZoneType.Battlefield : ZoneType.Hand, giant.Zone);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task ABotPaysForTheSweepOnlyWhenTheOthersLoseMore(bool client, bool theirs)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var oros = game.Place(game.Alice, "Oros, the Avenger");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Plains");
        var bears = game.Place(theirs ? game.Bob : game.Alice, "Grizzly Bears");
        game.SetAgent(game.Alice, Bot(game, client));

        using (game.Game.EnterScope())
            DamageFunnel.Deal(game.Carol, 6, oros, combat: true, events: game.Services.EventBus);
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(theirs ? ZoneType.Graveyard : ZoneType.Battlefield, bears.Zone);
    }

    /// <summary>CR 616.1, 800.4a: at the question who leaves takes along their own hit, or all of the damage when they
    /// control it. A sacrificed or dead source is no exception.</summary>
    [Theory]
    [InlineData("activation", "asked")]
    [InlineData("activation", "other")]
    [InlineData("activation", "controller")]
    [InlineData("sacrifice", "asked")]
    [InlineData("sacrifice", "other")]
    [InlineData("sacrifice", "controller")]
    [InlineData("death", "asked")]
    [InlineData("death", "other")]
    [InlineData("death", "controller")]
    public async Task ADepartureAtTheOrderQuestionLeavesEveryoneElseOneHit(string host, string who)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var (asked, other) = (game.Carol, game.Players[3]);
        var waiting = new OrderQuestion();
        game.SetAgent(asked, waiting);
        if (host == "death") game.Leave(game.Place(game.Alice, "Magma Phoenix"), ZoneType.Graveyard);
        else
        {
            var source = game.Place(game.Alice, host == "sacrifice" ? "Bloodfire Colossus" : "Pestilence Demon");
            game.AddMana(game.Alice, host == "sacrifice" ? "R" : "B");
            Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        }
        foreach (var (tag, change) in new (string, Func<int, int>)[] { ("add", n => n + 1), ("double", n => n * 2) })
            game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
                (hit, _) => hit.TargetPlayer == asked, (hit, _) => hit with { Amount = change(hit.Amount) }, tag: tag));
        var hits = game.Record<DamageDealtEvent>();

        var resolution = game.ResolveAsync();
        Assert.Same(waiting.Asked.Task, await Task.WhenAny(waiting.Asked.Task, resolution).WaitAsync(HangGuard.Bound));
        Assert.Empty(hits);
        var leaver = who == "asked" ? asked : who == "other" ? other : game.Alice;
        var departure = game.Game.ConcedeWhenNextChecked(leaver);
        waiting.Answer.TrySetResult(0);
        await resolution.WaitAsync(HangGuard.Bound);
        await departure.WaitAsync(HangGuard.Bound);

        var players = game.Players.Where(seat => who != "controller" && seat != leaver);
        Assert.Equal(players.Select(seat => seat.Name).Order(),
            hits.Where(hit => hit.TargetPlayer is not null).Select(hit => hit.TargetPlayer!.Name).Order());
        Assert.Null(game.Services.Replacements.PreparingDamage);
    }

    private sealed class OrderQuestion : StubAgent, IPlayerAgent
    {
        internal TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<int> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<int> ChooseReplacementOrderAsync(GameContext ctx, IReadOnlyList<string> options, CancellationToken ct)
        {
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }
}
