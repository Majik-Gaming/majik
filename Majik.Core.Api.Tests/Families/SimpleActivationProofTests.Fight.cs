using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string Fight = SimpleInstructionRows.Fight;

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Fight)]
    public Task TargetedFightPaysThePrintedCost() => Sweep(Fight, Variant.Plain);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Fight)]
    public Task TargetedFightReadsTheActivatorsSide() => Sweep(Fight, Variant.ControlChange);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Fight)]
    public Task TargetedFightWorksAtThreeSeats() => Sweep(Fight, Variant.ThreeSeats);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Fight)]
    public Task TargetedFightCanBeActivatedFromACopy() => Sweep(Fight, Variant.Copy);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Fight)]
    public Task TargetedFightStillWorksAfterTheSourceLeaves() =>
        Proof.Sweep(Fight, Variant.Plain, (name, _) => Changed(name, "leave"), output);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Fight)]
    public Task TargetedFightCanPreventOneDirectionOfDamage() =>
        Proof.Sweep(Fight, Variant.Plain, PlayPreventedFight, output);

    private static async Task PlayPreventedFight(string name, Variant variant)
    {
        foreach (var line in LinesOf(name).Where(line => PrintedActivation.Of(line).Fights))
        {
            var (game, table, source) = Open(name, variant);
            using var opened = game;
            var run = new SimpleActivationGame(game, table.You, source, line);
            run.Arrange();
            var ability = Assert.IsType<Majik.Core.Abilities.ActivatedAbility>(run.Ability());
            Assert.True(await run.ActivateAsync(ability));
            run.PreventFightDamage();
            await game.ResolveAsync();
            run.Check(redirected: true);
        }
    }
}
