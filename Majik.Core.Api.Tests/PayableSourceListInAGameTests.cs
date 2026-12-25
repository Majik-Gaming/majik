using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 601.2g-h, 107.4f — a payment the floating mana partly or wholly pays,
/// beside a filter and several Treasures, in real games: the prompt's list is
/// built within a bound in states (#5435), and what is paid is unchanged.
/// </summary>
public sealed class PayableSourceListInAGameTests(ITestOutputHelper output)
{
    private sealed record Board(TestGame Game, List<Permanent> Forests, Permanent Signet, List<Permanent> Treasures)
    {
        public Player Alice => Game.Alice;
        public int Untapped => Forests.Concat(Treasures).Append(Signet).Count(p => !p.IsTapped && p.Zone == ZoneType.Battlefield);
    }

    private static Board Arrange(int treasures, string floating)
    {
        var game = new TestGame();
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        var forests = Enumerable.Range(0, 8).Select(_ => (Permanent)game.Place(game.Alice, "Forest")).ToList();
        var signet = (Permanent)game.Place(game.Alice, "Gruul Signet");
        var made = Enumerable.Range(0, treasures)
            .Select(_ => (Permanent)TokenFactory.CreateTreasure(game.Alice, game.Services.Zones)).ToList();
        game.AddMana(game.Alice, floating);
        return new(game, forests, signet, made);
    }

    private (ManaPaymentOptions Options, long States) Opened(PaymentRequest request)
    {
        ManaPaymentResolver.ResetSearchStates();
        var options = request.Options;
        var states = ManaPaymentResolver.SearchStatesTotal;
        output.WriteLine($"{request.Mana.ToBraceString()}: {states} states, "
            + $"listed [{string.Join(", ", options.Sources.Select(s => s.Source.Name))}]");
        return (options, states);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GutShot_WithFloatingMana_OpensAtOnce_AndPaysWithManaOrLife(bool life)
    {
        var board = Arrange(treasures: 5, "RGG");
        using var game = board.Game;
        var shot = game.Place(board.Alice, "Gut Shot", ZoneType.Hand);
        (ManaPaymentOptions Options, long States) opened = (null!, long.MaxValue);
        game.Script(board.Alice).QueueMana(request =>
        {
            opened = Opened(request);
            return request.AnswerFrom([], life ? [ManaColor.Red] : []);
        });

        (await game.CastAsync(board.Alice, shot, game.Bob)).Should().BeTrue();

        opened.States.Should().BeLessThan(1_000);
        opened.Options.Sources.Should().BeEmpty("the floating mana pays {R}, and no source helps");
        board.Alice.LifeTotal.Should().Be(life ? 18 : 20, "CR 107.4f, 601.2h");
        board.Alice.ManaPool.Counts.Total.Should().Be(life ? 3 : 2);
        board.Untapped.Should().Be(14, "nothing was tapped or sacrificed");
    }

    [Fact]
    public async Task ASpellPartlyPaidByFloatingMana_IsPaidByTheListedSources_OrBackedOutOfCleanly()
    {
        var board = Arrange(treasures: 5, "C");
        using var game = board.Game;
        var divination = game.Place(board.Alice, "Divination", ZoneType.Hand);
        (ManaPaymentOptions Options, long States) opened = (null!, long.MaxValue);
        game.Script(board.Alice).QueueMana(request =>
        {
            opened = Opened(request);
            return PaymentAnswer.Cancelled;
        });

        await game.Invoking(g => g.CastAsync(board.Alice, divination)).Should().ThrowAsync<CastCancelledException>();

        opened.States.Should().BeLessThan(1_000);
        opened.Options.Sources.Select(s => s.Source).Should().Contain([board.Forests[0], board.Treasures[0]]);
        divination.Zone.Should().Be(ZoneType.Hand, "CR 734.1");
        board.Alice.ManaPool.Counts.Total.Should().Be(1, "the floating mana is still floating");
        board.Untapped.Should().Be(14);

        game.Script(board.Alice).QueueMana(request => request.AnswerFrom([board.Forests[0], board.Treasures[0]]));
        (await game.CastAsync(board.Alice, divination)).Should().BeTrue();

        board.Forests[0].IsTapped.Should().BeTrue();
        board.Treasures[0].Zone.Should().NotBe(ZoneType.Battlefield);
        board.Alice.ManaPool.Counts.Total.Should().Be(0);
    }

    // CR 613.1f: each Treasure makes one mana or, by the Dragon's grant, two.
    // The filter a Treasure can feed is listed, and naming the two pays.
    [Fact]
    public async Task WithTreasuresThatMakeOneOrTwoMana_TheFilterTheyFeedIsListedAndPays()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        var treasures = Enumerable.Range(0, 5)
            .Select(_ => (Permanent)TokenFactory.CreateTreasure(game.Alice, game.Services.Zones)).ToList();
        game.Place(game.Alice, "Goldspan Dragon");
        foreach (var name in new[] { "Dimir Signet", "Island", "Temple of the False God" }) game.Place(game.Alice, name);
        var thicket = (Permanent)game.Place(game.Alice, "Fire-Lit Thicket");
        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        (ManaPaymentOptions Options, long States) opened = (null!, long.MaxValue);
        game.Script(game.Alice).QueueMana(request =>
        {
            opened = Opened(request);
            return request.AnswerFrom([treasures[0], thicket]);
        });

        (await game.CastAsync(game.Alice, shock, game.Bob)).Should().BeTrue();

        opened.States.Should().BeLessThan(1_000);
        opened.Options.Sources.Select(s => s.Source).Should().BeEquivalentTo<ICard>([.. treasures, thicket]);
        treasures[0].Zone.Should().NotBe(ZoneType.Battlefield);
        thicket.IsTapped.Should().BeTrue();
        treasures.Skip(1).Should().OnlyContain(t => t.Zone == ZoneType.Battlefield);
    }

    // A program that will not pay backs out without the list being built.
    [Fact]
    public async Task AProgramsEmptyAnswer_GivesThePromptsReason_WithoutItsList()
    {
        var board = Arrange(treasures: 3, "U");
        using var game = board.Game;
        // {3}{U}{U} with {U} floating: only a Treasure makes the other {U}.
        var tidings = game.Place(board.Alice, "Tidings", ZoneType.Hand);
        long states = long.MaxValue;
        string? refused = null, listedReason = null;
        game.Script(board.Alice).QueueMana(request =>
        {
            ManaPaymentResolver.ResetSearchStates();
            var answer = request.OrBackOut(PaymentAnswer.Proposed);
            states = ManaPaymentResolver.SearchStatesTotal;
            output.WriteLine($"OrBackOut: {states} states, cancelled {answer.IsCancelled}");
            refused = request.Check(PaymentAnswer.Proposed)?.Text;
            listedReason = request.Options.AutoPayUnavailable?.Text;
            return answer;
        });

        await game.Invoking(g => g.CastAsync(board.Alice, tidings)).Should().ThrowAsync<CastCancelledException>();

        states.Should().BeLessThan(1_000);
        refused.Should().NotBeNull().And.Be(listedReason);
    }
}
