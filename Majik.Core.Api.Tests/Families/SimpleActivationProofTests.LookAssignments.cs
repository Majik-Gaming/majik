using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string Assignments = "look-assignments";

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(20)]
    public async Task ThePodiumReadingUsesTheAnnouncedX(int x)
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Heroes' Podium")!;
        var line = PrintedLines.Of(row).Single(printed => printed.Text.StartsWith("{X}, {T}:", StringComparison.Ordinal));
        var family = new SimpleActivationFamily();
        var reading = Assert.IsType<LineReading>(family.Read(row, line));
        using var game = new TestGame();
        var definition = CardDefinition.Artifact(row.Name, "{5}").WithAbility(family.From(reading)!).Build();
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        var run = new SimpleActivationGame(game, game.Alice, source, line.Text, announcedX: x);
        run.Arrange();
        if (x == 20) Assert.True(game.Alice.Zones.Library.Count < x);
        Assert.True(await run.ActivateAsync(run.Ability()!));
        await game.ResolveAsync();
        run.Check();
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Baseline, Partition = Assignments)]
    public Task AssignmentsOffersThePrintedNumber() => Sweep(Assignments, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Assignments)]
    public Task AssignmentsAtThreeSeats() => Sweep(Assignments, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Assignments)]
    public Task AssignmentsUsesTheActivatingPlayersLibrary() => Sweep(Assignments, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = Assignments)]
    public Task CopiedSourceCanChooseTheKeptCards() => Sweep(Assignments, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Assignments)]
    public Task AssignmentsAfterSacrificingTheSource() => Sweep(Assignments, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Replacement, Partition = Assignments)]
    public Task AssignmentsUsesTheGraveyardReplacement() => Proof.Sweep(Assignments, Variant.Plain, async (name, variant) =>
    {
        foreach (var line in LinesOf(name).Where(line => LookAssignmentsObserver.Reads(line)))
        {
            var (game, table, source) = Open(name, variant);
            using var opened = game;
            await ScenarioKit.PutReplacement(game, table.You, ScenarioKit.GraveyardReplacement);
            var run = new SimpleActivationGame(game, table.You, source, line);
            run.Arrange();
            Assert.True(await run.ActivateAsync(run.Ability()!));
            await game.ResolveAsync();
            run.Check(redirected: true);
        }
    }, output);
}
