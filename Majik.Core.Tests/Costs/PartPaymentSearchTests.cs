using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// #5985 step 2 — the one search for what pays part of a spell's total cost
/// (convoke CR 702.51a, delve CR 702.66a, improvise CR 702.126a): the cast is
/// offered exactly when some choice of objects, each paying for one mana,
/// leaves a rest the mana pays with those objects set aside (CR 601.2g-h), and
/// a bot gives the objects that search names. Real casts through
/// <see cref="TestGame"/>.
/// </summary>
[Trait("NotAGuard", "plays its own casts in real games")]
public sealed class PartPaymentSearchTests
{
    private static bool Offered(TestGame game, ICard spell) =>
        new OfferDryRun(game.Context(game.Alice), game.Services.Effects).WhyNotCast(spell, null, null) is null;

    private static Permanent Creature(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    /// <summary>The prompt, answered with what the bot's recommendation names.</summary>
    private sealed class Recommending(ScriptedAgent inner) : StubAgent, IPlayerAgent
    {
        public List<ChoiceRequest> Requests { get; } = [];

        public Task<IReadOnlyList<object>> ChooseAsync(GameContext ctx, ChoiceRequest req, CancellationToken ct = default)
        {
            Requests.Add(req);
            if (req.PaysPartOfTotal is not { } hint) return inner.ChooseAsync(ctx, req, ct);
            return Task.FromResult<IReadOnlyList<object>>(hint.Recommended.Take(Math.Max(0, req.Max)).Cast<object>().ToList());
        }

        public Task<PaymentAnswer> ChoosePaymentAsync(GameContext ctx, PaymentRequest request, CancellationToken ct = default) =>
            inner.ChoosePaymentAsync(ctx, request, ct);

        public Task<IReadOnlyList<object>> ChooseTargetsAsync(GameContext ctx, TargetRequest request, CancellationToken ct = default) =>
            inner.ChooseTargetsAsync(ctx, request, ct);
    }

    private static Recommending Bot(TestGame game, Player player)
    {
        var agent = new Recommending(game.Script(player));
        game.SetAgent(player, agent);
        return agent;
    }

    // ── Mana abilities that tap another creature (CR 601.2g-h) ──────────

    /// <summary>Stoke the Flames {2}{R}{R} with {C}{C} floating and a Springleaf
    /// Drum ("{T}, tap an untapped creature you control: add one mana of any
    /// color"). The Goblin convokes for {R}; the Drum, tapping the Bears,
    /// makes the other {R}. Whether it is offered must not depend on which
    /// creature entered the battlefield first.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Convoke_WithASpringleafDrum_IsOfferedWhicheverCreatureEnteredFirst(bool bearsFirst)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var stoke = game.Place(game.Alice, "Stoke the Flames", ZoneType.Hand);
        game.Place(game.Alice, "Springleaf Drum");
        if (bearsFirst)
        {
            Creature(game, game.Alice, "Grizzly Bears");
            Creature(game, game.Alice, "Raging Goblin");
        }
        else
        {
            Creature(game, game.Alice, "Raging Goblin");
            Creature(game, game.Alice, "Grizzly Bears");
        }
        game.AddMana(game.Alice, "{C}{C}");

        Offered(game, stoke).Should().BeTrue("the Goblin pays {R} by convoking and the Bears are the Drum's helper for the other {R}");
    }

    /// <summary>The same cast, played: the bot taps the Goblin to convoke and
    /// leaves the Bears for the Drum, in either order, and nothing is reversed.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Convoke_WithASpringleafDrum_TheBotConvokesTheGoblin_AndTheBearsHelpTheDrum(bool bearsFirst)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var stoke = game.Place(game.Alice, "Stoke the Flames", ZoneType.Hand);
        var drum = (Permanent)game.Place(game.Alice, "Springleaf Drum");
        Permanent bears, goblin;
        if (bearsFirst)
        {
            bears = Creature(game, game.Alice, "Grizzly Bears");
            goblin = Creature(game, game.Alice, "Raging Goblin");
        }
        else
        {
            goblin = Creature(game, game.Alice, "Raging Goblin");
            bears = Creature(game, game.Alice, "Grizzly Bears");
        }
        game.AddMana(game.Alice, "{C}{C}");
        var seen = Bot(game, game.Alice);

        (await game.CastAsync(game.Alice, stoke, game.Bob)).Should().BeTrue();

        seen.Requests.Single(r => r.PaysPartOfTotal != null).PaysPartOfTotal!.Recommended.Should().Equal(goblin);
        (goblin.IsTapped, bears.IsTapped, drum.IsTapped).Should().Be((true, true, true));
    }

    // ── The bot gives the objects that pay and no others ─────────────────

    /// <summary>Conclave Tribunal {3}{W} with {C}{C}{C} floating: only the white
    /// Lions can pay {W} by convoking; the Bears, placed first, would pay {1}
    /// the mana already pays. The recommendation is the Lions alone (CR 702.51a).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Convoke_TheBotTapsOnlyTheCreatureThatPaysWhatManaCannot(bool bearsFirst)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var tribunal = game.Place(game.Alice, "Conclave Tribunal", ZoneType.Hand);
        Permanent bears, lions;
        if (bearsFirst)
        {
            bears = Creature(game, game.Alice, "Grizzly Bears");
            lions = Creature(game, game.Alice, "Savannah Lions");
        }
        else
        {
            lions = Creature(game, game.Alice, "Savannah Lions");
            bears = Creature(game, game.Alice, "Grizzly Bears");
        }
        var wurm = Creature(game, game.Bob, "Craw Wurm");
        game.AddMana(game.Alice, "{C}{C}{C}");
        var seen = Bot(game, game.Alice);

        (await game.CastAsync(game.Alice, tribunal, wurm)).Should().BeTrue();

        seen.Requests.Single(r => r.PaysPartOfTotal != null).PaysPartOfTotal!.Recommended.Should().Equal(lions);
        (lions.IsTapped, bears.IsTapped).Should().Be((true, false));
    }

    /// <summary>Two games from the same state recommend the same objects in the same
    /// order: the search is a pure function of the board (fork and replay, CR 601.2).</summary>
    [Fact]
    public void TheRecommendation_IsTheSameInTwoGamesFromTheSameBoard()
    {
        List<string> Recommend()
        {
            using var game = new TestGame();
            game.SetTurn(game.Alice);
            var card = game.Place(game.Alice, "Stoke the Flames", ZoneType.Hand);
            foreach (var name in new[] { "Raging Goblin", "Grizzly Bears", "Raging Goblin", "Court Homunculus", "Springleaf Drum", "Llanowar Elves" })
                game.Place(game.Alice, name);
            game.AddMana(game.Alice, "{C}{C}");
            var total = TotalCost.ForCast(card, game.Alice, game.Players);
            var search = TotalCostPayments.SearchFor(card, game.Alice, total.Mana, total, total.Spend, [],
                TotalCostPayments.KindsOn(card), null, new ManaAvailability(PaymentContext.For(game.Alice)));
            return search.Recommend()!.Select(c => c.Name).ToList();
        }

        var first = Recommend();
        first.Should().NotBeEmpty();
        Recommend().Should().Equal(first);
    }
}
