using FluentAssertions;
using Majik.Bot.Tests.FullGameGate;
using Majik.Bot.Tests.Invariants;
using Majik.Core.Api;
using Majik.Core.CardData;
using Majik.Core.Rules;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.BotPlay;

/// <summary>The decks of a cycle over the engine's own pool, built once.</summary>
public sealed class BotPlayPoolFixture
{
    public BotPlayPoolFixture()
    {
        Pool = DeckGenerator.PlayablePool(EmbeddedCardRepository.Shared);
        Decks = DeckGenerator.Generate(Pool, EmbeddedCardRepository.Shared, cycleSeed: 7);
    }

    public IReadOnlyList<CardEntity> Pool { get; }
    public BotPlayDecks Decks { get; }
}

[Collection(HandlerHookCollection.Name)]
[Trait("Category", "Guard")]
public sealed class BotPlayGeneratorTests(BotPlayPoolFixture cycle) : IClassFixture<BotPlayPoolFixture>
{
    private static readonly ICardRepository Cards = EmbeddedCardRepository.Shared;

    [Fact]
    public void EveryPlayableCard_IsInADeck()
    {
        cycle.Decks.Missing.Should().BeEmpty();
        var refused = cycle.Decks.Refused.Select(r => r[..r.IndexOf(": refused at", StringComparison.Ordinal)]).ToHashSet();
        var dealt = cycle.Decks.Dealt;
        cycle.Pool.Select(c => c.Name).Where(n => !dealt.Contains(n) && !refused.Contains(n)).Should().BeEmpty();
        dealt.Where(n => CardImplementation.RefusalOf(n) is not null).Should().BeEmpty("no deck holds an unproved card");
    }

    [Fact]
    public void EveryDeck_PassesTheDeckCheckAtItsSeats()
    {
        var problems = cycle.Decks.Commander.Select(d => (Deck: d, Seats: 4))
            .Concat(cycle.Decks.TwoPlayer.Select(d => (Deck: d, Seats: 2)))
            .SelectMany(x => DeckCheck.Problems(x.Deck.List, [], x.Deck.Format, Cards, x.Seats)
                .Select(p => $"{x.Deck.Name}: {p.Message}"));
        problems.Should().BeEmpty();
        cycle.Decks.Commander.Should().OnlyContain(d => d.List.Sum(e => e.Count) == 100 && d.List.Count(e => e.IsCommander) == 1);
        cycle.Decks.TwoPlayer.Should().OnlyContain(d => d.List.Sum(e => e.Count) == 60);
    }

    [Fact]
    public void ACardCommanderBans_IsInATwoPlayerDeckOnly()
    {
        var banned = cycle.Pool.Where(c => c.LegalityIn(GameFormat.Commander) == CardLegality.Banned
            && c.LegalityIn(GameFormat.Vintage) is CardLegality.Legal or CardLegality.Restricted).Select(c => c.Name).ToList();
        banned.Should().NotBeEmpty();
        cycle.Decks.Commander.SelectMany(d => d.List).Select(e => e.Name).Should().NotContain(banned);
        cycle.Decks.TwoPlayer.SelectMany(d => d.List).Select(e => e.Name).Should().Contain(banned);
    }

    [Fact]
    public void TheSamePoolAndSeed_GiveTheSameDecksAndGames()
    {
        var again = DeckGenerator.Generate(cycle.Pool.Reverse().ToList(), Cards, cycleSeed: 7);
        Text(again).Should().Equal(Text(cycle.Decks));
        BotPlayRunner.Schedule(again, 7, 2).Select(g => g.ToString())
            .Should().Equal(BotPlayRunner.Schedule(cycle.Decks, 7, 2).Select(g => g.ToString()));

        static IEnumerable<string> Text(BotPlayDecks decks) => decks.All
            .Select(d => $"{d.Name} {d.Format}: {string.Join(", ", d.List.Select(e => $"{e.Count} {e.Name}"))}");
    }

    [Fact]
    public void EveryDeckPlaysTheSameNumberOfGames_OrOneMoreToFillATable()
    {
        var games = BotPlayRunner.Schedule(cycle.Decks, 7, 3);
        games.Should().OnlyContain(g => g.Decks.Distinct().Count() == g.Decks.Count);
        var counts = games.SelectMany(g => g.Decks).GroupBy(d => d.Name).Select(g => g.Count()).ToList();
        counts.Should().HaveCount(cycle.Decks.All.Count()).And.OnlyContain(n => n >= 3 && n <= 6);
    }

    /// <summary>A pool of <paramref name="extra"/> beside enough mono-white cards for one deck.</summary>
    private static List<CardEntity> SmallPool(params string[] extra)
    {
        var white = DeckGenerator.PlayablePool(Cards)
            .Where(c => c.ColorIdentity == "[\"W\"]" && c.TypeLine.StartsWith("Creature", StringComparison.Ordinal)
                && c.LegalityIn(GameFormat.Commander) == CardLegality.Legal && !DeckValidator.CanBeCommander(c))
            .Take(80);
        return white.Concat(new[] { "Plains", "Thalia, Guardian of Thraben" }.Concat(extra).Select(n => Cards.GetByName(n)!)).ToList();
    }

    private static IReadOnlyList<DeckProblem> Admits(IReadOnlyList<DeckListEntry> list, GameFormat format, int seats) => [];

    [Fact]
    public void ACardAddedToThePool_IsDealt() =>
        DeckGenerator.Generate(SmallPool("Serra Angel"), Cards, 1, Admits).Dealt.Should().Contain("Serra Angel");

    [Fact]
    public void ACardNoLegendCovers_IsListedAndFailsTheRun()
    {
        var decks = DeckGenerator.Generate(SmallPool("Lightning Bolt"), Cards, 1, Admits);
        decks.Missing.Should().ContainSingle(m => m.StartsWith("Lightning Bolt:", StringComparison.Ordinal)
            && m.Contains("4 seats", StringComparison.Ordinal));
        var run = new BotPlayRun([], []);
        BotPlayReport.Verdict(decks, run, []).Should().Contain(p => p.Contains("Lightning Bolt", StringComparison.Ordinal));
    }

    [Fact]
    public void ACardRefusedAtFourSeatsOnly_IsListedAndDealtAtTwo()
    {
        var decks = DeckGenerator.Generate(SmallPool("Serra Angel"), Cards, 1, (list, _, seats) =>
            seats == 4 && list.Any(e => e.Name == "Serra Angel")
                ? [new DeckProblem(DeckProblemKind.NotPlayable, "Serra Angel", "no three-seat proof")]
                : []);
        decks.Refused.Should().ContainSingle().Which.Should().StartWith("Serra Angel: refused at 4 seats");
        decks.Commander.SelectMany(d => d.List).Should().NotContain(e => e.Name == "Serra Angel");
        decks.TwoPlayer.SelectMany(d => d.List).Should().Contain(e => e.Name == "Serra Angel");
        decks.Missing.Should().BeEmpty();
    }

    [Fact]
    public void ACardRefusedAtEverySeatCount_FailsTheRun()
    {
        var decks = DeckGenerator.Generate(SmallPool("Serra Angel"), Cards, 1, (list, _, _) =>
            list.Any(e => e.Name == "Serra Angel")
                ? [new DeckProblem(DeckProblemKind.NotPlayable, "Serra Angel", "refused")]
                : []);
        decks.Missing.Should().Contain(m => m.StartsWith("Serra Angel: refused at", StringComparison.Ordinal));
    }

    [Fact]
    public void ARunThatPlaysAlmostNothing_Fails() =>
        BotPlayReport.Verdict(cycle.Decks, new BotPlayRun([(Game(0, "Shock"), Result("x", "", null))], []), [])
            .Should().ContainSingle().Which.Should().Contain("cast or played");

    private static BotPlayGame Game(int index, params string[] cards) => new(index, GameFormat.Legacy,
        [
            new BotPlayDeck("T1", GameFormat.Legacy, cards.Select(c => new DeckListEntry(c, 1)).ToList()),
            new BotPlayDeck("T2", GameFormat.Legacy, [new DeckListEntry("Plains", 60)]),
        ], index);

    private static GateGameResult Result(string signature, string detail, string? lastSpell, int events = 10) =>
        new(new GateGame("T1", "T2", 0), new Dictionary<string, string> { [signature] = detail }, TimeSpan.Zero, 3)
        {
            Events = events,
            FirstSeen = new Dictionary<string, (int, string?)> { [signature] = (3, lastSpell) },
        };

    [Fact]
    public void OneFaultOverManyGamesAndCards_IsOneFinding()
    {
        string[] cards = ["Serra Angel", "Shock", "Opt", "Duress", "Cancel"];
        var played = Enumerable.Range(0, 20).Select(i => (Game(i, cards[i % 5]),
            Result("GameFault|InvalidOperationException|Majik.Core.A.B", "boom", cards[i % 5], events: 100 - i))).ToList();

        var finding = BotPlayReport.Findings(new BotPlayRun(played, []), new Dictionary<string, string>()).Should()
            .ContainSingle().Subject;

        finding.Games.Should().Be(20);
        finding.Cards.Select(c => c.Name).Should().BeEquivalentTo(cards);
        finding.Cases.Take(3).Should().Equal(19, 18, 17);
        finding.Cases.Should().Contain(finding.Cards.Select(c => c.Case));
    }

    [Theory]
    [InlineData("IllegalAnswer|T1-A|ChooseTargets|Target", "IllegalAnswer|ChooseTargets|Target")]
    [InlineData("ZoneIntegrity|Shock|Stack+*", "ZoneIntegrity|Stack+*")]
    public void AFindingsKey_NamesNoCardOrSeat(string signature, string key) =>
        BotPlayReport.Failures(Game(0, "Shock"), Result(signature, "", null)).Single().Key.Should().Be(key);

    [Fact]
    public void AnInvariantKey_NamesNoCard()
    {
        var result = Result("x", "", null) with
        {
            Violations = [new("601.2", "cast|Serra Angel", 3, "PreCombatMain", "nothing happened")],
        };
        BotPlayReport.Failures(Game(0, "Serra Angel"), result).Select(f => f.Key).Should().Contain("Invariant|601.2|cast|<card>");
    }

    /// <summary>A fault that needs a circumstance has its own key, so a known
    /// row for it hides no other case of the fault.</summary>
    [Fact]
    public void AKnownRow_HidesOnlyItsCircumstance()
    {
        var violation = new InvariantViolation("601.2", "cast|Serra Angel", 3, "PreCombatMain", "nothing happened");
        string Key(InvariantViolation v) => BotPlayReport.Failures(Game(0, "Serra Angel"),
            Result("x", "", null) with { Violations = [v] }).Select(f => f.Key).Single(k => k != "x");

        Key(violation with { Circumstance = OfferedIsExecutableInvariant.SacrificeForMana })
            .Should().Be($"{Key(violation)}|{OfferedIsExecutableInvariant.SacrificeForMana}");
    }

    [Fact]
    public void AKnownFinding_DoesNotFailTheRun_AndANewOneDoes()
    {
        var run = new BotPlayRun(
            [(Game(0, "Shock"), Result("GameFault|X|Y", "boom", "Shock") with { Played = cycle.Decks.Dealt })], []);
        var known = new Dictionary<string, string> { ["GameFault|X|Y"] = "https://example.test/1" };
        ExceptionList.Texts(BotPlayReport.KnownFile).Values.Should()
            .OnlyContain(item => item.StartsWith("https://github.com/users/", StringComparison.Ordinal), "a known class names its item");

        BotPlayReport.Verdict(cycle.Decks, run, BotPlayReport.Findings(run, known)).Should().BeEmpty();
        BotPlayReport.Verdict(cycle.Decks, run, BotPlayReport.Findings(run, new Dictionary<string, string>()))
            .Should().ContainSingle().Which.Should().Contain("GameFault|X|Y");
    }

    [Theory]
    [InlineData(99, true)]
    [InlineData(100, false)]
    public void TheGrowthAllowanceIsOnePercentOfPlayedGames(int played, bool fails)
    {
        var result = Result("x", "", null) with
        {
            Signatures = new Dictionary<string, string>(), Played = cycle.Decks.Dealt,
        };
        var grown = result with { Growth = new BoardGrowth("Replicator", 12, 300, 2_001) };
        var run = new BotPlayRun(Enumerable.Range(0, played)
            .Select(i => (Game(i, "Shock"), i == 0 ? grown : result)).ToArray(), []);
        var known = new Dictionary<string, string>();
        var findings = BotPlayReport.Findings(run, known);

        Assert.Empty(findings);
        Assert.Equal(fails, BotPlayReport.Verdict(cycle.Decks, run, findings).Count != 0);
        Assert.Contains("`Grown|Replicator` at turn 12, event 300",
            BotPlayReport.Markdown(cycle.Decks, run, findings, known, []));
    }

    [Fact]
    public async Task ARunOutOfTime_FailsAndNamesTheDecksNotPlayed()
    {
        var games = Enumerable.Range(0, 3).Select(i => Game(i, "Shock")).ToList();
        var started = 0;

        var run = await BotPlayRunner.RunAsync(games, parallel: 1, () => started >= 1, game =>
        {
            started++;
            return Task.FromResult(Result("x", "", null) with
            {
                Signatures = new Dictionary<string, string>(), Played = cycle.Decks.Dealt,
            });
        });

        run.Played.Should().ContainSingle();
        run.NotPlayed.Select(g => g.Index).Should().Equal(1, 2);
        BotPlayReport.Verdict(cycle.Decks, run, []).Should().ContainSingle()
            .Which.Should().Contain("cycle incomplete: 2 games").And.Contain("T1, T2");
        BotPlayReport.Verdict(cycle.Decks, new BotPlayRun([], []), []).Should().Contain("no game was played");
    }

    [Fact]
    public async Task ACase_ReplaysTheSameGame()
    {
        using var faults = FullGameGateRunner.CaptureHandlerFaults();
        var game = BotPlayRunner.Schedule(cycle.Decks, 7, 1).First(g => g.Decks.Count == 2)
            with { MaxTurns = BotPlayRunner.ShortGameTurns };
        var first = await BotPlayRunner.PlayAsync(game, game.MaxTurns);
        var written = BotPlayReport.CaseOf(game, first, "abc").Serialize();

        var read = BotPlayCase.Read(written);
        read.MaxTurns.Should().Be(BotPlayRunner.ShortGameTurns);
        read.Game.MaxTurns.Should().Be(read.MaxTurns);
        var again = await BotPlayRunner.PlayAsync(read.Game, read.Game.MaxTurns);

        var replayed = BotPlayReport.CaseOf(read.Game, again, "abc");
        replayed.Signatures.Should().Equal(read.Signatures);
        (replayed.Turn, replayed.Events).Should().Be((read.Turn, read.Events));
        read.Events.Should().BePositive();
    }
}
