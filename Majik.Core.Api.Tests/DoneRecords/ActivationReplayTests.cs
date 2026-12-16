using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>#6317 — the replay of named games finds each activated line's installation, and nothing else counts
/// as evidence (CR 113.2c, 602, 608.2). <see cref="ActivationReplayGames"/> are the games that must not.</summary>
[Trait("Category", "Guard")]
public sealed class ActivationReplayTests
{
    private const string Bomb = "Ratchet Bomb";

    private static readonly ActivationSite First = new(0, 0);
    private static readonly ActivationSite Second = new(0, 1);

    [Fact]
    public void EachLineOfATwoActivationFactoryTakesItsOwnAbility()
    {
        var (matched, problems) = Match(new ActivationReplay(), Bomb);

        problems.Should().BeEmpty();
        matched.Should().BeEquivalentTo(new Dictionary<int, ActivationSite> { [1] = First, [2] = Second });
    }

    [Theory]
    [InlineData(Bomb, "RatchetBomb_Tap_PutsAChargeCounterOnIt", 1, 0)]
    [InlineData(Bomb, "RatchetBomb_TapAndSacrifice_DestroysEachNonlandPermanentWithManaValueEqualToItsCounters_OnlyThose", 2, 0)]
    [InlineData("Relic of Progenitus", "Relic_Tap_TargetPlayerExilesACardFromTheirGraveyard", 1, 1)]
    public void TheReplaySeesThePaymentTheTargetsAndTheResolution(string card, string game, int costs, int targets)
    {
        var claim = DeckValidation.DeckValidation.Attributed()
            .Single(c => c.Item1.Card == card && c.Claim.Test.EndsWith("." + game, StringComparison.Ordinal)).Claim;
        var watch = new ActivationWatch();

        Play(claim, watch).Should().BeNull();

        var use = watch.Uses.Single(u => u.Key.Card == card).Value;
        (use.CostsPaid, use.TargetsChosen, use.Resolved).Should().Be((costs, targets, true));
    }

    [Fact]
    public void SuppressingOneAbilityLosesItsOutcomeAndLeavesTheOtherAvailable()
    {
        var first = Claim(Bomb, "RatchetBomb_Tap_PutsAChargeCounterOnIt");
        var second = Claim(Bomb, "RatchetBomb_AtZeroCounters_DestroysTheManaValueZeroNonlandPermanents_ButNoLand");
        var suppressed = new ActivationWatch((Bomb, First));

        Play(first, suppressed).Should().BeAssignableTo<Xunit.Sdk.XunitException>();
        suppressed.Suppressed.Should().BeTrue();
        var other = new ActivationWatch((Bomb, First));
        Play(second, other).Should().BeNull();
        other.Uses.Should().ContainKey((Bomb, Second));
    }

    [Fact]
    public void AnotherSuccessfulEffectInItsPlaceIsNotTheLine()
    {
        var replay = new ActivationReplay((card, site) => card == Bomb && site == First
            ? [new Effect("a +1/+1 counter instead", context =>
            {
                context.Source!.Counters.Add(CounterType.PlusOnePlusOne, 1);
                return ValueTask.CompletedTask;
            })]
            : null);

        var (matched, problems) = Match(replay, Bomb);

        problems.Should().ContainSingle().Which.Should().StartWith($"{Bomb} line 1 [");
        matched.Should().BeEquivalentTo(new Dictionary<int, ActivationSite> { [2] = Second });
    }

    [Theory]
    [InlineData(nameof(ActivationReplayGames.ActivatesAndAssertsOnlyTheCost), "does not fail an assertion without it")]
    [InlineData(nameof(ActivationReplayGames.CrashesWithoutTheEffect), "does not fail an assertion without it")]
    [InlineData(nameof(ActivationReplayGames.OnlyTeardownFails), "does not fail an assertion without it")]
    [InlineData(nameof(ActivationReplayGames.HandBuiltNamesake), "resolves none of them")]
    [InlineData(nameof(ActivationReplayGames.PlaysNoActivation), "resolves none of them")]
    [InlineData(nameof(ActivationReplayGames.HasNoFactAttribute), "is not a real game")]
    public void AGameThatDoesNotDependOnTheAbilityIsNoEvidence(string game, string why)
    {
        var (matched, problems) = Match(Fixture(game), Bomb, lines: 1, game);

        matched.Should().BeEmpty();
        problems.Should().ContainSingle().Which.Should().Contain(why);
    }

    [Theory]
    [InlineData(nameof(ActivationReplayGames.TapsAtAThreeSeatTable))]
    [InlineData(nameof(ActivationReplayGames.TapsBesideASecondGame))]
    public void ThreeSeatsAndASecondGameInTheFlowAreStillEvidence(string game)
    {
        var (matched, problems) = Match(Fixture(game), Bomb, lines: 1, game);

        problems.Should().BeEmpty();
        matched.Should().Equal(new Dictionary<int, ActivationSite> { [1] = First });
    }

    [Fact]
    public void TwoAbilitiesOneGameNeedsAreAmbiguousUntilAnotherLineTakesOne()
    {
        var game = nameof(ActivationReplayGames.NeedsBothAbilities);

        var (matched, problems) = Match(Fixture(game), Bomb, lines: 1, game);

        matched.Should().BeEmpty();
        problems.Should().ContainSingle().Which.Should().Contain("cannot tell 2 installed abilities apart");
    }

    [Fact]
    public void AnAbilityATypedLineUsedIsNotOfferedAgain()
    {
        var (matched, problems) = Match(new ActivationReplay(), Bomb, taken: First);

        matched.Should().Equal(new Dictionary<int, ActivationSite> { [2] = Second });
        problems.Should().ContainSingle().Which.Should().StartWith($"{Bomb} line 1 [");
    }

    [Fact]
    public void CyclingALandscapeCannotProveItsSearchAbility()
    {
        const string card = "Bountiful Landscape";
        var game = nameof(ActivationReplayGames.CyclesFromHand);
        var (matched, problems) = Match(Fixture(game, card, 2), card, lines: 2, game, firstLine: 2);

        matched.Should().BeEmpty();
        problems.Should().ContainSingle().Which.Should().Contain("resolves none of them");
    }

    [Fact]
    public void AnUncheckedSiblingCannotLendAnUnmarkedAbilityToANamedGame()
    {
        // Pretend only line 1 is replayed, with a game that actually proves line 2.
        var game = nameof(ActivationReplayGames.NeedsOnlyTheSecondAbility);
        var (matched, problems) = Match(Fixture(game), Bomb, lines: 1, game, uncheckedFaces: new HashSet<int> { 0 });

        matched.Should().BeEmpty();
        problems.Should().ContainSingle().Which.Should().Contain("unchecked activation");
    }

    [Fact]
    public async Task AStackCopyIsNeitherSuppressedNorEvidenceOfAPaidResolution()
    {
        using var game = new TestGame();
        var watch = new ActivationWatch((Bomb, First));
        using var audit = ConstructionAudit.Begin(watch.BuiltForGame);
        watch.Attach(game.Game);
        var bomb = game.Place(game.Alice, Bomb);
        Assert.True(await game.ActivateAsync(game.Alice, bomb.Abilities.OfType<ActivatedAbility>().First()));
        var original = Assert.IsAssignableFrom<ActivatedAbility>(game.Services.Stack.Top);
        var copy = original.CopyOnStack(game.Alice);

        watch.Resolving(copy).Should().BeNull();
        watch.Resolved(copy);
        watch.Suppressed.Should().BeFalse();
        watch.Uses[(Bomb, First)].Resolved.Should().BeFalse();
        await game.ResolveAsync();
        watch.Suppressed.Should().BeTrue();
    }

    [Fact]
    public void AnOrdinaryRunAndACopyOfAWatchedGameHaveNoProbe()
    {
        using var game = new TestGame();
        game.Game.ProofObservers.Should().BeNull();

        new ActivationWatch().Attach(game.Game);
        var copy = SandboxGame.From(game.Game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true });

        copy.Game.ProofObservers.Should().BeNull();
    }

    private static LineProofClaim Claim(string card, string game) => DeckValidation.DeckValidation.Attributed()
        .Single(c => c.Item1.Card == card && c.Claim.Test.EndsWith("." + game, StringComparison.Ordinal)).Claim;

    private static Exception? Play(LineProofClaim claim, ActivationWatch watch) => ProofCases.Run(claim.Method!,
        ProofCases.Of(claim.Method!, claim.Case, claim.Test)[0], watch.Attach, claim.Test, watch.BuiltForGame);

    private static ActivationReplay Fixture(string game, string card = Bomb, int number = 1)
    {
        var method = typeof(ActivationReplayGames).GetMethod(game)!;
        var claim = new LineProofClaim($"{nameof(ActivationReplayGames)}.{game}", [], Method: method);
        return new ActivationReplay(claims: new[] { claim }.ToLookup(_ => (card, number)));
    }

    private static (IReadOnlyDictionary<int, ActivationSite> Matched, IReadOnlyList<string> Problems) Match(
        ActivationReplay replay, string card, int lines = int.MaxValue, string? fixture = null, ActivationSite? taken = null,
        IReadOnlySet<int>? uncheckedFaces = null, int firstLine = 1)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(card)!;
        var paragraphs = PrintedLines.Of(row).Where(line => line.Number >= firstLine && line.Number <= lines).Select(line =>
            new ReplayLine(line.Number, line.RecordText, 0, new FaceParagraph(line.Number, line.Text),
                fixture is null ? CardRecords.All[card].Lines[line.Number].ProvedBy
                    : [$"{nameof(ActivationReplayGames)}.{fixture}"])).ToArray();
        IReadOnlyDictionary<ActivationSite, FaceParagraph?> sites = null!;
        NamedDeckBuild.Visit([row], (_, _, built, _) => sites = ActivationReplay.Sites(Assert.IsAssignableFrom<Card>(built))
            .ToDictionary(site => site.Site, site => site.Paragraph));
        return replay.Match(card, paragraphs, sites, taken is { } used ? [used] : new HashSet<ActivationSite>(), uncheckedFaces);
    }
}

/// <summary>Games <see cref="ActivationReplayTests"/> replays: each passes on its own, and only some of them show
/// what the ability they activate does.</summary>
public sealed class ActivationReplayGames
{
    private static TestGame Table(int seats = 2) => new(carol: seats > 2 ? new TestSeat() : null);

    private static async Task<Permanent> Tap(TestGame game, int ability = 0)
    {
        var bomb = (Permanent)game.Place(game.Alice, "Ratchet Bomb");
        (await game.ActivateAsync(game.Alice, bomb.Abilities.OfType<ActivatedAbility>().ElementAt(ability))).Should().BeTrue();
        await game.ResolveAsync();
        return bomb;
    }

    private static async Task<(TestGame Game, Permanent Plating, Permanent Bears)> Plated(string mana,
        Func<ActivatedAbility, bool> which)
    {
        var game = Table();
        var plating = (Permanent)game.Place(game.Alice, "Cranial Plating");
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, mana);
        (await game.ActivateAsync(game.Alice, plating.Abilities.OfType<ActivatedAbility>().Single(which), bears))
            .Should().BeTrue();
        await game.ResolveAsync();
        return (game, plating, bears);
    }

    [Fact]
    public async Task EquipsCranialPlating()
    {
        var (game, plating, bears) = await Plated("C", a => a is EquipActivatedAbility);
        using (game) plating.AttachedTo.Should().BeSameAs(bears);
    }

    [Fact]
    public async Task AttachesCranialPlating()
    {
        var (game, plating, bears) = await Plated("BB", a => a is not EquipActivatedAbility);
        using (game) plating.AttachedTo.Should().BeSameAs(bears);
    }

    [Fact]
    public async Task NeedsTheCounterAsItEntersAndAsItDies()
    {
        using var game = Table();
        var (merchant, bears) = await MerchantEnters(game);
        await MerchantDies(game, merchant, bears);
        bears.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
    }

    // Both events happen and only the first is asserted.
    [Fact]
    public async Task NeedsTheCounterOnlyAsItEnters()
    {
        using var game = Table();
        var (merchant, bears) = await MerchantEnters(game);
        await MerchantDies(game, merchant, bears);
    }

    private static async Task MerchantDies(TestGame game, Card merchant, Permanent bears)
    {
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        game.Script(game.Alice).QueueTargets([merchant]);
        game.Script(game.Alice).QueueTargets([bears]);
        (await game.CastAsync(game.Alice, bolt)).Should().BeTrue();
        await game.ResolveAsync();
        merchant.Zone.Should().Be(ZoneType.Graveyard);
    }

    private static async Task<(Card Merchant, Permanent Bears)> MerchantEnters(TestGame game)
    {
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var merchant = game.Place(game.Alice, "Reputable Merchant", ZoneType.Hand);
        game.AddMana(game.Alice, "WBG");
        game.Script(game.Alice).QueueTargets([bears]);
        (await game.CastAsync(game.Alice, merchant)).Should().BeTrue();
        await game.ResolveAsync();
        bears.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        return (merchant, bears);
    }

    [Fact]
    public async Task ActivatesAndAssertsOnlyTheCost()
    {
        using var game = Table();
        (await Tap(game)).IsTapped.Should().BeTrue();
    }

    [Fact]
    public async Task CrashesWithoutTheEffect()
    {
        using var game = Table();
        var bomb = await Tap(game);
        new[] { bomb }.Single(b => b.Counters.Count(CounterType.Charge) == 1).Should().BeSameAs(bomb);
    }

    [Fact]
    public async Task OnlyTeardownFails()
    {
        using var game = Table();
        if ((await Tap(game)).Counters.Count(CounterType.Charge) == 0)
            EngineDiagnostics.Report(new InvalidOperationException(), "fixture for the after-test hook");
    }

    [Fact]
    public async Task CyclesFromHand()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest"]));
        var land = game.Place(game.Alice, "Bountiful Landscape", ZoneType.Hand);
        game.AddMana(game.Alice, "GUR");
        var cycling = land.Abilities.OfType<ActivatedAbility>().Single(a => a.KeywordName == "Cycling");
        (await game.ActivateAsync(game.Alice, cycling)).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle(c => c.Name == "Forest");
    }

    [Fact]
    public async Task NeedsOnlyTheSecondAbility()
    {
        using var game = Table();
        var target = game.Place(game.Bob, "Ornithopter");
        await Tap(game, ability: 1);
        target.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task HandBuiltNamesake()
    {
        using var game = Table();
        var fake = game.Place(game.Alice, new Artifact("Ratchet Bomb", "{2}"));
        var ability = new ActivatedAbility(fake, game.Alice, effects: [new Effect("counter", _ =>
        {
            fake.Counters.Add(CounterType.Charge, 1);
            return ValueTask.CompletedTask;
        })]);
        fake.AddAbility(ability);
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        await game.ResolveAsync();
        fake.Counters.Count(CounterType.Charge).Should().Be(1);
    }

    [Fact]
    public void PlaysNoActivation()
    {
        using var game = Table();
        game.Place(game.Alice, "Ratchet Bomb").Zone.Should().Be(ZoneType.Battlefield);
    }

#pragma warning disable xUnit1013 // No attribute is the point: nothing runs it, so it proves nothing.
    public async Task HasNoFactAttribute()
    {
        using var game = Table();
        (await Tap(game)).Counters.Count(CounterType.Charge).Should().Be(1);
    }
#pragma warning restore xUnit1013

    [Fact]
    public async Task TapsAtAThreeSeatTable()
    {
        using var game = Table(3);
        (await Tap(game)).Counters.Count(CounterType.Charge).Should().Be(1);
    }

    [Fact]
    public async Task TapsBesideASecondGame()
    {
        using var game = Table();
        using var other = Table();
        (await Tap(game)).Counters.Count(CounterType.Charge).Should().Be(1);
        other.Place(other.Alice, "Ratchet Bomb").Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task NeedsBothAbilities()
    {
        using var game = Table();
        var bomb = await Tap(game);
        bomb.Counters.Count(CounterType.Charge).Should().Be(1);
        bomb.Untap();
        var bear = game.Place(game.Bob, "Ornithopter");
        var stone = game.Place(game.Bob, "Mind Stone");
        game.Services.Effects.Compute(bomb);
        bomb.Counters.Add(CounterType.Charge, 1);
        (await game.ActivateAsync(game.Alice, bomb.Abilities.OfType<ActivatedAbility>().ElementAt(1))).Should().BeTrue();
        await game.ResolveAsync();
        stone.Zone.Should().Be(ZoneType.Graveyard);
        bear.Zone.Should().Be(ZoneType.Battlefield);
    }
}
