using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The cells of the rows of <see cref="InstructionSpellFamily"/> that make other players draw, each a real game.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class PlayersDrawRowProofTests(ITestOutputHelper output)
{
    private const string F = "line." + InstructionSpellFamily.FamilyName;
    private const string EachDraws = "each-draws";
    private const string OpponentDraws = "opponent-draws";
    private const string YouAndOpponentDraw = "you-and-opponent-draw";
    private const string CountedForDrawer = "counted-for-drawer";

    private static BoardSpellGame Game(string row) => (BoardSpellGame)SpellRowGame.For(row);

    private static Task Baseline(string row) => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{row};{Game(row).Words}"));

    private Task Sweep(string row, Variant variant) => new InstructionSpellProof().Sweep(row, variant, (name, variant) => Game(row).PlayCard(name, variant), output);

    private Task Countered(string row) =>
        new InstructionSpellProof().Sweep(row, Variant.Plain, Game(row).CounteredThenCastAgain, output);

    private Task RestInPeace(string row) => new InstructionSpellProof().Sweep(row, Variant.Plain,
        (name, variant) => Game(row).Play(name, variant, 2, restInPeace: true), output);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = EachDraws)]
    public Task EachDraws_Baseline() => Baseline(EachDraws);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = EachDraws)]
    public Task EachDraws_ControlChange() => Sweep(EachDraws, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = EachDraws)]
    public Task EachDraws_ThreeSeats() => Sweep(EachDraws, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = EachDraws)]
    public Task EachDraws_Copy() => Sweep(EachDraws, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = EachDraws)]
    public Task EachDraws_Countered() => Countered(EachDraws);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = EachDraws)]
    public Task EachDraws_RestInPeace() => RestInPeace(EachDraws);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = OpponentDraws)]
    public Task OpponentDraws_Baseline() => Baseline(OpponentDraws);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = OpponentDraws)]
    public Task OpponentDraws_ControlChange() => Sweep(OpponentDraws, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = OpponentDraws)]
    public Task OpponentDraws_ThreeSeats() => Sweep(OpponentDraws, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = OpponentDraws)]
    public Task OpponentDraws_Copy() => Sweep(OpponentDraws, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = OpponentDraws)]
    public Task OpponentDraws_Countered() => Countered(OpponentDraws);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = OpponentDraws)]
    public Task OpponentDraws_RestInPeace() => RestInPeace(OpponentDraws);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = YouAndOpponentDraw)]
    public Task YouAndOpponentDraw_Baseline() => Baseline(YouAndOpponentDraw);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = YouAndOpponentDraw)]
    public Task YouAndOpponentDraw_ControlChange() => Sweep(YouAndOpponentDraw, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = YouAndOpponentDraw)]
    public Task YouAndOpponentDraw_ThreeSeats() => Sweep(YouAndOpponentDraw, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = YouAndOpponentDraw)]
    public Task YouAndOpponentDraw_Copy() => Sweep(YouAndOpponentDraw, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = YouAndOpponentDraw)]
    public Task YouAndOpponentDraw_Countered() => Countered(YouAndOpponentDraw);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = YouAndOpponentDraw)]
    public Task YouAndOpponentDraw_RestInPeace() => RestInPeace(YouAndOpponentDraw);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = CountedForDrawer)]
    public Task CountedForDrawer_Baseline() => Baseline(CountedForDrawer);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = CountedForDrawer)]
    public Task CountedForDrawer_ControlChange() => Sweep(CountedForDrawer, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = CountedForDrawer)]
    public Task CountedForDrawer_ThreeSeats() => Sweep(CountedForDrawer, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = CountedForDrawer)]
    public Task CountedForDrawer_Copy() => Sweep(CountedForDrawer, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = CountedForDrawer)]
    public Task CountedForDrawer_Countered() => Countered(CountedForDrawer);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = CountedForDrawer)]
    public Task CountedForDrawer_RestInPeace() => RestInPeace(CountedForDrawer);
}
