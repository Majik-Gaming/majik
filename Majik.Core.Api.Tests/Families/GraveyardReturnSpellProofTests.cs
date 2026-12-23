using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The cells of <see cref="GraveyardReturnSpellFamily"/>, each a real game.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class GraveyardReturnSpellProofTests(ITestOutputHelper output)
{
    private const string F = "line." + GraveyardReturnSpellFamily.FamilyName;
    private const string Hand = GraveyardReturnSpellFamily.ToHand;
    private const string Field = GraveyardReturnSpellFamily.ToBattlefield;

    private static GraveyardReturnSpellProof Proof() => new();

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in Proof().PoolReadings) data.Add(reading.Parameters);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(F, Scenario.Baseline, Partition = Hand)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Field)]
    public Task Baseline_EveryReadingReturnsWhatItsWordsName(string parameters) =>
        ProofRunner.For(Proof()).Baseline(new LineReading(GraveyardReturnSpellFamily.FamilyName, parameters));

    [Theory]
    [InlineData(Hand)]
    [InlineData(Field)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Hand)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Field)]
    public Task ControlChange_EveryCard(string partition) =>
        Proof().Sweep(partition, Variant.ControlChange, GraveyardReturnSpellGame.Plays, output);

    [Theory]
    [InlineData(Hand)]
    [InlineData(Field)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Hand)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Field)]
    public Task ThreeSeats_EveryCard(string partition) =>
        Proof().Sweep(partition, Variant.ThreeSeats, GraveyardReturnSpellGame.Plays, output);

    [Theory]
    [InlineData(Hand)]
    [InlineData(Field)]
    [ProvesFamily(F, Scenario.Copy, Partition = Hand)]
    [ProvesFamily(F, Scenario.Copy, Partition = Field)]
    public Task Copy_EveryCard_TheCopierChoosesFromItsOwnGraveyard(string partition) =>
        Proof().Sweep(partition, Variant.Copy, GraveyardReturnSpellGame.Plays, output);

    [Theory]
    [InlineData(Hand)]
    [InlineData(Field)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Hand)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Field)]
    public Task LastKnownInformation_EveryCard_CounteredAndMoved(string partition) =>
        Proof().Sweep(partition, Variant.Plain, GraveyardReturnSpellGame.CounteredAndMoved, output);

    // CR 614.6: Rest in Peace exiles the resolved spell instead; the returned card is returned.
    [Fact]
    [ProvesFamily(F, Scenario.Replacement, Partition = Hand)]
    public async Task Replacement_RestInPeaceExilesTheSpellNotTheReturnedCard()
    {
        using var game = Table.New(Variant.Plain, GraveyardReturnSpellGame.Deck);
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        game.SetTurn(game.Alice);
        var target = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var spell = game.Place(game.Alice, "Disentomb", ZoneType.Hand);
        game.AddMana(game.Alice, "B");
        (await game.CastAsync(game.Alice, spell, target)).Should().BeTrue();
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Hand);
        spell.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 614.17: Grafdigger's Cage keeps a creature card in its graveyard; a noncreature card still enters.
    [Theory]
    [InlineData("Grizzly Bears", "Zombify", "3B", ZoneType.Graveyard)]
    [InlineData("Mind Stone", "Argivian Restoration", "2UU", ZoneType.Battlefield)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Field)]
    public async Task Replacement_GrafdiggersCageKeepsCreatureCardsOut(string card, string name, string mana, ZoneType after)
    {
        using var game = Table.New(Variant.Plain, GraveyardReturnSpellGame.Deck);
        await ScenarioKit.PutReplacement(game, game.Bob, "Grafdigger's Cage");
        game.SetTurn(game.Alice);
        var target = game.Place(game.Alice, card, ZoneType.Graveyard);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        (await game.CastAsync(game.Alice, spell, target)).Should().BeTrue();
        await game.ResolveAsync();

        target.Zone.Should().Be(after);
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }
}
