using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Events;
using Majik.Core.Zones;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The cells of <see cref="InstructionSpellFamily"/>, each a real game.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class InstructionSpellProofTests(ITestOutputHelper output)
{
    private const string F = "line." + InstructionSpellFamily.FamilyName;
    private const string Draw = "draw";

    private static InstructionSpellProof Proof() => new();

    [Fact]
    [ProvesFamily(F, Scenario.Baseline, Partition = Draw)]
    public Task Baseline_TheDrawRowDrawsTheAnnouncedX() =>
        ProofRunner.For(Proof()).Baseline(new LineReading(InstructionSpellFamily.FamilyName, "draw;draw X cards"));

    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Draw)]
    public Task ControlChange_EveryCard() => Proof().Sweep(Draw, Variant.ControlChange, InstructionSpellGame.Plays, output);

    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Draw)]
    public Task ThreeSeats_EveryCard() => Proof().Sweep(Draw, Variant.ThreeSeats, InstructionSpellGame.Plays, output);

    [Fact]
    [ProvesFamily(F, Scenario.Copy, Partition = Draw)]
    public Task Copy_EveryCard_TheCopyKeepsX() => Proof().Sweep(Draw, Variant.Copy, InstructionSpellGame.Plays, output);

    [Fact]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Draw)]
    public Task LastKnownInformation_EveryCard_Countered() =>
        Proof().Sweep(Draw, Variant.Plain, InstructionSpellGame.CounteredThenCastAgain, output);

    // CR 614.6: Rest in Peace exiles the resolved spell, and its controller still drew.
    [Fact]
    [ProvesFamily(F, Scenario.Replacement, Partition = Draw)]
    public async Task Replacement_RestInPeaceExilesTheResolvedSpell()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var drawn = game.Record<CardDrawnEvent>();
        var spell = game.Place(game.Alice, "Mind Spring", ZoneType.Hand);
        game.AddMana(game.Alice, "UUCC");
        game.Script(game.Alice).QueueX(2);

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        drawn.Should().HaveCount(2);
        spell.Zone.Should().Be(ZoneType.Exile);
    }
}
