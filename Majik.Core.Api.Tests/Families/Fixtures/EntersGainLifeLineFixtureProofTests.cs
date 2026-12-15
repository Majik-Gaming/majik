using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families.Fixtures;

/// <summary>
/// The cells of <see cref="EntersGainLifeFixtureFamily"/>, each a real game with printed cards, and the ways a whole-line
/// proof can be wrong. The baseline plays every reading the pool prints; <c>ControlChange</c>, <c>ThreeSeats</c> and
/// <c>Copy</c> are sweeps of the per-card game, one for each partition; the last known information and replacement cells
/// name a card of each partition. <see cref="FamilyProofGuardTests"/> audits the family with every other.
/// </summary>
[Trait("Category", "Guard")]
[PlaysFamily(EntersGainLifeFixtureFamily.FamilyName)]
public sealed class EntersGainLifeLineFixtureProofTests(ITestOutputHelper output)
{
    private const string F = EntersGainLifeFixtureFamily.FamilyId;
    private const string Small = EntersGainLifeFixtureFamily.Small;
    private const string Large = EntersGainLifeFixtureFamily.Large;

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The cards the per-card games play: two of each partition, with no line but the family's.</summary>
    public static bool Selects(CardEntity card) =>
        card.Name is "Healer of the Glade" or "Savannah Sage" or "Lone Missionary" or "Inspiring Cleric";

    private static EntersGainLifeFixtureProof Proof() => new();

    /// <summary>The per-card game: the card comes under "your" control as the scenario says, its trigger resolves and you
    /// gain what it prints.</summary>
    private static async Task Plays(string name, Variant variant)
    {
        using var game = Table.New(variant);
        var table = Table.Of(game);
        var line = new EntersGainLifeFixtureFamily().LinesOf(name).Should().ContainSingle().Which;
        var amount = EntersGainLifeFixtureProof.Amount(line.Reading);
        var (you, foe) = (table.You, table.Foe);
        var (mine, theirs) = (you.LifeTotal, foe.LifeTotal);
        var before = Snapshot.Of(game);

        switch (variant)
        {
            case Variant.ControlChange:
                ScenarioKit.Steal(game, table.Owner, you, name);
                break;
            case Variant.Copy:
                var staged = table.Stage(name);
                TokenFactory.CreateCopies(staged, you, 1, game.Services.Zones);
                break;
            default:
                await game.EnterAsync(you, name);
                break;
        }
        await game.ResolveAsync();

        you.LifeTotal.Should().Be(mine + amount, $"{name} has its controller gain {amount}, not its owner (CR 109.5, 603.3a)");
        foe.LifeTotal.Should().Be(theirs);
        // Design 4.6, CR 102.3 — at three seats you sit third, and neither other seat's life, hand, library, graveyard or
        // permanents change.
        if (variant == Variant.ThreeSeats) ScenarioKit.Unchanged(before, Snapshot.Of(game), 0, 1);
    }

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in ProofRunner.For(Proof()).Cases.Cast<LineReading>()) data.Add(reading.Parameters);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(F, Scenario.Baseline, Partition = Small)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Large)]
    public async Task Baseline_EveryReadingGainsExactlyThatMuch(string parameters) =>
        await ProofRunner.For(Proof()).Baseline(new LineReading(EntersGainLifeFixtureFamily.FamilyName, parameters));

    [Theory]
    [InlineData(Small)]
    [InlineData(Large)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Small)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Large)]
    public Task ControlChange_EveryCard_ControlledByAPlayerWhoDoesNotOwnIt(string partition) =>
        Proof().Sweep(partition, Variant.ControlChange, Plays, output);

    [Theory]
    [InlineData(Small)]
    [InlineData(Large)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Small)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Large)]
    public Task ThreeSeats_EveryCard_AtThreeSeats(string partition) =>
        Proof().Sweep(partition, Variant.ThreeSeats, Plays, output);

    [Theory]
    [InlineData(Small)]
    [InlineData(Large)]
    [ProvesFamily(F, Scenario.Copy, Partition = Small)]
    [ProvesFamily(F, Scenario.Copy, Partition = Large)]
    public Task Copy_EveryCard_AsATokenCopy(string partition) =>
        Proof().Sweep(partition, Variant.Copy, Plays, output);

    // CR 113.7a, 608.2h — the trigger of a creature that left before it resolved still resolves.
    [Theory]
    [InlineData("Healer of the Glade", 3)]
    [InlineData("Lone Missionary", 4)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Small)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Large)]
    public async Task LastKnownInformation_TheCreatureLeftBeforeItsTriggerResolved(string name, int amount)
    {
        using var scene = new Scene();
        var game = scene.Game;
        var card = await game.EnterAsync(game.Alice, name);

        ScenarioKit.Leave(game, card);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20 + amount);
    }

    // CR 614, 119.6 — the gain is what the replacement effect made it.
    [Theory]
    [InlineData("Healer of the Glade", 3)]
    [InlineData("Lone Missionary", 4)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Small)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Large)]
    public async Task Replacement_BoonReflectionDoublesTheGain(string name, int amount)
    {
        using var scene = new Scene();
        var game = scene.Game;
        await ScenarioKit.PutReplacement(game, game.Alice, ScenarioKit.LifeGainReplacement);

        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20 + amount * 2);
    }

    // ── The kit ──────────────────────────────────────────────────────────

    [Fact]
    public void ThePoolReadings_AreEveryDistinctReadingOfTheWholePool_SortedByParameters()
    {
        var family = new EntersGainLifeFixtureFamily();
        var readings = Proof().PoolReadings.ToList();
        var every = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .SelectMany(c => PrintedLines.Of(c).Where(l => l.Number > 0).Select(l => family.Read(c, l.RecordText)))
            .OfType<LineReading>().Distinct().ToList();

        readings.Should().BeEquivalentTo(every);
        readings.Select(r => r.Parameters).Should().BeInAscendingOrder(StringComparer.Ordinal).And.OnlyHaveUniqueItems();
        readings.Select(r => Proof().PartitionOf(r)).Distinct().Should().BeEquivalentTo(Small, Large);
    }

    [Fact]
    public void ASweep_PlaysTheCardsOfItsPartitionOnly()
    {
        Proof().CardsIn(Small).Should().BeEquivalentTo("Healer of the Glade", "Savannah Sage");
        Proof().CardsIn(Large).Should().BeEquivalentTo("Lone Missionary", "Inspiring Cleric");
    }

    [Fact]
    public async Task ASweepOfAPartitionWithNoCard_Fails() =>
        await FluentActions.Awaiting(() => Proof().Sweep("nothing", Variant.Plain, Plays, output))
            .Should().ThrowAsync<Xunit.Sdk.XunitException>().WithMessage("*a sweep of none proves nothing*");

    [Fact]
    public async Task ASweep_ReportsEveryFailingCard() =>
        await FluentActions.Awaiting(() => Proof().Sweep(Small, Variant.Plain,
                (name, _) => throw new InvalidOperationException($"broken {name}"), output))
            .Should().ThrowAsync<Xunit.Sdk.XunitException>().WithMessage("*Healer of the Glade*Savannah Sage*");

    // ── The whole family through the three guards ───────────────────────

    private static readonly AuditedFamily Fixture = FamilyRegistry.Audited.Single(f => f.Id == F);

    [Fact]
    public void TheFixtureFamily_PassesTheThreeFamilyGuards()
    {
        var cells = FamilyRegistry.Cells.Where(c => c.Family == F).ToList();
        var mutants = Fixture.Proof!.Cases.Sum(r => Fixture.Proof.Mutations(r).Count);
        List<AuditFailure> failures = [];

        // The run time is printed; the limit holds only when benchmarks are on (#5136).
        Benchmark.Within(TimeSpan.FromSeconds(30), () => failures = Task.Run(async () => FamilyAudit
                .Cells([Fixture], cells, FamilyRegistry.IsRealGame)
                .Concat(await FamilyAudit.Readings([Fixture], cells))
                .Concat(await FamilyAudit.Mutations([Fixture]))
                .ToList()).GetAwaiter().GetResult(),
            elapsed => output.WriteLine($"audit of {F}: {Fixture.Proof.Cases.Count} readings, {mutants} mutants, "
                + $"{elapsed.TotalMilliseconds:F0} ms"));

        failures.Should().BeEmpty();
    }

    [Fact]
    public void TheFixtureFamily_ClaimsNoLineOfThePool() =>
        FamilyRegistry.LineFamilies.Should().NotContain(f => f.Id == F);

    // ── The ways a whole-line proof is wrong ─────────────────────────────

    private static AuditedFamily Audited(INodeProof<LineReading> proof) => new(F, Fixture.Info, ProofRunner.For(proof));

    // 4.10 — the family's render ignores Self and Rest: a game cannot tell their mutants apart, the round trip refuses them.
    [Fact]
    public async Task AMutantOfAFieldTheRenderIgnores_IsRefusedByTheRoundTrip_WithNoGame()
    {
        var proof = Proof();
        var runner = ProofRunner.For(proof);
        var reading = proof.PoolReadings.First();
        var family = new EntersGainLifeFixtureFamily();

        foreach (var mutant in new[] { reading with { Self = WholeLineFamily.OwnName }, reading with { Rest = "x" } })
        {
            proof.Mutations(reading).Should().Contain(mutant);
            family.TryRender(mutant).Should().Be(family.TryRender(reading), "the render ignores the field");
            using var scene = new Scene();
            await FluentActions.Awaiting(() => proof.Play(mutant, scene)).Should().ThrowAsync<NotSupportedException>()
                .WithMessage("*cannot render*");
            (await runner.Kills(reading, mutant)).Should().BeTrue();
        }
    }

    [Fact]
    public async Task AMutantOfTheFamily_NamesAnotherWholeLineFamily_AndIsKilled()
    {
        var proof = Proof();
        var reading = proof.PoolReadings.First();
        var mutant = proof.Mutations(reading).Should().ContainSingle(m => m.Family != reading.Family).Which;

        FamilyRegistry.LineFamilies.Select(f => f.Name).Should().Contain(mutant.Family);
        (await ProofRunner.For(proof).Kills(reading, mutant)).Should().BeTrue();
    }

    /// <summary>A proof whose check only sees that life was gained: a mutant of the amount plays as well.</summary>
    private sealed class WeakCheck : EntersGainLifeFixtureProof
    {
        public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
            after[0].Life.Should().BeGreaterThan(before[0].Life);
    }

    [Fact]
    public async Task AMutantTheGameCannotTellApart_Fails()
    {
        var failures = await FamilyAudit.Mutations([Audited(new WeakCheck())]);

        failures.Should().NotBeEmpty().And.OnlyContain(f => f.Kind == FailureKind.MutantSurvives);
    }

    private sealed class IgnoresTheGain : EntersGainLifeFixtureProof
    {
        public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
            ScenarioKit.Unchanged(before, after, 1);
    }

    [Fact]
    public async Task ACheckThatPassesWithoutTheLine_FailsTheRemovalAudit()
    {
        var failures = await FamilyAudit.LineRemovals([Audited(new IgnoresTheGain())]);
        failures.Should().HaveCount(2).And.OnlyContain(f => f.Kind == FailureKind.RemovedLineSurvives);
    }

    /// <summary>A proof that names fewer readings than the pool prints.</summary>
    private sealed class MissesAReading : EntersGainLifeFixtureProof
    {
        public override IEnumerable<LineReading> PoolReadings => base.PoolReadings.Where(r => r.Parameters != "4");
    }

    [Fact]
    public async Task APoolReadingThePoolPrints_MissingFromPoolReadings_Fails()
    {
        var failures = await FamilyAudit.Readings([Audited(new MissesAReading())], FamilyRegistry.Cells);

        failures.Should().ContainSingle().Which.Should().Match<AuditFailure>(
            f => f.Kind == FailureKind.ReadingNotPlayed && f.Message.Contains("Parameters = 4,", StringComparison.Ordinal));
    }
}
