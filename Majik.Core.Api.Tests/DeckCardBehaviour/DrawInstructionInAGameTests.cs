using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "Guard")]
public sealed class DrawInstructionInAGameTests
{
    private const string Spirit = "Spirit of the Labyrinth";
    private const string Narset = "Narset, Parter of Veils";

    [Fact]
    public async Task ConcentrateWithOneCardReachesTheReplacementOnTheThirdAttempt()
    {
        using var game = NewGame(1);
        var top = game.Alice.Zones.Library.CardsView.Single();
        var drawn = game.Record<CardDrawnEvent>();
        var observe = new DrawObserver();
        game.Services.Replacements.Register(observe);
        var replaced = false;
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (_, _) => observe.Attempts == 3,
            (intent, _) =>
            {
                intent.Player.TriedToDrawFromEmptyLibrary.Should().BeTrue();
                intent.Player.HasLost.Should().BeFalse("state-based actions wait until resolution finishes (CR 704.4)");
                replaced = true;
                return null;
            }, oneShot: true));

        await CastAndResolve(game, game.Alice, "Concentrate");

        observe.Attempts.Should().Be(3);
        replaced.Should().BeTrue("even a draw on an empty library can be replaced (CR 121.6a)");
        drawn.Select(e => (e.Player, e.Card)).Should().Equal((game.Alice, top));
        game.Alice.CardsDrawnThisTurn.Should().Be(1);
        game.Alice.HasLost.Should().BeTrue("the earlier failed draw still causes a loss (CR 704.5b)");
        game.Bob.HasLost.Should().BeFalse();
        game.Carol.HasLost.Should().BeFalse();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(100)]
    public async Task BothDrawPathsSettleQuantityOnceThenEvaluateAndPublishInOrder(int count)
    {
        foreach (var synchronous in new[] { false, true })
        foreach (var stocked in new[] { false, true })
        {
            using var game = NewGame(stocked ? count + 1 : 0);
            var top = game.Alice.Zones.Library.CardsView.ToArray();
            var timeline = new List<string>();
            var drawn = game.Record<CardDrawnEvent>();
            game.Services.Replacements.Register(new LambdaReplacement<DrawCountIntent>(
                (_, _) => true, (intent, _) =>
                {
                    timeline.Add("quantity");
                    return intent with { Count = intent.Count + 1 };
                }));
            game.Services.Replacements.Register(new DrawObserver(() => timeline.Add("attempt")));
            game.Services.EventBus.Subscribe<CardDrawnEvent>(_ => timeline.Add("draw"));

            await ResolveDraw(game, count, synchronous);

            var perAttempt = stocked ? new[] { "attempt", "draw" } : ["attempt"];
            timeline.Should().Equal(new[] { "quantity" }.Concat(Enumerable.Repeat(perAttempt, count + 1).SelectMany(x => x)));
            drawn.Select(e => e.Card).Should().Equal(top);
            game.Alice.CardsDrawnThisTurn.Should().Be(top.Length);
            game.Alice.HasLost.Should().Be(!stocked, "drawing the last card is safe (CR 121.4)");
        }
    }

    [Fact]
    public async Task AnUnobservedEmptyTailIsCoalescedEvenForTheLargestCount()
    {
        using var game = NewGame(0);
        game.Services.Replacements.Registered<DrawCardIntent>().Should().BeEmpty();
        var drawn = game.Record<CardDrawnEvent>();

        await ResolveDraw(game, int.MaxValue, synchronous: false);

        drawn.Should().BeEmpty();
        game.Alice.HasLost.Should().BeTrue();
    }

    [Fact]
    public async Task ADrawBeforeSpiritEnteredStillCountsAndForbiddenDrawsDoNotOfferDredge()
    {
        using var game = NewGame(7);
        var drawn = game.Record<CardDrawnEvent>();
        var log = new DecisionLog();
        log.Attach(game.Game);
        await CastAndResolve(game, game.Alice, "Reach Through Mists");
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        var source = await Cast(game, game.Alice, Spirit);
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        HasLimit(game).Should().BeTrue();
        game.Script(game.Alice).QueueYesNo(true);

        await CastAndResolve(game, game.Alice, "Divination");

        drawn.Should().ContainSingle();
        game.Alice.CardsDrawnThisTurn.Should().Be(1);
        log.Entries.Should().NotContain(e => e.Decision is YesNo && e.Decision.Context.SourceName == imp.Name);
        imp.Zone.Should().Be(ZoneType.Graveyard);

        game.Services.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Exile, game.Alice);
        HasLimit(game).Should().BeFalse();
        await CastAndResolve(game, game.Alice, "Divination");
        imp.Zone.Should().Be(ZoneType.Hand);
        game.Alice.CardsDrawnThisTurn.Should().Be(2, "dredge replaced one draw while Spirit was gone");
        game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        HasLimit(game).Should().BeTrue();
        await CastAndResolve(game, game.Alice, "Reach Through Mists");

        drawn.Should().HaveCount(2, "re-entry does not reset the allowance");
        game.Alice.TriedToDrawFromEmptyLibrary.Should().BeFalse("a prohibited draw cannot deck its player");
        game.Alice.HasLost.Should().BeFalse();
    }

    [Fact]
    public async Task DredgingBeforeTheFirstActualDrawDoesNotUseTheAllowance()
    {
        using var game = NewGame(8);
        game.Place(game.Alice, Spirit);
        HasLimit(game).Should().BeTrue();
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        game.Enter(game.Bob, "Sheoldred, the Apocalypse");
        var top = game.Alice.Zones.Library.CardsView.ToArray();
        var draws = game.Record<CardDrawnEvent>();
        game.Script(game.Alice).QueueYesNo(true);

        await CastAndResolve(game, game.Alice, "Concentrate");

        game.Alice.Zones.Hand.CardsView.Should().Equal(imp, top[5]);
        game.Alice.Zones.Library.CardsView.Should().Equal(top.Skip(6));
        draws.Select(e => e.Card).Should().Equal(top[5]);
        game.Alice.CardsDrawnThisTurn.Should().Be(1);
        game.Alice.LifeTotal.Should().Be(18, "only the actual draw triggers Sheoldred");
    }

    [Fact]
    public async Task OpponentRestrictionFollowsControlInAThreeSeatGameAndResetsOnTheNextTurn()
    {
        using var game = NewGame(12);
        var source = game.Place(game.Alice, Narset);
        HasLimit(game).Should().BeTrue();
        await CastAndResolve(game, game.Alice, "Divination");
        await CastAndResolve(game, game.Bob, "Quick Study");
        await CastAndResolve(game, game.Carol, "Quick Study");
        game.Players.Select(p => p.CardsDrawnThisTurn).Should().Equal(2, 1, 1);

        source.ChangeController(game.Bob);
        await CastAndResolve(game, game.Alice, "Divination");
        await CastAndResolve(game, game.Bob, "Quick Study");
        await CastAndResolve(game, game.Carol, "Quick Study");
        game.Players.Select(p => p.CardsDrawnThisTurn).Should().Equal(2, 3, 1);

        await game.RunTurnAsync(game.Carol, 2);
        await CastAndResolve(game, game.Alice, "Quick Study");
        await CastAndResolve(game, game.Carol, "Quick Study");
        game.Players.Select(p => p.CardsDrawnThisTurn).Should().Equal(1, 0, 1);
        game.Carol.Zones.Library.Count.Should().Be(10, "the draw step had already used her fresh allowance");

        game.Services.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Graveyard, game.Bob);
        HasLimit(game).Should().BeFalse();
        await CastAndResolve(game, game.Carol, "Quick Study");
        game.Carol.CardsDrawnThisTurn.Should().Be(3);
    }

    [Fact]
    public async Task ADrawInTheForkUsesItsOwnHistoryAndItsOwnSourcesController()
    {
        using var live = NewGame(6);
        var source = live.Place(live.Alice, Narset);
        HasLimit(live).Should().BeTrue();
        await CastAndResolve(live, live.Bob, "Reach Through Mists");
        await CastAndResolve(live, live.Carol, "Reach Through Mists");
        await Cast(live, live.Bob, "Quick Study");
        await Cast(live, live.Carol, "Quick Study");
        var fork = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        var forkBob = fork.State.PlayerFor(live.Bob);
        var forkSource = (Permanent)fork.State.CardMap[source.InstanceId];
        forkBob.CardsDrawnThisTurn.Should().Be(1);
        var forkDrawn = new List<CardDrawnEvent>();
        fork.Bus.Subscribe<CardDrawnEvent>(forkDrawn.Add);

        forkSource.ChangeController(forkBob);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        forkDrawn.Select(e => e.Player).Should().Equal(forkBob, forkBob);
        forkBob.CardsDrawnThisTurn.Should().Be(3);
        fork.State.PlayerFor(live.Carol).CardsDrawnThisTurn.Should().Be(1, "Narset still restricts the other opponent in the fork");
        live.Bob.CardsDrawnThisTurn.Should().Be(1);
        live.Bob.Zones.Library.Count.Should().Be(11);
        source.Controller.Should().BeSameAs(live.Alice);
        live.Services.Stack.Count.Should().Be(2);
        var liveDrawn = live.Record<CardDrawnEvent>();
        await live.ResolveAsync();
        liveDrawn.Should().BeEmpty();
    }

    private static TestGame NewGame(int aliceCards) => new(alice: new(Deck: Islands(aliceCards)),
        bob: new(Deck: Islands(12)), carol: new(Deck: Islands(12)));

    private static string[] Islands(int count) => Enumerable.Repeat("Island", count).ToArray();

    private static bool HasLimit(TestGame game) =>
        game.Services.Replacements.Registered<DrawCardIntent>().Any(effect => effect.IsProhibition);

    private static async Task ResolveDraw(TestGame game, int count, bool synchronous)
    {
        var spell = game.Place(game.Alice, "Reach Through Mists", ZoneType.Hand);
        var effect = synchronous
            ? Fx.Inline("Draw", () => Fx.DrawCards(game.Alice, count))
            : Fx.Inline("Draw", async ctx => { await Fx.DrawCardsAsync(game.Alice, count, ctx); });
        game.PushSpell(game.Alice, spell, effect);
        await game.ResolveAsync();
    }

    private static async Task CastAndResolve(TestGame game, Player player, string name)
    {
        await Cast(game, player, name);
        await game.ResolveAsync();
    }

    private static async Task<Card> Cast(TestGame game, Player player, string name)
    {
        var card = game.Place(player, name, ZoneType.Hand);
        game.AddMana(player, SpellLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost));
        (await game.CastAsync(player, card)).Should().BeTrue(name);
        return card;
    }

    private sealed class DrawObserver(Action? onAttempt = null) : IReplacementEffect<DrawCardIntent>
    {
        public int Attempts { get; private set; }
        public bool OneShot => false;
        public object? Tag => null;

        public bool Applies(DrawCardIntent intent, IReadOnlyList<object> history)
        {
            Attempts++;
            onAttempt?.Invoke();
            return false;
        }

        public DrawCardIntent? Replace(DrawCardIntent intent, IReadOnlyList<object> history) =>
            throw new InvalidOperationException("This observer never replaces a draw.");
    }
}
