using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of <see cref="SimpleActivationFamily"/>: every reading on a fixture card, and each claimed card as
/// printed, at two and three seats, under a changed controller, as a copy, short of each cost, with the instruction
/// replaced and with the source gone before the ability resolves.</summary>
[Trait("Category", "Guard")]
[PlaysFamily(SimpleActivationFamily.FamilyName)]
public sealed partial class SimpleActivationProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + SimpleActivationFamily.FamilyName;
    private const string Draw = SimpleInstructionRows.Draw;
    private const string GainLife = SimpleInstructionRows.GainLife;
    private const string Scry = SimpleInstructionRows.Scry;
    private const string Surveil = SimpleInstructionRows.Surveil;
    private const string Mill = SimpleInstructionRows.Mill;
    private const string EachMills = SimpleInstructionRows.EachPlayerMills;
    private const string ReturnSelf = SimpleInstructionRows.ReturnSelf;
    private const string ReturnTarget = SimpleInstructionRows.ReturnTarget;
    private const string ReturnPrice = "may-pay";
    private const string Destroy = SimpleInstructionRows.DestroyGroup;
    private const string ExileCard = "exile-graveyard";
    private const string ExileByType = "exile-graveyard-by-type";
    private const string Exile = SimpleInstructionRows.ExileGroup;
    private const string TapTarget = SimpleInstructionRows.TapTarget;
    private const string UntapTarget = SimpleInstructionRows.UntapTarget;
    private const string HoldTarget = SimpleInstructionRows.HoldTarget;
    private const string CountedGainLife = SimpleInstructionRows.CountedGainLife;
    private const string Graveyard = SimpleInstructionRows.GraveyardReturn;
    private const string HandEntry = SimpleInstructionRows.HandEntry;
    private const string BecomeCopy = SimpleInstructionRows.BecomeCopy;
    private const string Token = SimpleInstructionRows.CreatureToken;
    private static readonly SimpleActivationFamily Family = new();
    private static readonly SimpleActivationProof Proof = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Cards() => Family.Cards();

    [Theory]
    [InlineData(Scenario.Baseline)]
    [InlineData(Scenario.ControlChange)]
    [InlineData(Scenario.LastKnownInformation)]
    [InlineData(Scenario.ThreeSeats)]
    [InlineData(Scenario.Replacement)]
    [InlineData(Scenario.Copy)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = ReturnPrice)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = ReturnPrice)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = ReturnPrice)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = ReturnPrice)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = ReturnPrice)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = ReturnPrice)]
    public async Task AReturnPriceIsPaidOnResolutionForThisIncarnation(Scenario scenario)
    {
        var variant = scenario switch
        {
            Scenario.ControlChange => Variant.ControlChange,
            Scenario.ThreeSeats => Variant.ThreeSeats,
            Scenario.Copy => Variant.Copy,
            _ => Variant.Plain,
        };
        var (game, table, source) = Open("Temur Sabertooth", variant);
        using var opened = game;
        var player = table.You;
        var payment = game.Place(player, "Grizzly Bears");
        game.Place(table.Foe, "Hill Giant");
        game.AddMana(player, "CG");
        game.Script(player).QueueYesNo(true);
        game.Script(player).QueueChoice(candidates => [Assert.Single(candidates, card => ReferenceEquals(card, payment))]);

        Assert.True(await game.ActivateAsync(player, Assert.Single(source.Abilities.OfType<IActivatedAbility>())));
        Assert.Equal(ZoneType.Battlefield, payment.Zone);
        var reward = source;
        if (scenario == Scenario.LastKnownInformation)
        {
            game.Leave(source, ZoneType.Exile);
            reward = (Permanent)game.Place(player, source.Name);
        }
        if (scenario == Scenario.Replacement)
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card == payment && move.ToZone == ZoneType.Hand,
                (move, _) => move with { ToZone = ZoneType.Exile }));

        await game.ResolveAsync();

        Assert.Equal(scenario == Scenario.Replacement ? ZoneType.Exile : ZoneType.Hand, payment.Zone);
        Assert.Equal(scenario != Scenario.LastKnownInformation, CombatAbilities.HasIndestructible(reward));
    }

    // A card with its own definition is this family's only where that definition holds the frame the line reads as; the
    // others keep the proofs of their own ability.
    public static bool Plays(CardEntity card, PrintedLine line) =>
        // These instructions need a declaration before they can be played on the printed card.
        Family.Read(card, line) is { } readingWithoutDefinition
            && Family.PartitionOf(readingWithoutDefinition) is Token or SimpleInstructionRows.NextCastCopy or AttachSourceRow.Partition
            && NamedCardFactory.DeclaredDefinitionOf(card.Name) is null
        ? false
        : !EmbeddedCardRepository.HasFactory(card.Name)
        || Family.Read(card, line) is { } reading && NamedCardFactory.DeclaredDefinitionOf(card.Name) is { } definition
            && definition.Faces[0].Abilities.Contains(Family.From(reading)!);

    [Fact]
    public async Task TheDetainProofRejectsTheCreatureOnlyReading()
    {
        var family = FamilyRegistry.Audited.Single(audit => audit.Id == FamilyId);
        var original = Assert.Single(family.Proof!.Cases.OfType<LineReading>(), reading =>
            reading.Parameters.EndsWith(": Detain target nonland permanent an opponent controls.", StringComparison.Ordinal));
        await family.Proof.Baseline(original);
        Assert.Empty(await FamilyAudit.Survivors(family, [original]));
    }

    /// <summary>The playable cards a scry, surveil or mill activation completes are among this family's.</summary>
    [Fact]
    public void TheLibraryCardsAreThoseThisFamilyCompletes() => Family.PlayedCards()
        .Where(name => Family.LinesOf(name).Any(found => Family.PartitionOf(found.Reading) is Scry or Surveil or Mill or EachMills))
        .Where(name => CardImplementation.RefusalOf(name) is null).Should().Contain(
            ["Viscera Seer", "Umbral Collar Zealot", "Skull Prophet", "Lorehold Campus", "Prismari Campus", "Quandrix Campus",
                "Silverquill Campus", "Witherbloom Campus", "Grim Bauble", "Coastal Bulwark", "Darksteel Pendant",
                "Ghoulcaller's Bell", "Whetstone"]);

    [Fact]
    public void EveryClaimedLinePrintsBackExactly()
    {
        var hits = FamilyCards.PoolLines()
            .SelectMany(pair => pair.Lines.Select(line => (pair.Card, Line: line, Reading: Family.Read(pair.Card, line))))
            .Where(hit => hit.Reading is not null).ToArray();
        hits.Should().NotBeEmpty();
        foreach (var (card, line, reading) in hits)
        {
            Family.TryRender(reading!).Should().Be(line.RecordText, card.Name);
            Family.Uncite(Family.Cite(reading!), card, line).Should().Be(reading, card.Name);
        }

        output.WriteLine($"{hits.Length} lines on {hits.Select(h => h.Card.Name).Distinct().Count()} cards; "
            + $"{Family.All().Count} played on {Family.PlayedCards().Count}");
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Draw)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = GainLife)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Scry)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Surveil)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Mill)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = EachMills)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = ReturnSelf)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = ReturnTarget)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Destroy)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Exile)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = TapTarget)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = HoldTarget)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = UntapTarget)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = CountedGainLife)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "counted")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Graveyard)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = HandEntry)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = BecomeCopy)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Token)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "create-role")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = SimpleInstructionRows.NextCastCopy)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = SimpleInstructionRows.PhaseOut)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "lose-life")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "opponent-damage")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "regenerate")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = ExileCard)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = ExileByType)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "chosen-protection")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "change-colors")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "gain-type")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "animate-permanent")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = SimpleInstructionRows.AdditionalBlock)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = AttachSourceRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "exile-top-choose-play")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "named-exile-search")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = TapHostRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = UntapHostRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = ExileHostRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = ReturnHostRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = CoinActivationGame.Partition)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "become-form")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "mill-then-take")]
    public async Task EveryDistinctReadingPaysItsCostsAndDoesItsInstruction()
    {
        var proof = ProofRunner.For(Proof);
        var failed = new List<string>();
        foreach (var reading in proof.Cases.Cast<LineReading>())
        {
            try { await proof.Baseline(reading); }
            catch (Exception exception) { failed.Add($"{reading.Parameters}: {exception.Message.ReplaceLineEndings(" ")}"); }
        }

        failed.Should().BeEmpty();
    }

    [Theory]
    [InlineData(Draw, "Draw a card.")]
    [InlineData(SimpleInstructionRows.NextCastCopy, "When you next cast an instant or sorcery spell this turn, copy it and you may choose new targets for the copy.")]
    public Task ABlightPriceUsesTheOrdinaryInstructionGame(string partition, string instruction) =>
        ProofRunner.For(Proof).Baseline(new LineReading(SimpleActivationFamily.FamilyName,
            $"{partition};Blight 1: {instruction}"));

    [Fact]
    public async Task ChangingTheCommanderDestinationBreaksTheGameProof()
    {
        var family = FamilyRegistry.Audited.Single(family => family.Id == FamilyId);
        var reading = new LineReading(SimpleActivationFamily.FamilyName,
            SimpleInstructionRows.PutOwnedCommander + ";{T}, Sacrifice this land: Put your commander into your hand from the command zone.");
        Assert.NotEmpty(family.Proof!.Mutations(reading));
        Assert.Empty(await FamilyAudit.Survivors(family, [reading]));
    }

    [SlicedTheory(CardRows = true)]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task NamedCard(string card) => PlayCard(card, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Draw)]
    public Task DrawUnderAnotherControllersControl() => Sweep(Draw, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = GainLife)]
    public Task GainLifeUnderAnotherControllersControl() => Sweep(GainLife, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Draw)]
    public Task DrawAtThreeSeats() => Sweep(Draw, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = GainLife)]
    public Task GainLifeAtThreeSeats() => Sweep(GainLife, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Draw)]
    public Task DrawAsATokenCopy() => Sweep(Draw, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = GainLife)]
    public Task GainLifeAsATokenCopy() => Sweep(GainLife, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Scry)]
    public Task ScryUnderAnotherControllersControl() => Sweep(Scry, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Surveil)]
    public Task SurveilUnderAnotherControllersControl() => Sweep(Surveil, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Mill)]
    public Task MillUnderAnotherControllersControl() => Sweep(Mill, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = EachMills)]
    public Task EachPlayerMillsUnderAnotherControllersControl() => Sweep(EachMills, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Scry)]
    public Task ScryAtThreeSeats() => Sweep(Scry, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Surveil)]
    public Task SurveilAtThreeSeats() => Sweep(Surveil, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Mill)]
    public Task MillAtThreeSeats() => Sweep(Mill, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = EachMills)]
    public Task EachPlayerMillsAtThreeSeats() => Sweep(EachMills, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Scry)]
    public Task ScryAsATokenCopy() => Sweep(Scry, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Surveil)]
    public Task SurveilAsATokenCopy() => Sweep(Surveil, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Mill)]
    public Task MillAsATokenCopy() => Sweep(Mill, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = EachMills)]
    public Task EachPlayerMillsAsATokenCopy() => Sweep(EachMills, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = HoldTarget)]
    public Task HoldTargetUnderAnotherControllersControl() => Sweep(HoldTarget, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = TapTarget)]
    public Task TapTargetUnderAnotherControllersControl() => Sweep(TapTarget, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = HoldTarget)]
    public Task HoldTargetAtThreeSeats() => Sweep(HoldTarget, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = TapTarget)]
    public Task TapTargetAtThreeSeats() => Sweep(TapTarget, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = HoldTarget)]
    public Task HoldTargetAsATokenCopy() => Sweep(HoldTarget, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = TapTarget)]
    public Task TapTargetAsATokenCopy() => Sweep(TapTarget, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = UntapTarget)]
    public Task UntapTargetUnderAnotherControllersControl() => Sweep(UntapTarget, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = UntapTarget)]
    public Task UntapTargetAtThreeSeats() => Sweep(UntapTarget, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = UntapTarget)]
    public Task UntapTargetAsATokenCopy() => Sweep(UntapTarget, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = ReturnSelf)]
    public Task ReturnSelfUnderAnotherControllersControl() => Sweep(ReturnSelf, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = ReturnSelf)]
    public Task ReturnSelfAtThreeSeats() => Sweep(ReturnSelf, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = ReturnSelf)]
    public Task ReturnSelfAsATokenCopy() => Sweep(ReturnSelf, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = ReturnSelf)]
    public Task EveryReturnSelfCardWithTheReturnReplaced() => Proof.Sweep(ReturnSelf, Variant.Plain, Replaced, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = ReturnTarget)]
    public Task ReturnTargetUnderAnotherControllersControl() => Sweep(ReturnTarget, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = ReturnTarget)]
    public Task ReturnTargetAtThreeSeats() => Sweep(ReturnTarget, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = ReturnTarget)]
    public Task ReturnTargetAsATokenCopy() => Sweep(ReturnTarget, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = ReturnTarget)]
    public Task EveryReturnTargetCardWithTheReturnReplaced() => Proof.Sweep(ReturnTarget, Variant.Plain, Replaced, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = UntapTarget)]
    public Task EveryUntapTargetCardWithAStunCounterOnItsTargets() => Proof.Sweep(UntapTarget, Variant.Plain, Stunned, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Scry)]
    public Task EveryScryCardWithTheInstructionReplaced() => Proof.Sweep(Scry, Variant.Plain, Replaced, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Surveil)]
    public Task EverySurveilCardWithTheInstructionReplaced() => Proof.Sweep(Surveil, Variant.Plain, Replaced, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Mill)]
    public Task EveryMillCardWithTheInstructionReplaced() => Proof.Sweep(Mill, Variant.Plain, Replaced, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = EachMills)]
    public Task EveryEachPlayerMillsCardWithTheInstructionReplaced() => Proof.Sweep(EachMills, Variant.Plain, Replaced, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Destroy)]
    public Task DestroyGroupUnderAnotherControllersControl() => Sweep(Destroy, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Destroy)]
    public Task DestroyGroupAtThreeSeats() => Sweep(Destroy, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Destroy)]
    public Task DestroyGroupAsATokenCopy() => Sweep(Destroy, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Destroy)]
    public Task EveryDestroyGroupCardWithTheInstructionReplaced() => Proof.Sweep(Destroy, Variant.Plain, Replaced, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Exile)]
    public Task ExileGroupUnderAnotherControllersControl() => Sweep(Exile, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Exile)]
    public Task ExileGroupAtThreeSeats() => Sweep(Exile, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Exile)]
    public Task ExileGroupAsATokenCopy() => Sweep(Exile, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Exile)]
    public Task EveryExileGroupCardWithTheInstructionReplaced() => Proof.Sweep(Exile, Variant.Plain, Replaced, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = CountedGainLife)]
    public Task CountedGainLifeUnderAnotherControllersControl() => Sweep(CountedGainLife, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = CountedGainLife)]
    public Task CountedGainLifeAtThreeSeats() => Sweep(CountedGainLife, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = CountedGainLife)]
    public Task CountedGainLifeAsATokenCopy() => Sweep(CountedGainLife, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = CountedGainLife)]
    public Task EveryCountedGainLifeCardWithTheGainReplaced() => Proof.Sweep(CountedGainLife, Variant.Plain, Replaced, output);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "counted")]
    public Task CountedAmountsUnderAnotherControllersControl() => PlayCounted(Variant.ControlChange);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "counted")]
    public Task CountedAmountsAtThreeSeats() => PlayCounted(Variant.ThreeSeats);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "counted")]
    public Task CountedAmountsAsATokenCopy() => PlayCounted(Variant.Copy);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = "counted")]
    public Task CountedAmountsWithLifeChangesReplaced() => PlayCounted(Variant.Plain, replaceLife: true);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "counted")]
    public Task CountedAmountsAfterTheSourceLeaves() => PlayCounted(Variant.Plain, removeSource: true);

    // These printed activation shapes include cards with unread lines elsewhere. Play the reading as a single ability.
    private static async Task PlayCounted(Variant variant, bool replaceLife = false, bool removeSource = false)
    {
        var readings = Proof.PrintedReadings.Where(reading => Proof.PartitionOf(reading) == "counted").ToArray();
        Assert.NotEmpty(readings);
        foreach (var reading in readings)
        {
            using var scene = new Scene(variant);
            var before = scene.Snapshot();
            await Proof.PlayActivation(reading, Family.From(reading), scene, replaceLife: replaceLife, removeSource: removeSource);
            Proof.Check(reading, scene, before, scene.Snapshot());
        }
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Graveyard)]
    public Task GraveyardReturnUnderAnotherControllersControl() => Sweep(Graveyard, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Graveyard)]
    public Task GraveyardReturnAtThreeSeats() => Sweep(Graveyard, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Graveyard)]
    public Task GraveyardReturnAsATokenCopy() => Sweep(Graveyard, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Graveyard)]
    public Task GraveyardReturnReplacedByExile() => Proof.Sweep(Graveyard, Variant.Plain, Replaced, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = HandEntry)]
    public Task HandEntryUnderAnotherControllersControl() => Sweep(HandEntry, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = HandEntry)]
    public Task HandEntryAtThreeSeats() => Sweep(HandEntry, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = HandEntry)]
    public Task HandEntryAsATokenCopy() => Sweep(HandEntry, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = HandEntry)]
    public Task EveryHandEntryCardWithTheEntryReplaced() => Proof.Sweep(HandEntry, Variant.Plain, Replaced, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = BecomeCopy)]
    public Task BecomeCopyUnderAnotherControllersControl() => Sweep(BecomeCopy, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = BecomeCopy)]
    public Task BecomeCopyAtThreeSeats() => Sweep(BecomeCopy, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = BecomeCopy)]
    public Task BecomeCopyAsATokenCopy() => Sweep(BecomeCopy, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Token)]
    public Task CreatureTokenUnderAnotherControllersControl() => Sweep(Token, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Token)]
    public Task CreatureTokenAtThreeSeats() => Sweep(Token, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Token)]
    public Task CreatureTokenAsATokenCopy() => Sweep(Token, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Token)]
    public Task EveryCreatureTokenCardWithTheCreationDoubled() => Proof.Sweep(Token, Variant.Plain, Replaced, output);

    [Trait("ReleaseCohortFiltered", "check")]
    /// <summary>CR 614.6, 616.1: a draw, a life gain, a scry or a surveil that is replaced is replaced once, and a milled card
    /// that goes to exile instead is exiled.</summary>
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Draw)]
    public Task EveryDrawCardWithTheDrawReplaced() => Proof.Sweep(Draw, Variant.Plain, Replaced, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = GainLife)]
    public Task EveryGainLifeCardWithTheGainReplaced() => Proof.Sweep(GainLife, Variant.Plain, Replaced, output);

    [Trait("ReleaseCohortFiltered", "check")]
    /// <summary>CR 113.7a, 400.7, 113.8: the source leaves, leaves and returns, or changes controller with the ability on the
    /// stack; the player who activated it gets what it says.</summary>
    [Theory]
    [InlineData("leave")]
    [InlineData("return")]
    [InlineData("control")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Draw)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = GainLife)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Scry)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Surveil)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Mill)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = EachMills)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = ReturnSelf)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = ReturnTarget)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Destroy)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = TapTarget)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = HoldTarget)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = UntapTarget)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Graveyard)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = HandEntry)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Exile)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = CountedGainLife)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = BecomeCopy)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Token)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "create-role")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = SimpleInstructionRows.PhaseOut)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "lose-life")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "opponent-damage")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "damage")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "regenerate")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = ExileCard)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = ExileByType)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "chosen-protection")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "change-colors")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "gain-type")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "animate-permanent")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = SimpleInstructionRows.AdditionalBlock)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = AttachSourceRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "exile-top-choose-play")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "named-exile-search")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = CoinActivationGame.Partition)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = GainControl)]
    public Task TheSourceChangesWithTheAbilityOnTheStack(string change) => ScenarioSweep.Run($"{change} the source",
        Family.PlayedCards(), Variant.Plain, (name, _) => Changed(name, change), output);

    /// <summary>CR 118.3, 734.1: each cost one short in turn. The ability is refused and nothing is paid.</summary>
    [Fact]
    public Task EveryCardShortOfEachCost() =>
        ScenarioSweep.Run("short of a cost", Family.PlayedCards(), Variant.Plain, Short, output);

    [Theory, InlineData("lose-life"), InlineData("opponent-damage"), InlineData("regenerate"), InlineData(ExileCard), InlineData(ExileByType),
        InlineData("chosen-protection"), InlineData("gain-type"), InlineData("animate-permanent"), InlineData(SimpleInstructionRows.AdditionalBlock), InlineData(AttachSourceRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "lose-life")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "opponent-damage")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "regenerate")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = ExileCard)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = ExileByType)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "chosen-protection")]
    [InlineData("change-colors")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "change-colors")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "gain-type")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "animate-permanent")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = SimpleInstructionRows.AdditionalBlock)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = AttachSourceRow.Partition)]
    [InlineData("create-role")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "create-role")]
    public Task SharedInstructionUnderAnotherController(string row) => Sweep(row, Variant.ControlChange);

    [Theory, InlineData("lose-life"), InlineData("opponent-damage"), InlineData("regenerate"), InlineData(ExileCard), InlineData(ExileByType),
        InlineData("chosen-protection"), InlineData("gain-type"), InlineData("animate-permanent"), InlineData(SimpleInstructionRows.AdditionalBlock), InlineData(AttachSourceRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "lose-life")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "opponent-damage")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "regenerate")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = ExileCard)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = ExileByType)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "chosen-protection")]
    [InlineData("change-colors")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "change-colors")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "gain-type")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "animate-permanent")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = SimpleInstructionRows.AdditionalBlock)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = AttachSourceRow.Partition)]
    [InlineData("create-role")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "create-role")]
    public Task SharedInstructionAtThreeSeats(string row) => Sweep(row, Variant.ThreeSeats);

    [Theory, InlineData("lose-life"), InlineData("opponent-damage"), InlineData("regenerate"), InlineData(ExileCard), InlineData(ExileByType),
        InlineData("chosen-protection"), InlineData("gain-type"), InlineData("animate-permanent"), InlineData(SimpleInstructionRows.AdditionalBlock), InlineData(AttachSourceRow.Partition)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "lose-life")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "opponent-damage")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "regenerate")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = ExileCard)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = ExileByType)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "chosen-protection")]
    [InlineData("change-colors")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "change-colors")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "gain-type")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "animate-permanent")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = SimpleInstructionRows.AdditionalBlock)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = AttachSourceRow.Partition)]
    [InlineData("create-role")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "create-role")]
    public Task SharedInstructionAsATokenCopy(string row) => Sweep(row, Variant.Copy);

    // CR 119.3, 614.1: the gain that follows the exile is doubled.
    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = ExileByType)]
    public Task EveryExileByTypeCardWithTheGainReplaced() => Proof.Sweep(ExileByType, Variant.Plain, GainDoubled, output);

    private static async Task GainDoubled(string name, Variant variant)
    {
        foreach (var line in LinesOf(name).Where(line => line.Contains("you gain 1 life", StringComparison.Ordinal)))
        {
            var (game, table, source) = Open(name, variant);
            using var opened = game;
            await ScenarioKit.PutReplacement(game, table.You, ScenarioKit.LifeGainReplacement);
            var run = new SimpleActivationGame(game, table.You, source, line);
            run.Arrange();
            var life = table.You.LifeTotal;
            (await run.ActivateAsync(run.Ability()!)).Should().BeTrue(line);
            await game.ResolveAsync();
            table.You.LifeTotal.Should().Be(life + 2, line);
            source.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1, line);
            game.Players.SelectMany(player => player.Zones.Exile.GetCards()).Should().ContainSingle(line);
        }
    }

    [Fact, ProvesFamily(FamilyId, Scenario.Replacement, Partition = "create-role")]
    public async Task ThePaidRoleIsCreatedTwiceAndOnlyTheNewestStays()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Parallel Lives");
        var source = game.Place(game.Alice, "Embereth Veteran");
        var host = game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1");
        var moves = game.Record<CardMovedEvent>();

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<IActivatedAbility>()), host));
        await game.ResolveAsync();

        var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.Card.Name == "Young Hero").ToArray();
        Assert.Equal(2, entries.Length);
        var remaining = Assert.Single(entries, move => move.Card.Zone == ZoneType.Battlefield);
        Assert.Same(host, Assert.IsAssignableFrom<Permanent>(remaining.Card).AttachedTo);
    }

    // CR 118.11, 614.6: Rest in Peace redirects the discard without stopping either part of the ability.
    [Fact, ProvesFamily(FamilyId, Scenario.Replacement, Partition = "change-colors")]
    public async Task TheMongrelChangesColorAndPowerWhenTheDiscardGoesToExile()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Rest in Peace");
        var mongrel = (Permanent)game.Place(game.Alice, "Wild Mongrel");
        var discard = game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(discard);
        InstructionGame.QueueColor(game, game.Alice);

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(mongrel.Abilities.OfType<IActivatedAbility>())));
        Assert.Equal(ZoneType.Exile, discard.Zone);
        await game.ResolveAsync();

        Assert.Equal([Majik.Core.ValueObjects.ManaColor.Red], CurrentCharacteristics.Colors(mongrel));
        Assert.Equal(3, mongrel.GetEffectivePower());
        Assert.Equal(3, mongrel.GetEffectiveToughness());
    }

    private Task Sweep(string partition, Variant variant) => Proof.Sweep(partition, variant, PlayCard, output);

    private static IEnumerable<string> LinesOf(string name) =>
        Family.LinesOf(name).Select(found => found.Text).Distinct();

    private static (TestGame, Table, Permanent) Open(string name, Variant variant)
    {
        var game = Table.New(variant);
        var table = Table.Of(game);
        // What the card's other lines do when it is sacrificed is their own games' (CR 603.2).
        OtherLines.SilenceOwnEvents(game);
        var source = variant == Variant.Copy ? PutCopy(game, table, name) : table.Put(name);
        if (source.AttachedTo is null && EnchantsLand(source))
            source.AttachTo((Permanent)game.Place(table.You, "Forest"));
        return (game, table, source);
    }

    // CR 303.4f: a token copy of an Aura enters only onto something it can enchant, so there is a creature for it.
    private static Permanent PutCopy(TestGame game, Table table, string name)
    {
        var staged = table.Stage(name);
        if (staged.HasSubtype(CardSubtype.Aura))
        {
            game.Place(table.You, EnchantsLand(staged) ? "Forest" : "Grizzly Bears");
        }
        var copy = table.TakeNow(staged);
        copy.ClearSummoningSickness();
        if (copy.IsTapped) copy.Untap();
        return copy;
    }

    private static bool EnchantsLand(Permanent aura) =>
        aura.Abilities.OfType<KeywordAbility>().Any(ability => ability.Keyword == "Enchant land");

    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        PlayCard(name, Family.LinesOf(name).Any(line => InstructionRows.Partitions(InstructionHost.Activation)
            .Contains(Family.PartitionOf(line.Reading))) ? Variant.Plain : Variant.ThreeSeats));

    internal static bool PlaysActivationRestriction(string name, int number) =>
        Family.LinesOf(name).Any(line => line.Line == number);

    internal static async Task PlayStolenRestriction(string name, string line)
    {
        await PlayCardLine(name, Variant.ControlChange, line, checkOffer: true);
        if (DelayedCombatActivationGame.Reads(line)) return;
        var printed = PrintedActivation.Of(line);
        if (!printed.TapsSource) return;

        var (game, table, source) = Open(name, Variant.ControlChange);
        using var opened = game;
        var run = new SimpleActivationGame(game, table.You, source, line);
        run.Arrange();
        await run.CheckSharedTapCostAsync();
    }

    private static async Task PlayCard(string name, Variant variant)
    {
        foreach (var line in LinesOf(name))
            await PlayCardLine(name, variant, line);
    }

    private static async Task PlayCoinActivation(string name, Variant variant, string line, string? change = null)
    {
        async Task<bool?> Call(CoinFace face)
        {
            var (game, table, source) = Open(name, variant);
            using var opened = game;
            return await CoinActivationGame.Play(game, table.You, source, line, face, change);
        }

        Assert.NotEqual(await Call(CoinFace.Heads), await Call(CoinFace.Tails));
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "mill-then-take")]
    public Task MillForHandUnderAnotherController() => Sweep("mill-then-take", Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "mill-then-take")]
    public async Task MillForHandAtFourSeats()
    {
        using var floor = TestGame.AtLeastSeats(4);
        await Sweep("mill-then-take", Variant.ThreeSeats);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = "mill-then-take")]
    public Task MillForHandOnCopiedPermanent() => Sweep("mill-then-take", Variant.Copy);

    // CR 113.7a, 400.7: the sacrificed source's ability still mills even if a new copy enters.
    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = "mill-then-take")]
    public Task MillForHandWithNewSourceOnBattlefield() =>
        Proof.Sweep("mill-then-take", Variant.Plain, (name, _) => Changed(name, "return"), output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Replacement, Partition = "mill-then-take")]
    public Task MillForHandStillFindsTheCardsInFaceUpExile() =>
        Proof.Sweep("mill-then-take", Variant.Plain, MillForHandWithReplacement, output);

    private static async Task MillForHandWithReplacement(string name, Variant variant)
    {
        foreach (var line in LinesOf(name).Where(line => PrintedActivation.Of(line).SharedInstruction?.MillPick == true))
        {
            var (game, table, source) = Open(name, variant);
            using var opened = game;
            var run = new SimpleActivationGame(game, table.You, source, line);
            run.Arrange();
            game.Place(table.Foe, "Leyline of the Void");
            game.Script(table.You).QueueFromRevealed((_, eligible) =>
            {
                Assert.NotEmpty(eligible);
                Assert.All(eligible, card => Assert.Equal(ZoneType.Exile, card.Zone));
                return eligible[0];
            });
            Assert.True(await run.ActivateAsync(run.Ability()!));
            await game.ResolveAsync();
            run.Check();
        }
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = CoinActivationGame.Partition)]
    public Task CoinFlipsUnderAnotherController() => Sweep(CoinActivationGame.Partition, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = CoinActivationGame.Partition)]
    public Task CoinFlipsAtThreeSeats() => Sweep(CoinActivationGame.Partition, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = CoinActivationGame.Partition)]
    public Task CoinFlipsAsACopy() => Sweep(CoinActivationGame.Partition, Variant.Copy);

    [Fact, ProvesFamily(FamilyId, Scenario.Replacement, Partition = CoinActivationGame.Partition)]
    public async Task SwindlerLifeGainCanBeDoubled()
    {
        var results = new List<bool?>();
        foreach (var call in new[] { CoinFace.Heads, CoinFace.Tails })
        {
            var (game, table, source) = Open("Tavern Swindler", Variant.Plain);
            using var opened = game;
            await ScenarioKit.PutReplacement(game, table.You, ScenarioKit.LifeGainReplacement);
            results.Add(await CoinActivationGame.Play(game, table.You, source,
                "{T}, Pay 3 life: Flip a coin. If you win the flip, you gain 6 life.", call, lifeMultiplier: 2));
        }
        Assert.Equal(1, results.Count(result => result == true));
    }

    private static async Task PlayCardLine(string name, Variant variant, string line, bool checkOffer = false)
    {
        if (CoinActivationGame.Reads(line))
        {
            await PlayCoinActivation(name, variant, line);
            return;
        }
        if (PermanentBanGame.IsDetain(line))
        {
            await PermanentBanGame.PlayDetain(name, line, variant);
            return;
        }
        var (game, table, source) = Open(name, variant);
        using var opened = game;
        if (DelayedCombatActivationGame.Reads(line))
        {
            var delayed = DelayedCombatActivationGame.AbilityFor(source, line);
            await DelayedCombatActivationGame.Play(game, table.You, source, line, delayed);
            return;
        }
        // A card's own "whenever you draw" line triggers on the activation's draw and asks for a target this game is
        // not about (Niv-Mizzet, the Firemind): it is answered with the source.
        game.Script(table.You).OtherTargets = _ => [source];
        var run = new SimpleActivationGame(game, table.You, source, line);
        run.Arrange();
        var ability = run.Ability();
        ability.Should().NotBeNull($"{name} has the ability its line prints");
        (await run.ActivateAsync(ability!, checkOffer: checkOffer)).Should().BeTrue(line);
        run.CheckPaid();
        await game.ResolveAsync();
        run.Check();
    }

    // CR 614.1, 705.2. A won flip's Treasure is doubled. The other coin instructions a card prints beside an ordinary
    // activation create nothing this doubles; the partition's own replacement game covers their life gain.
    private static async Task ReplacedCoin(string name, Variant variant, string line)
    {
        if (!line.EndsWith("create a Treasure token.", StringComparison.Ordinal)) return;
        var results = new List<bool?>();
        foreach (var call in new[] { CoinFace.Heads, CoinFace.Tails })
        {
            var (game, table, source) = Open(name, variant);
            using var opened = game;
            game.Place(table.You, "Doubling Season");
            results.Add(await CoinActivationGame.Play(game, table.You, source, line, call, tokenMultiplier: 2));
        }
        Assert.Equal(1, results.Count(result => result == true));
    }

    private static async Task Replaced(string name, Variant variant)
    {
        foreach (var line in LinesOf(name))
        {
            if (CoinActivationGame.Reads(line))
            {
                await ReplacedCoin(name, variant, line);
                continue;
            }

            var (game, table, source) = Open(name, variant);
            using var opened = game;
            var printed = PrintedActivation.Of(line);
            var mills = printed.Mill > 0 || printed.SharedInstruction is { } shared && MillInstructionGame.Read(shared.Words) is not null;
            // Each draw is replaced by nothing, once; the life gain is doubled and a look sees one more card, once
            // (CR 614.5); a milled card is exiled instead (CR 614.6).
            var replaced = 0;
            var removes = printed.Removal is not null;
            var countedLoss = printed.Counted?.LosesLife == true || printed.OpponentsLosePaidPower;
            if (printed.Draws > 0)
                game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
                    (intent, _) => intent.Player == table.You || printed.EachPlayerDraws,
                    (_, _) => { replaced++; return null; }));
            else if (countedLoss)
                game.Services.Replacements.Register(new LambdaReplacement<LifeLossIntent>(
                    (_, _) => true, (intent, _) => intent with { Amount = 2 * intent.Amount }));
            else if (printed.Life > 0 || printed.Counted is not null || printed.GainsPaidToughness)
                await ScenarioKit.PutReplacement(game, table.You, ScenarioKit.LifeGainReplacement);
            else if (printed.ReturnsSelf || printed.Returns is not null || printed.Tokens is not null
                || printed.PredefinedBatch is not null) { }
            else if (printed.Graveyard is not null)
                game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                    (intent, _) => intent.FromZone == ZoneType.Graveyard,
                    (intent, _) => { replaced++; return intent with { ToZone = ZoneType.Exile }; }));
            else if (printed.CommanderDestination is { } destination)
            {
                game.Script(table.You).QueueYesNo(false);
                game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                    (intent, _) => intent.FromZone == ZoneType.Command && intent.ToZone == destination,
                    (intent, _) => { replaced++; return intent with { ToZone = ZoneType.Exile }; }));
            }
            else if (printed.FromHand is not null)
            {
                // CR 614.6: an entry from the hand that goes to exile instead.
                game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
                {
                    if (move.FromZone == ZoneType.Hand && move.ToZone == ZoneType.Exile) replaced++;
                });
                game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                    (intent, _) => intent.FromZone == ZoneType.Hand && intent.ToZone == ZoneType.Battlefield,
                    (intent, _) => intent with { ToZone = ZoneType.Exile }));
            }
            else if (!mills && !removes)
                game.Services.Replacements.Register(new LambdaReplacement<LibraryActionIntent>(
                    (intent, _) => intent.AffectedPlayer == table.You,
                    (intent, _) => { replaced++; return intent with { Count = intent.Count + 1 }; }));
            var run = new SimpleActivationGame(game, table.You, source, line);
            run.Arrange();
            var looked = printed.Scry + printed.Surveil;
            (await run.ActivateAsync(run.Ability()!)).Should().BeTrue(line);
            if (printed.SharedInstruction?.Discarding is not null)
            {
                var discards = game.Record<DiscardedEvent>();
                game.Place(table.You, "Rest in Peace");
                await game.ResolveAsync();
                run.Check();
                Assert.NotEmpty(discards);
                Assert.All(discards, discard => Assert.Equal(ZoneType.Exile, discard.Card.Zone));
                continue;
            }
            // CR 614.6: a return to hand that goes to exile instead. After the costs, which may return permanents too.
            if (printed.Draws == 0 && printed.Life == 0 && (printed.ReturnsSelf || printed.Returns is not null))
                game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                    (intent, _) => intent.FromZone == ZoneType.Battlefield && intent.ToZone == ZoneType.Hand,
                    (intent, _) => { replaced++; return intent with { ToZone = ZoneType.Exile }; }));
            // CR 614.16: twice as many tokens. Placed after the costs, so that only the instruction meets it.
            if (printed.Tokens is not null || printed.PredefinedBatch is not null) game.Place(table.You, "Doubling Season");
            if (mills || printed.SharedInstruction is { SwitchesPowerAndToughness: true })
                game.Place(table.You, "Rest in Peace");
            // A destroyed permanent is exiled instead, and an exiled one goes to the graveyard (CR 614.6).
            if (printed.Removal is { } removal)
            {
                var (instead, to) = removal.Exiles ? (ZoneType.Graveyard, ZoneType.Exile) : (ZoneType.Exile, ZoneType.Graveyard);
                game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                    (intent, _) => intent.FromZone == ZoneType.Battlefield && intent.ToZone == to,
                    (intent, _) => { replaced++; return intent with { ToZone = instead }; }));
            }
            await game.ResolveAsync();
            var returns = printed.ReturnsSelf || printed.Returns is not null;
            var fromHand = printed.FromHand is not null;
            if (printed.Tokens is not null || printed.PredefinedBatch is not null)
            {
                run.Check(tokens: 2);
                continue;
            }
            replaced.Should().Be(printed.Graveyard is not null ? run.PickCount
                : printed.Draws > 0 ? printed.Draws * (printed.EachPlayerDraws ? game.Players.Count : 1)
                : removes ? run.Leaving
                : returns ? run.ReturnMoveCount
                : looked > 0 || fromHand || printed.CommanderDestination is not null ? 1 : 0);
            run.Check(draws: 0, life: countedLoss ? null : 2 * run.LifeGained, lossMultiplier: countedLoss ? 2 : 1, seen: looked > 0 ? looked + 1 : null, exiled: mills,
                redirected: removes || fromHand || printed.Graveyard is not null || printed.CommanderDestination is not null,
                returnedTo: returns ? ZoneType.Exile : ZoneType.Hand);
        }
    }

    // CR 122.1d, 614.6: the untap removes a stun counter instead.
    private static async Task Stunned(string name, Variant variant)
    {
        foreach (var line in LinesOf(name).Where(line => PrintedActivation.Of(line).Taps is { Untaps: true }))
        {
            var (game, table, source) = Open(name, variant);
            using var opened = game;
            var run = new SimpleActivationGame(game, table.You, source, line);
            run.Arrange();
            (await run.ActivateAsync(run.Ability()!)).Should().BeTrue(line);
            run.Chosen.Should().NotBeEmpty(line);
            using (game.Game.EnterScope())
                foreach (var permanent in run.Chosen) permanent.Counters.Add(CounterType.Stun, 1);
            await game.ResolveAsync();
            foreach (var permanent in run.Chosen)
            {
                permanent.IsTapped.Should().BeTrue(line);
                permanent.Counters.Count(CounterType.Stun).Should().Be(0, line);
            }
        }
    }

    private static async Task Changed(string name, string change)
    {
        foreach (var line in LinesOf(name))
        {
            if (CoinActivationGame.Reads(line))
            {
                await PlayCoinActivation(name, Variant.Plain, line, change);
                continue;
            }
            var (game, table, source) = Open(name, Variant.Plain);
            using var opened = game;
            if (DelayedCombatActivationGame.Reads(line))
            {
                await DelayedCombatActivationGame.Play(game, table.You, source, line,
                    DelayedCombatActivationGame.AbilityFor(source, line), onStack: () =>
                    {
                        if (!source.IsPresentOnBattlefield)
                        {
                            if (change == "return") game.Enter(table.You, source);
                            return;
                        }
                        if (change == "control") game.Services.Effects.Register(ControlEffects.Gain(source, table.Foe));
                        else
                        {
                            game.Leave(source, ZoneType.Graveyard);
                            if (change == "return") game.Enter(table.You, source);
                        }
                    });
                continue;
            }
            // As in PlayCard; after a return it is the new permanent that asks and is chosen.
            game.Script(table.You).OtherTargets = _ =>
                [table.You.Zones.Battlefield.CardsView.OfType<Permanent>().LastOrDefault(p => p.Name == name) is { } held ? held : table.Foe];
            var run = new SimpleActivationGame(game, table.You, source, line);
            run.Arrange();
            (await run.ActivateAsync(run.Ability()!)).Should().BeTrue(line);
            // A source paid as a cost is already gone; what comes back is another object (CR 400.7).
            if (run.Printed.SacrificesSource)
            {
                if (change != "return") { await game.ResolveAsync(); run.Check(); continue; }
                game.Place(table.You, name);
            }
            else if (change == "control")
            {
                game.Services.Effects.Register(ControlEffects.Gain(source, table.Foe));
                run.SourceChangedController(table.Foe);
            }
            else
            {
                run.RememberTurnChangeSourceBeforeDeparture();
                game.Leave(source, ZoneType.Graveyard);
                if (change == "return") game.Place(table.You, name);
            }

            run.ReadBatchSize();
            run.ObserveTurnChangeNow();
            run.ObserveGroupDamageNow();
            await game.ResolveAsync();
            foreach (var seat in game.Players)
                seat.HasLost.Should().BeFalse();
            run.CheckResolved(sourceLeft: change is "leave" or "return" && !run.Printed.SacrificesSource);
        }
    }

    private static bool SourceMayBe(string noun, string name)
    {
        var types = EmbeddedCardRepository.Shared.GetByName(name)!.TypeLine!.Split(' ');
        return noun.Split(' ').Any(word => word is "permanent" or "token" || types.Contains(word, StringComparer.OrdinalIgnoreCase));
    }

    private static async Task ShortOfManaForADelay(string name, Variant variant)
    {
        foreach (var line in LinesOf(name).Where(line => DelayedCombatActivationGame.Reads(line)
            && !DelayedCombatActivationGame.ReadsEquipment(line)))
        {
            var (game, table, source) = Open(name, variant);
            using var opened = game;
            await DelayedCombatActivationGame.Play(game, table.You, source, line,
                DelayedCombatActivationGame.AbilityFor(source, line), shortOfMana: true);
        }
    }

    private static async Task Short(string name, Variant variant)
    {
        await ShortOfManaForADelay(name, variant);
        foreach (var line in LinesOf(name).Where(line => !DelayedCombatActivationGame.Reads(line)))
        {
            if (CoinActivationGame.Reads(line))
            {
                foreach (var missing in new[] { "tap", "mana", "life" })
                {
                    var (coinGame, coinTable, coinSource) = Open(name, variant);
                    using var openedCoinGame = coinGame;
                    await CoinActivationGame.Play(coinGame, coinTable.You, coinSource, line, CoinFace.Heads, missing: missing);
                }
                continue;
            }
            var printed = PrintedActivation.Of(line);
            var shorts = new List<string>();
            // An activation that can pay zero is never short of mana (CR 107.3a).
            if (printed.Mana.Replace("{X}", "", StringComparison.Ordinal) is not ("" or "{0}")) shorts.Add("mana");
            if (printed.Noun is not null) shorts.Add("sacrifice");
            if (printed.TapsSource) shorts.Add("tapped");
            if (printed.Chosen is not null) shorts.Add("objects");
            if (printed.Removes is not null) shorts.Add("counters");
            foreach (var missing in shorts)
            {
                var (game, table, source) = Open(name, variant);
                using var opened = game;
                var run = new SimpleActivationGame(game, table.You, source, line);
                run.Arrange(withMana: missing != "mana", opposingHost: missing == "sacrifice");
                var ability = run.Ability()!;
                // A land that taps for mana would pay the cost itself.
                var spent = missing == "tapped" || missing == "mana" && source is Land;
                if (spent)
                {
                    // Tapping during setup is not a cost paid by the activation under test (CR 603.2).
                    game.Services.Triggers.AddAbilitySuppression(run, trigger => trigger is TriggeredAbility
                        { Definition.When: TriggerDef.BecomesTapped } && ReferenceEquals(trigger.Source, source));
                    source.Tap();
                    game.Services.Triggers.RemoveSourceSuppression(run);
                }
                if (missing == "counters")
                {
                    foreach (var (counter, held) in source.Counters.All.ToArray()) source.Counters.Remove(counter, held);
                }
                if (missing == "objects")
                {
                    // One object short of what the words count. A source the words name too may still make it up.
                    foreach (var card in run.Objects.Skip(Math.Max(0, printed.Chosen!.Count - 1)).Concat(run.Spare))
                        if (card.Zone == ZoneType.Hand) table.You.Zones.Hand.RemoveCard(card);
                        else game.Leave(card, ZoneType.Exile);
                    if (ability.Costs.All(cost => cost.CanPay(table.You))) continue;
                }

                if (missing is "mana" or "sacrifice")
                    foreach (var permanent in table.You.Zones.Battlefield.CardsView.OfType<Permanent>().ToArray())
                        if (permanent != source && permanent != source.AttachedTo) game.Leave(permanent, ZoneType.Exile);
                // CR 107.4f, 119.4: one life cannot pay for a Phyrexian mana symbol.
                if (missing == "mana" && ManaPayment.Symbols(printed.Mana).Any(symbol => symbol.EndsWith("/P", StringComparison.Ordinal)))
                    table.You.LifeTotal = 1;
                // CR 704.5f: keep a creature whose toughness used the removed resources alive.
                // The Anthem supplies neither mana, a Forest nor a counter.
                if (missing is "mana" or "sacrifice" or "counters"
                    && source.IsEffectivelyCreature() && source.GetEffectiveToughness() <= 0)
                    game.Place(table.You, "Glorious Anthem");
                // The source itself may be what the noun names ("a Beast"): then nothing is short. Its printed types say so,
                // so a price that wrongly takes the source is not excused.
                if (missing == "sacrifice" && !printed.Another && SourceMayBe(printed.Noun!, name)
                    && ability.Costs.Any(cost => cost.CanPay(table.You) is false) is false)
                    continue;

                var mana = table.You.ManaPool.Total;
                var life = table.You.LifeTotal;
                var battlefield = table.You.Zones.Battlefield.Count;
                var tapped = source.IsTapped;
                var stackBefore = game.Services.Stack.GetAll().ToArray();
                (await game.ActivateAsync(table.You, ability)).Should().BeFalse($"{line} is short of {missing}");
                game.Services.Stack.GetAll().Should().Equal(stackBefore);
                table.You.ManaPool.Total.Should().Be(mana);
                table.You.LifeTotal.Should().Be(life);
                table.You.Zones.Battlefield.Count.Should().Be(battlefield);
                source.IsTapped.Should().Be(tapped);
            }
        }
    }
}
