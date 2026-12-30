using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// majik.project#124, Majik-Gaming/majik#6516 — the proof of the tap-for-mana line family (CR 605.1a, 106.4) in the scenarios
/// of line-shape proof design 4.6. Every reading the pool prints is played on a built permanent
/// (<see cref="TapForManaProof"/>) and every mutation of it is refused. The cells hold for each partition: one fixed mana,
/// a choice of colours, any colour, an amount of any one colour and mana restricted to a named creature type.
/// The named cards of the family are played by <see cref="TapForManaLinesInAGameTests"/>,
/// whose games the control-change, three-seat and copy cells repeat for each card of the partition; the mana ability of
/// the permanent beyond the card is <see cref="TapForManaFamilyInAGameTests"/>.
/// </summary>
[Trait("Category", "Guard")]
[CatalogOwner(typeof(TapForManaFamily))]
public sealed class TapForManaProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line.tap-for-mana";
    private const string Fixed = TapForManaFamily.FixedMana;
    private const string Choice = TapForManaFamily.ChoiceOfColours;
    private const string Any = TapForManaFamily.AnyColorMana;
    private const string AnyOne = TapForManaFamily.AnyOneColorMana;
    private const string Counted = TapForManaFamily.CountedColorMana;
    private const string Restricted = TapForManaFamily.CreatureSpellMana;
    private const string Chosen = TapForManaFamily.ChosenColorMana;

    public static TheoryData<LineReading> Readings()
    {
        var readings = new TheoryData<LineReading>();
        foreach (var reading in new TapForManaProof().PoolReadings) readings.Add(reading);
        return readings;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Fixed)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Choice)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Any)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = AnyOne)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Counted)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Restricted)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Chosen)]
    public Task Baseline_EveryReadingMakesExactlyItsOptions_OneActivationEach(LineReading reading) =>
        ProofRunner.For(new TapForManaProof()).Baseline(reading);

    [Fact]
    public void EveryReadingOfThePool_BelongsToOnePartition_AndEachPartitionHasOne()
    {
        var proof = new TapForManaProof();
        foreach (var reading in proof.PoolReadings)
        {
            var expected = reading.Parameters == "any color" ? Any
                : reading.Parameters == Chosen ? Chosen
                : reading.Parameters.StartsWith("any color;", StringComparison.Ordinal) ? Restricted
                : reading.Parameters.StartsWith("the number of ", StringComparison.Ordinal)
                    || reading.Parameters == CommanderCountedTapManaInAGameTests.CountWords ? Counted
                : reading.Parameters.EndsWith(" of any one color", StringComparison.Ordinal) ? AnyOne
                : reading.Parameters.Contains(" or ", StringComparison.Ordinal) ? Choice
                : Fixed;
            proof.PartitionOf(reading).Should().Be(expected, $"the partition must match the printed reading {reading.Parameters}");
        }

        var byPartition = proof.PoolReadings.GroupBy(proof.PartitionOf).ToDictionary(g => g.Key, g => g.Count());
        byPartition.Keys.Should().BeEquivalentTo([Fixed, Choice, Any, AnyOne, Counted, Restricted, Chosen]);
        output.WriteLine($"{proof.PoolReadings.Count()} readings: " + string.Join(", ", byPartition.Select(p => $"{p.Key} {p.Value}")));
        proof.PoolReadings.Where(r => proof.PartitionOf(r) is not (Counted or Chosen))
            .Should().OnlyContain(r => TapForManaFamily.OptionsOf(r.Parameters).Count > 0);
        // Any colour is one reading: the five colours, a choice of one for each activation.
        byPartition[Any].Should().Be(1);
        // Two and three mana of any one color are the amounts the pool prints.
        byPartition[AnyOne].Should().Be(2);
    }

    // CR 605.1a — the proof refuses a reading whose abilities are not the printed options: a mutant that adds an ability, one
    // that drops one and one that makes its mana at once instead of as a choice each fail the original's check.
    [Theory]
    [InlineData("B or G", "B or G or U")]
    [InlineData("B or G", "B")]
    [InlineData("B or G", "BG")]
    [InlineData("CC", "C")]
    [InlineData("G", "G or U")]
    [InlineData("any color", "W or U or B")]
    [InlineData("any color", "W or U or B or R")]
    [InlineData("any color", "2 of any one color")]
    [InlineData("B or G", "2 of any one color")]
    [InlineData("3 of any one color", "4 of any one color")]
    [InlineData("3 of any one color", "2 of any one color")]
    [InlineData("3 of any one color", "WWW")]
    [InlineData("3 of any one color", "W or U or B")]
    [InlineData("3 of any one color", "WUBRG")]
    [InlineData("2 of any one color", "any color")]
    [InlineData("W or U or B or R", "W or U or B")]
    [InlineData("W or U or B or R", "W or U or B or R or G")]
    [InlineData("any color;Dragon", "any color;Goblin")]
    [InlineData("any color;Dragon", "any color")]
    public async Task AMutantThatChangesTheOptions_FailsTheCheckOfTheOriginal(string original, string mutant)
    {
        var runner = ProofRunner.For(new TapForManaProof());
        (await runner.Kills(new LineReading("tap-for-mana", original), new LineReading("tap-for-mana", mutant))).Should().BeTrue();
    }

    // ── The generated seatings, one cell for each partition ──────────────

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Fixed)]
    [InlineData(Choice)]
    [InlineData(Any)]
    [InlineData(AnyOne)]
    [InlineData(Counted)]
    [InlineData(Restricted)]
    [InlineData(Chosen)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Fixed)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Choice)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Any)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = AnyOne)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Counted)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Restricted)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Chosen)]
    public Task ControlChange_TheControllerAndNotTheOwnerGetsTheMana(string partition) =>
        new TapForManaProof().Sweep(partition, Variant.ControlChange, TapForManaLinesInAGameTests.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Fixed)]
    [InlineData(Choice)]
    [InlineData(Any)]
    [InlineData(AnyOne)]
    [InlineData(Counted)]
    [InlineData(Restricted)]
    [InlineData(Chosen)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Fixed)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Choice)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Any)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = AnyOne)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Counted)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Restricted)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Chosen)]
    public Task ThreeSeats_OnlyTheThirdSeatGetsTheMana(string partition) =>
        new TapForManaProof().Sweep(partition, Variant.ThreeSeats, TapForManaLinesInAGameTests.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Fixed)]
    [InlineData(Choice)]
    [InlineData(Any)]
    [InlineData(AnyOne)]
    [InlineData(Counted)]
    [InlineData(Restricted)]
    [InlineData(Chosen)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Fixed)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Choice)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Any)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = AnyOne)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Counted)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Restricted)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Chosen)]
    public Task Copy_ATokenCopysControllerGetsTheMana(string partition) =>
        new TapForManaProof().Sweep(partition, Variant.Copy, TapForManaLinesInAGameTests.Plays, output);

    // ── Replacement (CR 614.1a): the mana a land is tapped for is what the effect says ──

    /// <summary>CR 614.1a — Damping Sphere replaces what a land tapped for two or more mana produces: it does nothing
    /// to one mana, so only a fixed mana of two is proved with it.</summary>
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Fixed)]
    public async Task Replacement_TheFixedManaOfTwoIsReplacedByColorless()
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Bob, "Damping Sphere");
        var land = (Permanent)game.Place(game.Alice, "Azorius Chancery");
        var ability = land.Abilities.OfType<ManaAbility>().Single();

        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, ability))).Should().BeTrue();

        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("C")),
            "the land produces {C} instead of {W}{U} (CR 614.1a)");
        land.IsTapped.Should().BeTrue();
    }

    /// <summary>CR 614.1a, 106.4 — False Dawn makes the mana of the caster's lands white, whichever option the activation
    /// chose; the option is chosen when the ability is activated, so the replacement changes the mana that ability makes.</summary>
    [Theory]
    [InlineData("Opulent Palace", "B")]
    [InlineData("Opulent Palace", "G")]
    [InlineData("Opulent Palace", "U")]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Choice)]
    public Task Replacement_TheChosenColourOfAChoiceIsReplaced(string land, string option) => FalseDawnChangesTheMana(land, option);

    [Theory]
    [InlineData("Gateway Plaza", "W")]
    [InlineData("Gateway Plaza", "R")]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Any)]
    public Task Replacement_TheColourChosenForAnyColorIsReplaced(string land, string option) => FalseDawnChangesTheMana(land, option);

    /// <summary>CR 614.1a, 106.4 — False Dawn makes the three mana of one colour white: the colour is chosen when the ability is
    /// activated, and every one of its mana is replaced. A permanent that is no land is replaced as well ("spells and abilities
    /// you control").</summary>
    [Theory]
    [InlineData("Gilded Lotus", "U")]
    [InlineData("Gilded Lotus", "B")]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = AnyOne)]
    public async Task Replacement_TheColourChosenForAnAmountOfAnyOneColorIsReplaced(string artifact, string option)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library));
        var permanent = (Permanent)game.Place(game.Alice, artifact);
        var dawn = game.Place(game.Alice, "False Dawn", ZoneType.Hand);
        game.AddMana(game.Alice, "1W");
        (await game.CastAsync(game.Alice, dawn)).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("False Dawn was paid for from the pool");

        var ability = permanent.Abilities.OfType<ManaAbility>()
            .Where(a => !a.HasAdditionalCost && a.ManaGenerated == ManaCost.Parse(new string(option[0], 3))).ToList();
        ability.Should().ContainSingle($"{artifact} makes three {option} once");
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(permanent, ability[0]))).Should().BeTrue();

        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("WWW")), $"all three {option} are made white (CR 614.1a)");
        permanent.IsTapped.Should().BeTrue();
    }

    /// <summary>CR 614.1a, 607.2d — False Dawn makes the mana of the chosen color white.</summary>
    [Theory]
    [InlineData(ManaColor.Black)]
    [InlineData(ManaColor.Green)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Chosen)]
    public async Task Replacement_TheColourChosenAsItEnteredIsReplaced(ManaColor chosen)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library));
        game.Script(game.Alice).QueueChoice(_ => [chosen]);
        var land = (Permanent)await game.EnterAsync(game.Alice, "Temple of the Dragon Queen");
        game.Script(game.Alice).DiscardQueuedAnswers();
        land.Untap();
        var dawn = game.Place(game.Alice, "False Dawn", ZoneType.Hand);
        game.AddMana(game.Alice, "1W");
        (await game.CastAsync(game.Alice, dawn)).Should().BeTrue();
        await game.ResolveAsync();

        var ability = land.Abilities.OfType<ManaAbility>().Single();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, ability))).Should().BeTrue();

        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("W")), $"{chosen} is made white (CR 614.1a)");
    }

    private static async Task FalseDawnChangesTheMana(string land, string option)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library));
        var permanent = (Permanent)game.Place(game.Alice, land);
        permanent.IsTapped.Should().BeFalse($"{land} is untapped for the game");
        var dawn = game.Place(game.Alice, "False Dawn", ZoneType.Hand);
        game.AddMana(game.Alice, "1W");
        (await game.CastAsync(game.Alice, dawn)).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("False Dawn was paid for from the pool");

        var ability = permanent.Abilities.OfType<ManaAbility>()
            .Where(a => !a.HasAdditionalCost && a.ManaGenerated == ManaCost.Parse(option)).ToList();
        ability.Should().ContainSingle($"{land} makes {option} once");
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(permanent, ability[0]))).Should().BeTrue();

        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("W")), $"{option} is made white (CR 614.1a)");
        permanent.IsTapped.Should().BeTrue();
    }
}
