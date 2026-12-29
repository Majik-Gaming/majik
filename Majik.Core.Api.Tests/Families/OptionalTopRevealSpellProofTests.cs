using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class OptionalTopRevealSpellProofTests(ITestOutputHelper output)
{
    private const string Family = InstructionSpellFamily.FamilyName;
    private const string Proof = "line." + Family;
    private const string Row = OptionalTopRevealSpellGame.RowId;
    private static BoardSpellGame Game => (BoardSpellGame)SpellRowGame.For(Row);

    [Fact, ProvesFamily(Proof, Scenario.Baseline, Partition = Row)]
    public Task ReadingAndRemovingTheInstruction() =>
        ProofRunner.For(new InstructionSpellProof()).Baseline(new LineReading(Family, $"{Row};{Game.Words}"));

    [Fact, ProvesFamily(Proof, Scenario.ControlChange, Partition = Row)]
    public Task UsesTheCastersLibrary() => Sweep(Variant.ControlChange);

    [Fact, ProvesFamily(Proof, Scenario.ThreeSeats, Partition = Row)]
    public Task AtThreeSeats() => Sweep(Variant.ThreeSeats);

    [Fact, ProvesFamily(Proof, Scenario.Copy, Partition = Row)]
    public Task CopyUsesItsControllersLibrary() => Sweep(Variant.Copy);

    [Fact, ProvesFamily(Proof, Scenario.LastKnownInformation, Partition = Row)]
    public Task CounteredThenCastAgain() =>
        new InstructionSpellProof().Sweep(Row, Variant.Plain, Game.CounteredThenCastAgain, output);

    [Fact, ProvesFamily(Proof, Scenario.Replacement, Partition = Row)]
    public async Task ReplacingScryWithDrawLeavesTheRevealPointingAtTheNewTop()
    {
        using var game = new TestGame(new(Deck: ["Forest", "Island", "Mountain", "Grizzly Bears"]), carol: new());
        var player = game.Alice;
        var deck = player.Zones.Library.CardsView.ToArray();
        game.Place(player, "Eligeth, Crossroads Augur");
        var spell = game.Place(player, "Elven Farsight", ZoneType.Hand);
        var drawn = game.Record<CardDrawnEvent>();
        var revealed = game.Record<CardRevealedEvent>();
        game.AddMana(player, "G");
        game.Script(player).QueueYesNo(true);

        Assert.True(await game.CastAsync(player, spell));
        await game.ResolveAsync();

        Assert.Equal(deck, drawn.Select(e => e.Card));
        Assert.Same(deck[3], Assert.Single(revealed).Card);
        Assert.Null(revealed[0].Viewers);
        Assert.False(player.HasLost);
    }

    private Task Sweep(Variant variant) =>
        new InstructionSpellProof().Sweep(Row, variant, (name, scenario) => Game.PlayCard(name, scenario), output);
}
