using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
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

    /// <summary>CR 115.3, 601.2c: an exile from a graveyard beside a second, independent target has no game yet, so no host
    /// reads it in either order. The controls have the same second instruction beside a target it is proved with, and the
    /// exile beside an instruction without a target.</summary>
    [Theory]
    [InlineData("Exile target card from a graveyard. Target creature gets +1/+1 until end of turn.", false)]
    [InlineData("Target creature gets +1/+1 until end of turn. Exile target card from a graveyard.", false)]
    [InlineData("Exile target card from a graveyard. Destroy target creature.", false)]
    [InlineData("Destroy target creature. Exile target card from a graveyard.", false)]
    [InlineData("Exile target card from a graveyard. Target player draws a card.", false)]
    [InlineData("Destroy target creature. Exile target player's graveyard.", false)]
    [InlineData("Destroy target artifact. Exile up to three target cards from a single graveyard.", false)]
    [InlineData("Destroy target creature. Exile target card from a graveyard. Draw a card.", false)]
    [InlineData("Destroy target artifact. Destroy target enchantment.", true)]
    [InlineData("Exile target card from a graveyard. Draw a card.", true)]
    public void ExileGraveyards_BesideAnotherTargetIsRefused(string line, bool reads)
    {
        var hosts = new (string Type, string Text)[]
        {
            ("Sorcery", line), ("Artifact", "{T}: " + line), ("Artifact", $"When this artifact enters, {char.ToLowerInvariant(line[0])}{line[1..]}"),
        };
        foreach (var (type, text) in hosts)
        {
            var card = DefinitionGenerator.Generate(new CardEntity
            {
                Name = "Fixture", TypeLine = type, Layout = "normal", ManaCost = "{2}", OracleText = text,
            }).Card;
            if (!reads) Assert.True(card is null, text);
            else if (type == "Sorcery") Assert.True(card is not null, text);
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
