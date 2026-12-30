using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of <see cref="PumpActivationFamily"/>: every reading on the fixture board, and each claimed card as
/// printed, under a changed controller, at three seats and as a copy.</summary>
[Trait("Category", "Guard")]
[PlaysFamily(PumpActivationFamily.FamilyName)]
public sealed partial class PumpActivationProofTests(ITestOutputHelper output)
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayCard(name, Variant.Plain));

    private const string FamilyId = "line." + PumpActivationFamily.FamilyName;
    private const string Self = PumpActivationFamily.Self;
    private const string Target = PumpActivationFamily.Target;
    private const string Group = PumpActivationFamily.Group;
    private const string Chosen = PumpActivationFamily.Chosen;
    private static readonly PumpActivationFamily Family = new();
    private static readonly PumpActivationProof Proof = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Cards() => Family.Cards();

    // A card with its own definition is this family's only where that definition holds the frame the line reads as; the
    // others keep the proofs of their own ability.
    public static bool Plays(CardEntity card, PrintedLine line) =>
        !EmbeddedCardRepository.HasFactory(card.Name)
        || Family.Read(card, line) is { } reading && NamedCardFactory.DeclaredDefinitionOf(card.Name) is { } definition
            && definition.Faces[0].Abilities.Contains(PumpActivationFamily.From(reading)!);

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
            Family.Uncite(Family.Cite(reading!), card).Should().Be(reading, card.Name);
            Family.Cite(reading!).Should().NotContain(",", "records separate citations with commas");
        }

        output.WriteLine($"{hits.Length} lines on {hits.Select(h => h.Card.Name).Distinct().Count()} cards");
    }

    [Theory]
    [InlineData("{G}: This creature gets +1/+1 until end of turn. Draw a card.")]
    [InlineData("{G}: This creature gets +1/+1 until your next turn.")]
    [InlineData("{G}: This creature gets +1/+1 until end of turn. Activate only if your library has an odd number of cards.")]
    [InlineData("{X}: Creatures you control get +1/+1 until end of turn.")]
    [InlineData("{G}: Creatures you control get +X/+X until end of turn.")]
    [InlineData("{G}: Up to one target creature gets +1/+1 until end of turn.")]
    [InlineData("{G}: Attacking creatures get +1/+0 until end of turn.")]
    [InlineData("{G}: Enchanted creature gets +1/+1 until end of turn.")]
    [InlineData("{G}: Target creature gains protection from red until end of turn.")]
    [InlineData("{G}: Target creature gains prowess until end of turn.")]
    [InlineData("{G}: Target creature gains flying until end of turn and can't block.")]
    [InlineData("{G}, Sacrifice this creature: This creature gets +1/+1 until end of turn.")]
    [InlineData("{G}, Sacrifice two creatures: Creatures you control get +1/+1 until end of turn.")]
    [InlineData("{G}, Tap two untapped creatures you control: Creatures you control get +1/+1 until end of turn.")]
    public void NeighboringLinesAreNotRead(string text) =>
        Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Creature", OracleText = text }, text).Should().BeNull();

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Self)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Target)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Group)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Chosen)]
    public async Task EveryDistinctReadingPaysItsCostAndChangesWhatItNames()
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

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task NamedCard(string card) => PlayCard(card, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Self)]
    public Task SelfUnderAnotherControllersControl() => Sweep(Self, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Target)]
    public Task TargetUnderAnotherControllersControl() => Sweep(Target, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Group)]
    public Task GroupUnderAnotherControllersControl() => Sweep(Group, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Chosen)]
    public Task ChosenCreatureUnderAnotherControllersControl() => Sweep(Chosen, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Self)]
    public Task SelfAtThreeSeats() => Sweep(Self, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Target)]
    public Task TargetAtThreeSeats() => Sweep(Target, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Group)]
    public Task GroupAtThreeSeats() => Sweep(Group, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Chosen)]
    public Task ChosenCreatureAtThreeSeats() => Sweep(Chosen, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Self)]
    public Task SelfAsATokenCopy() => Sweep(Self, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Target)]
    public Task TargetAsATokenCopy() => Sweep(Target, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Group)]
    public Task GroupAsATokenCopy() => Sweep(Group, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Chosen)]
    public Task ChosenCreatureAsATokenCopy() => Sweep(Chosen, Variant.Copy);

    private Task Sweep(string partition, Variant variant) => Proof.Sweep(partition, variant, PlayCard, output);

    private static async Task PlayCard(string name, Variant variant)
    {
        foreach (var (reading, text) in Family.LinesOf(name).Select(line => (line.Reading, line.Text)).Distinct())
        {
            using var game = Table.New(variant, ScenarioKit.Library);
            var table = Table.Of(game);
            var frame = PumpActivationFamily.From(reading)!;
            var chooses = TurnChangeRows.Of(frame.Effect)?.Who is Affected.Linked;
            Permanent? chosen = null;
            // The creature is chosen as the source enters (CR 614.12), by whoever controls it then; a copy enters anew and
            // its controller chooses again (CR 707.2). A taken source keeps the choice made under its owner.
            if (chooses)
            {
                PumpBoard.Set(game, table.You, table.Foe);
                chosen = PumpBoard.ScriptChoice(game, table.Owner);
                if (variant == Variant.Copy) chosen = PumpBoard.ScriptChoice(game, table.You);
            }

            var source = chooses ? Entered(game, table, name) : table.Put(name);
            // No fixed change to read off the definition: the amounts are read from the printed words.
            if (TurnChangeRows.Of(frame.Effect) is null)
            {
                await PlayAnnouncedX(game, table.You, table.Foe, source, Ability(source, frame), frame, text);
                continue;
            }
            if (!chooses) PumpBoard.Set(game, table.You, table.Foe);
            var run = new PumpGame(game, table.You, source, frame, chosen);
            run.PreparePayment();
            await run.ActivateAsync(Ability(source, frame));
            run.Check();
        }
    }

    // A real move from hand, which asks the as-enters choice (CR 614.12); then the card is taken or copied.
    private static Permanent Entered(TestGame game, Table table, string name)
    {
        var card = (Permanent)game.Enter(table.Owner, name);
        card.ClearSummoningSickness();
        return ReferenceEquals(table.Owner, table.You) && table.Variant != Variant.Copy ? card : table.TakeNow(card);
    }

    internal static ActivatedAbility Ability(Permanent source, ActivatedAbilityDef frame) =>
        source.Abilities.OfType<ActivatedAbility>()
            .Where(a => a.Definition is ActivatedAbilityDef installed && (installed with { SourceParagraph = null }) == frame)
            .Should().NotBeEmpty($"{source.Name} has the ability its line prints").And.Subject.First();
}
