using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class DiscardReflexiveSpellProofTests(ITestOutputHelper output)
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = DiscardReflexiveSpellRow.Key;
    private static BoardSpellGame Game => (BoardSpellGame)SpellRowGame.For(Row);

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Row)]
    public Task TheDiscardMakesItsOwnDamageTrigger() =>
        ProofRunner.For(new InstructionSpellProof()).Baseline(new LineReading(InstructionSpellFamily.FamilyName,
            $"{Row};{Game.Words}", Self: "Instruction Fixture"));

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Row)]
    public Task TheTriggerBelongsToTheCaster() => Sweep(Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Row)]
    public Task TheTriggerCanTargetAcrossTheTable() => Sweep(Variant.ThreeSeats);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Row)]
    public Task EachCopyDiscardsAndTriggersForItsController() => Sweep(Variant.Copy);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Row)]
    public Task DamageAfterTheSpellLeavesTheStackUsesItsSource() =>
        new InstructionSpellProof().Sweep(Row, Variant.Plain, Game.CounteredThenCastAgain, output);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Row)]
    public Task ExilingTheDiscardedCardDoesNotPreventTheTrigger() =>
        new InstructionSpellProof().Sweep(Row, Variant.Plain, (name, variant) => Game.Play(name, variant, 2, restInPeace: true), output);


    private Task Sweep(Variant variant) =>
        new InstructionSpellProof().Sweep(Row, variant, (name, form) => Game.PlayCard(name, form), output);
}
