using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class SacrificeReturnFromGraveyardProofTests(ITestOutputHelper output)
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = SacrificeReturnFromGraveyardSpellGame.Partition;

    private static BoardSpellGame Game => (BoardSpellGame)SpellRowGame.For(Row);

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Row)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Row};{Game.Words}"));

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Row)]
    public Task AnotherPlayersSpellCard() => Sweep(Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Row)]
    public Task ThreeSeats() => Sweep(Variant.ThreeSeats);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Row)]
    public Task ACopyOffersItsControllerThePayment() => Sweep(Variant.Copy);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Row)]
    public Task CounteredBeforeTheOffer() =>
        new InstructionSpellProof().Sweep(Row, Variant.Plain, Game.CounteredThenCastAgain, output);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Row)]
    public Task PaymentRedirected() => SacrificeReturnFromGraveyardInAGameTests.RedirectedPayment(4);

    private Task Sweep(Variant variant) =>
        new InstructionSpellProof().Sweep(Row, variant, (name, scenario) => Game.PlayCard(name, scenario), output);
}
