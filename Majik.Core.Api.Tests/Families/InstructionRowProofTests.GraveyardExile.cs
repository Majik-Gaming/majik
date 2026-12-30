using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class InstructionRowProofTests
{
    private const string ExileGraveyards = ExileGraveyardRow.Key;

    [Theory]
    [InlineData("exile target card from defending player's graveyard")]
    [InlineData("exile target card from that player's graveyard")]
    public void ExileGraveyards_AnEventPlayerRequiresATrigger(string words)
    {
        var phrase = new Phrase(words);
        foreach (var host in new[] { InstructionHost.Spell, InstructionHost.Activation })
        {
            var grammar = Grammar.Engine.Start();
            Assert.Null(InstructionRows.Read(phrase, grammar, host, TriggerOffer.None));
            var steps = host == InstructionHost.Spell ? JoinedInstructionSteps.Spell : JoinedInstructionSteps.Activation;
            Assert.Null(steps.ReadJoined(phrase, grammar));
            Assert.Empty(grammar.Targets);
        }
    }

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = ExileGraveyards)]
    public Task ExileGraveyards_Baseline() => Baseline(ExileGraveyards);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = ExileGraveyards)]
    public Task ExileGraveyards_ControlChange() => Sweep(ExileGraveyards, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = ExileGraveyards)]
    public Task ExileGraveyards_ThreeSeats() => Sweep(ExileGraveyards, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = ExileGraveyards)]
    public Task ExileGraveyards_Copy() => Sweep(ExileGraveyards, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = ExileGraveyards)]
    public Task ExileGraveyards_Countered() => Countered(ExileGraveyards);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = ExileGraveyards)]
    public Task ExileGraveyards_Replacement() => RestInPeace(ExileGraveyards);
}
