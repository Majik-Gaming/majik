using Majik.Core.Definitions;
using Majik.Core.Cards.Types;
using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games play each claimed card under its controller: a spell the line's filter matches costs its controller exactly
/// the line's amount less (the same spell with one mana less is refused), and a player the card does not serve pays full
/// price (CR 601.2f, 118.7, 109.5). The same games run with the card taken from its owner (CR 108.3, 109.5), at three
/// seats, where each other seat pays full price (CR 102.3), as a token copy (CR 707.2), and with the source gone while the
/// discounted spell is on the stack (CR 400.7, 601.2f): the spell is cast, and the next one costs full.
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[CatalogOwner(typeof(SpellCostReductionFamily))]
[PlaysFamily(SpellCostReductionFamily.FamilyName)]
public sealed class SpellCostReductionLinesInAGameTests(ITestOutputHelper output)
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayCard(name, Variant.Plain));

    private const string FamilyId = "line." + SpellCostReductionFamily.FamilyName;
    private const string TypeP = SpellCostReductionFamily.TypePartition;
    private const string SubtypeP = SpellCostReductionFamily.SubtypePartition;
    private const string ColorP = SpellCostReductionFamily.ColorPartition;
    private const string CombinedP = SpellCostReductionFamily.CombinedPartition;
    private const string NegatedP = SpellCostReductionFamily.NegatedPartition;
    private const string EitherP = SpellCostReductionFamily.EitherPartition;
    private const string EachP = SpellCostReductionFamily.EachSpellPartition;
    private const string PowerP = SpellCostReductionFamily.PowerPartition;
    private const string ChosenTypeP = SpellCostReductionFamily.ChosenTypePartition;

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>A line of a Class level, a level band, a Case or a chapter acts only while its section does (CR 717, 711, 720,
    /// 715): the games here put the card on the battlefield with none of those states, so they play the lines that stand alone.
    /// Repeated spell nouns are installed by the definition generator and can be claimed once the whole card has a definition.</summary>
    public static bool Plays(CardEntity card, PrintedLine line) => line.Section.Kind == SectionKind.None
        && (NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
            || (CostModifierFamily.ReadSpellsYouCast(line.Text, out var repeatsNoun) is not null && !repeatsNoun));

    private static SpellCostReductionFamily Family => FamilyRegistry.Reader<SpellCostReductionFamily>();

    public static TheoryData<string> Cards() => Family.Cards();

    public static TheoryData<LineReading> Readings()
    {
        var readings = new TheoryData<LineReading>();
        foreach (var reading in new SpellCostReductionProof().PoolReadings) readings.Add(reading);
        return readings;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimPlaysItsPrintedLine(string name) => PlayCard(name, Variant.Plain);

    [Fact]
    public void TheCitationsOfTheFamilysLinesRoundTrip()
    {
        Family.PlayedCards().Should().NotBeEmpty();
        foreach (var line in Family.All())
        {
            var card = EmbeddedCardRepository.Shared.GetByName(line.Card)!;
            Family.TryRender(line.Reading).Should().Be(line.Text, line.Card);
            Family.Uncite(Family.Cite(line.Reading), card).Should().Be(line.Reading, line.Card);
        }
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = TypeP)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = SubtypeP)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = ColorP)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = CombinedP)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = NegatedP)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = EitherP)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = EachP)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = PowerP)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = ChosenTypeP)]
    public Task Baseline_EveryReadingReducesExactlyTheSpellsItNames(LineReading reading) =>
        ProofRunner.For(new SpellCostReductionProof()).Baseline(reading);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData("1;Klingon spells and Warrior")]
    [InlineData("1;black spells and green")]
    public async Task ChangingTheAmountOrEitherArmOfRepeatedSpellNounsBreaksTheGameProof(string parameters)
    {
        var audited = FamilyRegistry.Audited.Single(family => family.Id == FamilyId);
        var reading = new LineReading(SpellCostReductionFamily.FamilyName, parameters);
        audited.Proof!.Mutations(reading).Should().NotBeEmpty();
        (await FamilyAudit.Survivors(audited, [reading])).Should().BeEmpty();
    }

    [Theory]
    [InlineData(TypeP)]
    [InlineData(SubtypeP)]
    [InlineData(ColorP)]
    [InlineData(CombinedP)]
    [InlineData(NegatedP)]
    [InlineData(EitherP)]
    [InlineData(EachP)]
    [InlineData(PowerP)]
    [InlineData(ChosenTypeP)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = TypeP)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = SubtypeP)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = ColorP)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = CombinedP)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = NegatedP)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = EitherP)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = EachP)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = PowerP)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = ChosenTypeP)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task ControlChange_TheControllerAndNotTheOwnerIsYou(string partition) =>
        new SpellCostReductionProof().Sweep(partition, Variant.ControlChange, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(TypeP)]
    [InlineData(SubtypeP)]
    [InlineData(ColorP)]
    [InlineData(CombinedP)]
    [InlineData(NegatedP)]
    [InlineData(EitherP)]
    [InlineData(EachP)]
    [InlineData(PowerP)]
    [InlineData(ChosenTypeP)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = TypeP)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = SubtypeP)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = ColorP)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = CombinedP)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = NegatedP)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = EitherP)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = EachP)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = PowerP)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = ChosenTypeP)]
    public Task ThreeSeats_OnlyTheControllerPaysLess(string partition) =>
        new SpellCostReductionProof().Sweep(partition, Variant.ThreeSeats, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(TypeP)]
    [InlineData(SubtypeP)]
    [InlineData(ColorP)]
    [InlineData(CombinedP)]
    [InlineData(NegatedP)]
    [InlineData(EitherP)]
    [InlineData(EachP)]
    [InlineData(PowerP)]
    [InlineData(ChosenTypeP)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = TypeP)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = SubtypeP)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = ColorP)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = CombinedP)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = NegatedP)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = EitherP)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = EachP)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = PowerP)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = ChosenTypeP)]
    public Task Copy_TheTokensControllerPaysLess(string partition) =>
        new SpellCostReductionProof().Sweep(partition, Variant.Copy, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(TypeP)]
    [InlineData(SubtypeP)]
    [InlineData(ColorP)]
    [InlineData(CombinedP)]
    [InlineData(NegatedP)]
    [InlineData(EitherP)]
    [InlineData(EachP)]
    [InlineData(PowerP)]
    [InlineData(ChosenTypeP)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = TypeP)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = SubtypeP)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = ColorP)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = CombinedP)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = NegatedP)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = EitherP)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = EachP)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = PowerP)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = ChosenTypeP)]
    public Task LastKnownInformation_ThePaidSpellStandsAndTheNextOneCostsFull(string partition) =>
        new SpellCostReductionProof().Sweep(partition, Variant.SourceLeaves, PlayCard, output);

    private static async Task PlayCard(string name, Variant variant)
    {
        foreach (var line in Family.LinesOf(name)) await PlayLine(name, SpellCostReductionProof.Frame(line.Reading), variant);
    }

    private static Permanent EnteredNamingInstant(TestGame game, Table table, string name)
    {
        foreach (var player in game.Players)
            game.Script(player).QueueChoice(_ => [CardType.Instant]);
        var card = (Permanent)game.Enter(table.Owner, name);
        card.ClearSummoningSickness();
        var source = ReferenceEquals(table.Owner, table.You) && table.Variant != Variant.Copy ? card : table.TakeNow(card);
        foreach (var player in game.Players) game.Script(player).DiscardQueuedAnswers();
        return source;
    }

    private static async Task PlayLine(string name, Definitions.CostModifierDef frame, Variant variant)
    {
        var probes = SpellCostReductionGames.ProbesOf(frame);
        var paid = probes[0];
        var short1 = probes[1];
        paid.ExpectCast.Should().BeTrue();
        short1.ExpectCast.Should().BeFalse();

        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        // CR 614.12, 607.2d: a line of the chosen type needs the card to arrive by a real move and be asked.
        var source = frame.Filter is CostSpellFilter.ChosenType ? EnteredNamingInstant(game, table, name) : table.Put(name);
        var you = table.You;
        source.Controller.Should().BeSameAs(you);
        OtherLines.DeclineUnscriptedCopyOffer(game, (Permanent)source);

        if (variant == Variant.SourceLeaves)
        {
            // CR 601.2f, 400.7: what was paid for stays paid when the source goes; the next spell has no source to reduce it.
            (await SpellCostReductionGames.TryCast(game, you, paid, resolve: false)).Should().BeTrue($"{name} reduces {paid.Spell}");
            ScenarioKit.Leave(game, source);
            game.Services.Stack.GetAll().Should().ContainSingle();
            await game.ResolveAsync();
            (await SpellCostReductionGames.TryCast(game, you, paid)).Should().BeFalse($"{name} has left: {paid.Spell} costs full");
            return;
        }

        (await SpellCostReductionGames.TryCast(game, you, paid)).Should().BeTrue($"{name} reduces {paid.Spell}");
        (await SpellCostReductionGames.TryCast(game, you, short1)).Should().BeFalse($"{name} takes off exactly {frame.Generic}");
        // Each half of the filter, and the spells that miss it by one part, on the real card.
        if (variant == Variant.Plain)
            foreach (var probe in probes.Skip(2))
                (await SpellCostReductionGames.TryCast(game, you, probe)).Should().Be(probe.ExpectCast, $"{name}: {probe.Label}");
        foreach (var other in game.Players.Where(player => !ReferenceEquals(player, you)))
            (await SpellCostReductionGames.TryCast(game, other, paid)).Should().BeFalse($"{other.Name} is not served by {name}");
    }
}
