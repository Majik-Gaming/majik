using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardData;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ShuffleRedrawInAGameTests
{
    private const string Words = "Each player shuffles their hand and graveyard into their library, then draws seven cards.";
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = "shuffle-redraw";

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Row)]
    public async Task ThePrintedInstructionShufflesAndDraws()
    {
        var echo = EmbeddedCardRepository.Shared.GetByName("Echo of Eons")!;
        var reading = Assert.IsType<LineReading>(new InstructionSpellFamily().Read(echo, Words));
        await ProofRunner.For(new InstructionSpellProof()).Baseline(reading);
    }
}
