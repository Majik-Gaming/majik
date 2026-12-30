using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class PermanentRiderCostTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void AnUnrelatedSequenceAllocatesNothingAndEachCandidateIsReadOnce(int size)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var context = game.Context(game.Alice);
        var opponents = Enumerable.Range(0, size).Select(_ => game.Place(game.Bob, "Grizzly Bears")).ToArray();
        var unrelated = Read("Draw a card. You gain 2 life.");
        var joined = Read("Put a +1/+1 counter on target creature and untap it.");
        var fingerprint = Fingerprint();
        var reads = 0;
        IEnumerable<object> Candidates()
        {
            foreach (var card in opponents)
            {
                reads++;
                yield return card;
            }
        }

        bool found = true;
        var emptyBytes = AllocationMeasurement.MeasureBytes(() => { found = InstructionWorth.JudgesBoundTarget(unrelated); })
            .AtMost(0);
        Assert.False(found);
        Assert.Equal(0, reads);
        Assert.Equal(fingerprint, Fingerprint());

        Assert.True(InstructionWorth.JudgesBoundTarget(joined));
        var search = AllocationMeasurement.MeasureBytes(() =>
        {
            found = InstructionWorth.BoundTargetHasValue(joined, context, Candidates(), optional: false);
        }, () => reads = 0).ObservedBytes;
        Assert.False(found);
        Assert.Equal(size, reads);
        Assert.Equal(fingerprint, Fingerprint());
        output.WriteLine($"Candidates {size}, unrelated {emptyBytes} B, bound choice {search} B and {reads} reads.");

        string Fingerprint() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
    }

    private static EffectDef.Instructions Read(string words)
    {
        var face = new CardEntity { Name = "Fixture", TypeLine = "Instant", ManaCost = "{0}", OracleText = words };
        var family = new OrderedStepsSpellFamily();
        var reading = Assert.IsType<LineReading>(family.Read(face, words));
        return Assert.IsType<EffectDef.Instructions>(family.DefineSpell(reading)?.Effect);
    }
}
