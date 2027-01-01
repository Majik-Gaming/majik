using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The cells of the rows of <see cref="InstructionSpellFamily"/> that play on a board (<see cref="BoardSpellGame"/>),
/// each a real game.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class InstructionRowProofTests(ITestOutputHelper output)
{
    private const string F = "line." + InstructionSpellFamily.FamilyName;
    private const string Counter = "counter";
    private const string GainLife = "gain-life";
    private const string DrawDiscard = "draw-discard";
    private const string ReturnToHand = "return-to-hand";
    private const string ReturnGroup = "return-group";
    private const string Tap = "tap";
    private const string Untap = "untap";
    private const string HoldUntap = "hold-untap";
    private const string BorrowCreature = "borrow-creature";
    private const string Regenerate = "regenerate";
    private const string ChosenProtection = "chosen-protection";
    private const string ChangeColors = "change-colors";
    private const string LifeLoss = "lose-life";
    private const string OpponentDamage = "opponent-damage";
    private const string Fog = "prevent-combat-damage";
    private const string TargetDraws = "target-draws";
    private const string ExileReturn = "exile-return";
    private const string TokenCopy = "token-copy";
    private const string HandEntry = "hand-entry";
    private const string DrawDiscardUnless = "draw-discard-unless";
    private const string TargetDiscards = "target-discards";
    private const string TurnChange = "turn-change";
    private const string EndTurn = "end-turn";
    private const string UntapGroup = "untap-group";

    private static readonly Lazy<HashSet<string>> ReleaseRows = new(() =>
    {
        var reader = new InstructionSpellFamily();
        return CardFilter.Current.Names.Select(EmbeddedCardRepository.Shared.GetByName).OfType<CardEntity>()
            .SelectMany(card => PrintedLines.Of(card).Select(line => reader.Read(card, line)))
            .OfType<LineReading>().Select(InstructionSpellFamily.PartitionOf).ToHashSet(StringComparer.Ordinal);
    });

    private static bool Runs(string row) => !CardFilter.Current.IsActive || ReleaseRows.Value.Contains(row);

    private static BoardSpellGame Game(string row) => (BoardSpellGame)SpellRowGame.For(row);

    private static Task Baseline(string row) => Runs(row) ? ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{row};{Game(row).Words}",
            row == OpponentDamage ? OpponentDamageSpellGame.Source : null)) : Task.CompletedTask;

    private Task Sweep(string row, Variant variant) => Runs(row)
        ? new InstructionSpellProof().Sweep(row, variant, (name, variant) => Game(row).PlayCard(name, variant), output)
        : Task.CompletedTask;

    private Task Countered(string row) => Runs(row)
        ? new InstructionSpellProof().Sweep(row, Variant.Plain, Game(row).CounteredThenCastAgain, output)
        : Task.CompletedTask;

    private Task RestInPeace(string row) => Runs(row) ? new InstructionSpellProof().Sweep(row, Variant.Plain,
        (name, variant) => Game(row).Play(name, variant, 2, restInPeace: true), output) : Task.CompletedTask;

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = ChangeColors)]
    public Task ChangeColors_Baseline() => Baseline(ChangeColors);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = ChangeColors)]
    public Task ChangeColors_ControlChange() => Sweep(ChangeColors, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = ChangeColors)]
    public Task ChangeColors_ThreeSeats() => Sweep(ChangeColors, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = ChangeColors)]
    public Task ChangeColors_Copy() => Sweep(ChangeColors, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = ChangeColors)]
    public Task ChangeColors_Countered() => Countered(ChangeColors);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = ChangeColors)]
    public Task ChangeColors_RestInPeace() => RestInPeace(ChangeColors);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = TurnChange)]
    public Task TurnChange_Baseline() => Baseline(TurnChange);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = TurnChange)]
    public Task TurnChange_ControlChange() => Sweep(TurnChange, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = TurnChange)]
    public Task TurnChange_ThreeSeats() => Sweep(TurnChange, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = TurnChange)]
    public Task TurnChange_Copy() => Sweep(TurnChange, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = TurnChange)]
    public Task TurnChange_Countered() => Countered(TurnChange);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = TurnChange)]
    public Task TurnChange_RestInPeace() => RestInPeace(TurnChange);
    [Theory, InlineData(LifeLoss), InlineData(OpponentDamage), InlineData(ChosenProtection), InlineData("animate-permanent")]
    [ProvesFamily(F, Scenario.Baseline, Partition = LifeLoss)]
    [ProvesFamily(F, Scenario.Baseline, Partition = OpponentDamage)]
    [ProvesFamily(F, Scenario.Baseline, Partition = ChosenProtection)]
    [ProvesFamily(F, Scenario.Baseline, Partition = "animate-permanent")]
    public Task SharedInstruction_Baseline(string row) => Baseline(row);

    [Theory, InlineData(LifeLoss), InlineData(OpponentDamage), InlineData(ChosenProtection), InlineData("animate-permanent")]
    [ProvesFamily(F, Scenario.ControlChange, Partition = LifeLoss)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = OpponentDamage)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = ChosenProtection)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = "animate-permanent")]
    public Task SharedInstruction_ControlChange(string row) => Sweep(row, Variant.ControlChange);

    [Theory, InlineData(LifeLoss), InlineData(OpponentDamage), InlineData(ChosenProtection), InlineData("animate-permanent")]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = LifeLoss)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = OpponentDamage)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = ChosenProtection)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = "animate-permanent")]
    public Task SharedInstruction_ThreeSeats(string row) => Sweep(row, Variant.ThreeSeats);

    [Theory, InlineData(LifeLoss), InlineData(OpponentDamage), InlineData(ChosenProtection), InlineData("animate-permanent")]
    [ProvesFamily(F, Scenario.Copy, Partition = LifeLoss)]
    [ProvesFamily(F, Scenario.Copy, Partition = OpponentDamage)]
    [ProvesFamily(F, Scenario.Copy, Partition = ChosenProtection)]
    [ProvesFamily(F, Scenario.Copy, Partition = "animate-permanent")]
    public Task SharedInstruction_Copy(string row) => Sweep(row, Variant.Copy);

    [Theory, InlineData(LifeLoss), InlineData(OpponentDamage), InlineData(ChosenProtection), InlineData("animate-permanent")]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = LifeLoss)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = OpponentDamage)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = ChosenProtection)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = "animate-permanent")]
    public Task SharedInstruction_Countered(string row) => Countered(row);

    [Theory, InlineData(LifeLoss), InlineData(OpponentDamage), InlineData(ChosenProtection), InlineData("animate-permanent")]
    [ProvesFamily(F, Scenario.Replacement, Partition = LifeLoss)]
    [ProvesFamily(F, Scenario.Replacement, Partition = OpponentDamage)]
    [ProvesFamily(F, Scenario.Replacement, Partition = ChosenProtection)]
    [ProvesFamily(F, Scenario.Replacement, Partition = "animate-permanent")]
    public Task SharedInstruction_RestInPeace(string row) => RestInPeace(row);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = Counter)]
    public Task Counter_Baseline() => Baseline(Counter);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = Counter)]
    public Task Counter_ControlChange() => Sweep(Counter, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = Counter)]
    public Task Counter_ThreeSeats() => Sweep(Counter, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = Counter)]
    public Task Counter_Copy() => Sweep(Counter, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = Counter)]
    public Task Counter_Countered() => Countered(Counter);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = Counter)]
    public Task Counter_RestInPeace() => RestInPeace(Counter);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = HandEntry)]
    public Task HandEntry_Baseline() => Baseline(HandEntry);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = HandEntry)]
    public Task HandEntry_ControlChange() => Sweep(HandEntry, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = HandEntry)]
    public Task HandEntry_ThreeSeats() => Sweep(HandEntry, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = HandEntry)]
    public Task HandEntry_Copy() => Sweep(HandEntry, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = HandEntry)]
    public Task HandEntry_Countered() => Countered(HandEntry);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = HandEntry)]
    public Task HandEntry_RestInPeace() => RestInPeace(HandEntry);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = GainLife)]
    public Task GainLife_Baseline() => Baseline(GainLife);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = GainLife)]
    public Task GainLife_ControlChange() => Sweep(GainLife, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = GainLife)]
    public Task GainLife_ThreeSeats() => Sweep(GainLife, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = GainLife)]
    public Task GainLife_Copy() => Sweep(GainLife, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = GainLife)]
    public Task GainLife_Countered() => Countered(GainLife);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = GainLife)]
    public Task GainLife_RestInPeace() => RestInPeace(GainLife);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = DrawDiscard)]
    public Task DrawDiscard_Baseline() => Baseline(DrawDiscard);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = DrawDiscard)]
    public Task DrawDiscard_ControlChange() => Sweep(DrawDiscard, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = DrawDiscard)]
    public Task DrawDiscard_ThreeSeats() => Sweep(DrawDiscard, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = DrawDiscard)]
    public Task DrawDiscard_Copy() => Sweep(DrawDiscard, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = DrawDiscard)]
    public Task DrawDiscard_Countered() => Countered(DrawDiscard);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = DrawDiscard)]
    public Task DrawDiscard_RestInPeace() => RestInPeace(DrawDiscard);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = ReturnToHand)]
    public Task ReturnToHand_Baseline() => Baseline(ReturnToHand);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = ReturnToHand)]
    public Task ReturnToHand_ControlChange() => Sweep(ReturnToHand, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = ReturnToHand)]
    public Task ReturnToHand_ThreeSeats() => Sweep(ReturnToHand, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = ReturnToHand)]
    public Task ReturnToHand_Copy() => Sweep(ReturnToHand, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = ReturnToHand)]
    public Task ReturnToHand_Countered() => Countered(ReturnToHand);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = ReturnToHand)]
    public Task ReturnToHand_RestInPeace() => RestInPeace(ReturnToHand);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = ReturnGroup)]
    public Task ReturnGroup_Baseline() => Baseline(ReturnGroup);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = ReturnGroup)]
    public Task ReturnGroup_ControlChange() => Sweep(ReturnGroup, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = ReturnGroup)]
    public Task ReturnGroup_ThreeSeats() => Sweep(ReturnGroup, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = ReturnGroup)]
    public Task ReturnGroup_Copy() => Sweep(ReturnGroup, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = ReturnGroup)]
    public Task ReturnGroup_Countered() => Countered(ReturnGroup);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = ReturnGroup)]
    public Task ReturnGroup_RestInPeace() => RestInPeace(ReturnGroup);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = Tap)]
    public Task Tap_Baseline() => Baseline(Tap);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = Tap)]
    public Task Tap_ControlChange() => Sweep(Tap, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = Tap)]
    public Task Tap_ThreeSeats() => Sweep(Tap, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = Tap)]
    public Task Tap_Copy() => Sweep(Tap, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = Tap)]
    public Task Tap_Countered() => Countered(Tap);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = Tap)]
    public Task Tap_RestInPeace() => RestInPeace(Tap);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = BorrowCreature)]
    public Task BorrowCreature_Baseline() => Baseline(BorrowCreature);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = BorrowCreature)]
    public Task BorrowCreature_ControlChange() => Sweep(BorrowCreature, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = BorrowCreature)]
    public Task BorrowCreature_ThreeSeats() => Sweep(BorrowCreature, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = BorrowCreature)]
    public Task BorrowCreature_Copy() => Sweep(BorrowCreature, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = BorrowCreature)]
    public Task BorrowCreature_Countered() => Countered(BorrowCreature);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = BorrowCreature)]
    public Task BorrowCreature_RestInPeace() => RestInPeace(BorrowCreature);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = HoldUntap)]
    public Task HoldUntap_Baseline() => Baseline(HoldUntap);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = HoldUntap)]
    public Task HoldUntap_ControlChange() => Sweep(HoldUntap, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = HoldUntap)]
    public Task HoldUntap_ThreeSeats() => Sweep(HoldUntap, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = HoldUntap)]
    public Task HoldUntap_Copy() => Sweep(HoldUntap, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = HoldUntap)]
    public Task HoldUntap_Countered() => Countered(HoldUntap);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = HoldUntap)]
    public Task HoldUntap_RestInPeace() => RestInPeace(HoldUntap);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = Untap)]
    public Task Untap_Baseline() => Baseline(Untap);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = Untap)]
    public Task Untap_ControlChange() => Sweep(Untap, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = Untap)]
    public Task Untap_ThreeSeats() => Sweep(Untap, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = Untap)]
    public Task Untap_Copy() => Sweep(Untap, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = Untap)]
    public Task Untap_Countered() => Countered(Untap);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = Untap)]
    public Task Untap_RestInPeace() => RestInPeace(Untap);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = Regenerate)]
    public Task Regenerate_Baseline() => Baseline(Regenerate);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = Regenerate)]
    public Task Regenerate_ControlChange() => Sweep(Regenerate, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = Regenerate)]
    public Task Regenerate_ThreeSeats() => Sweep(Regenerate, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = Regenerate)]
    public Task Regenerate_Copy() => Sweep(Regenerate, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = Regenerate)]
    public Task Regenerate_Countered() => Countered(Regenerate);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = Regenerate)]
    public Task Regenerate_RestInPeace() => RestInPeace(Regenerate);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = Fog)]
    public Task Fog_Baseline() => Baseline(Fog);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = Fog)]
    public Task Fog_ControlChange() => Sweep(Fog, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = Fog)]
    public Task Fog_ThreeSeats() => Sweep(Fog, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = Fog)]
    public Task Fog_Copy() => Sweep(Fog, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = Fog)]
    public Task Fog_Countered() => Countered(Fog);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = Fog)]
    public Task Fog_RestInPeace() => RestInPeace(Fog);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = TargetDraws)]
    public Task TargetDraws_Baseline() => Baseline(TargetDraws);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = TargetDraws)]
    public Task TargetDraws_ControlChange() => Sweep(TargetDraws, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = TargetDraws)]
    public Task TargetDraws_ThreeSeats() => Sweep(TargetDraws, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = TargetDraws)]
    public Task TargetDraws_Copy() => Sweep(TargetDraws, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = TargetDraws)]
    public Task TargetDraws_Countered() => Countered(TargetDraws);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = TargetDraws)]
    public Task TargetDraws_RestInPeace() => RestInPeace(TargetDraws);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = ExileReturn)]
    public Task ExileReturn_Baseline() => Baseline(ExileReturn);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = ExileReturn)]
    public Task ExileReturn_ControlChange() => Sweep(ExileReturn, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = ExileReturn)]
    public Task ExileReturn_ThreeSeats() => Sweep(ExileReturn, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = ExileReturn)]
    public Task ExileReturn_Copy() => Sweep(ExileReturn, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = ExileReturn)]
    public Task ExileReturn_Countered() => Countered(ExileReturn);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = ExileReturn)]
    public Task ExileReturn_RestInPeace() => RestInPeace(ExileReturn);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = TokenCopy)]
    public Task TokenCopy_Baseline() => Baseline(TokenCopy);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = TokenCopy)]
    public Task TokenCopy_ControlChange() => Sweep(TokenCopy, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = TokenCopy)]
    public Task TokenCopy_ThreeSeats() => Sweep(TokenCopy, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = TokenCopy)]
    public Task TokenCopy_Copy() => Sweep(TokenCopy, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = TokenCopy)]
    public Task TokenCopy_Countered() => Countered(TokenCopy);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = TokenCopy)]
    public Task TokenCopy_RestInPeace() => RestInPeace(TokenCopy);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = DrawDiscardUnless)]
    public Task DrawDiscardUnless_Baseline() => Baseline(DrawDiscardUnless);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = DrawDiscardUnless)]
    public Task DrawDiscardUnless_ControlChange() => Sweep(DrawDiscardUnless, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = DrawDiscardUnless)]
    public Task DrawDiscardUnless_ThreeSeats() => Sweep(DrawDiscardUnless, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = DrawDiscardUnless)]
    public Task DrawDiscardUnless_Copy() => Sweep(DrawDiscardUnless, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = DrawDiscardUnless)]
    public Task DrawDiscardUnless_Countered() => Countered(DrawDiscardUnless);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = DrawDiscardUnless)]
    public Task DrawDiscardUnless_RestInPeace() => RestInPeace(DrawDiscardUnless);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = TargetDiscards)]
    public Task TargetDiscards_Baseline() => Baseline(TargetDiscards);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = TargetDiscards)]
    public Task TargetDiscards_ControlChange() => Sweep(TargetDiscards, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = TargetDiscards)]
    public Task TargetDiscards_ThreeSeats() => Sweep(TargetDiscards, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = TargetDiscards)]
    public Task TargetDiscards_Copy() => Sweep(TargetDiscards, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = TargetDiscards)]
    public Task TargetDiscards_Countered() => Countered(TargetDiscards);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = TargetDiscards)]
    public Task TargetDiscards_RestInPeace() => RestInPeace(TargetDiscards);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = EndTurn)]
    public Task EndTurn_Baseline() => Baseline(EndTurn);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = EndTurn)]
    public Task EndTurn_ControlChange() => Sweep(EndTurn, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = EndTurn)]
    public Task EndTurn_ThreeSeats() => Sweep(EndTurn, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = EndTurn)]
    public Task EndTurn_Copy() => Sweep(EndTurn, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = EndTurn)]
    public Task EndTurn_Countered() => Countered(EndTurn);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = EndTurn)]
    public Task EndTurn_RestInPeace() => RestInPeace(EndTurn);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = UntapGroup)]
    public Task UntapGroup_Baseline() => Baseline(UntapGroup);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = UntapGroup)]
    public Task UntapGroup_ControlChange() => Sweep(UntapGroup, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = UntapGroup)]
    public Task UntapGroup_ThreeSeats() => Sweep(UntapGroup, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = UntapGroup)]
    public Task UntapGroup_Copy() => Sweep(UntapGroup, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = UntapGroup)]
    public Task UntapGroup_Countered() => Countered(UntapGroup);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = UntapGroup)]
    public Task UntapGroup_RestInPeace() => RestInPeace(UntapGroup);
}
