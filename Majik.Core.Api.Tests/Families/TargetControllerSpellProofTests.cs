using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The cells of <see cref="TargetControllerSpellFamily"/>, each a real game.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class TargetControllerSpellProofTests(ITestOutputHelper output)
{
    private const string F = "line." + TargetControllerSpellFamily.FamilyName;
    private const string Creature = TargetControllerSpellFamily.CreatureTokens;
    private const string Predefined = TargetControllerSpellFamily.PredefinedTokens;
    private const string Gains = TargetControllerSpellFamily.GainsLife;
    private const string Loses = TargetControllerSpellFamily.LosesLife;
    private const string Damage = TargetControllerSpellFamily.Damage;
    private const string Search = TargetControllerSpellFamily.Search;

    private static TargetControllerSpellProof Proof() => new();

    public static TheoryData<string, string?> Readings()
    {
        var data = new TheoryData<string, string?>();
        foreach (var reading in Proof().PoolReadings) data.Add(reading.Parameters, reading.Self);
        return data;
    }

    private const string Discards = TargetControllerSpellFamily.Discards;

    public static TheoryData<string> Partitions() => [Creature, Predefined, Gains, Loses, Damage, Search, Discards];

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(F, Scenario.Baseline, Partition = Creature)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Predefined)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Gains)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Loses)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Damage)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Search)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Discards)]
    public Task Baseline_EveryReadingPaysTheTargetsController(string parameters, string? self) =>
        ProofRunner.For(Proof()).Baseline(new LineReading(TargetControllerSpellFamily.FamilyName, parameters, self));

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [MemberData(nameof(Partitions))]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Creature)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Predefined)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Gains)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Loses)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Damage)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Search)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Discards)]
    public Task ControlChange_EveryCard_TheControllerIsPaidNotTheOwner(string partition) =>
        Proof().Sweep(partition, Variant.ControlChange, TargetControllerSpellGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [MemberData(nameof(Partitions))]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Creature)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Predefined)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Gains)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Loses)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Damage)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Search)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Discards)]
    public Task ThreeSeats_EveryCard(string partition) =>
        Proof().Sweep(partition, Variant.ThreeSeats, TargetControllerSpellGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [MemberData(nameof(Partitions))]
    [ProvesFamily(F, Scenario.Copy, Partition = Creature)]
    [ProvesFamily(F, Scenario.Copy, Partition = Predefined)]
    [ProvesFamily(F, Scenario.Copy, Partition = Gains)]
    [ProvesFamily(F, Scenario.Copy, Partition = Loses)]
    [ProvesFamily(F, Scenario.Copy, Partition = Damage)]
    [ProvesFamily(F, Scenario.Copy, Partition = Search)]
    [ProvesFamily(F, Scenario.Copy, Partition = Discards)]
    public Task Copy_EveryCard_EachTargetsControllerIsPaid(string partition) =>
        Proof().Sweep(partition, Variant.Copy, TargetControllerSpellGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [MemberData(nameof(Partitions))]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Creature)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Predefined)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Gains)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Loses)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Damage)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Search)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Discards)]
    public Task LastKnownInformation_EveryCard_CounteredAndBlinked(string partition) =>
        Proof().Sweep(partition, Variant.Plain, TargetControllerSpellGame.CounteredAndBlinked, output);

    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = Discards)]
    public Task Replacement_TheDiscardStillHappens() =>
        TargetControllerDiscardGame.Play("Assassin's Strike", Variant.Plain, replace: true);

    // CR 614.6: Rest in Peace exiles the destroyed permanent and the resolved spell instead, and the controller is still paid.
    [Theory]
    [InlineData("Beast Within", "2G", "Grizzly Bears", Creature)]
    [InlineData("Get Lost", "1W", "Grizzly Bears", Predefined)]
    [InlineData("Nature's Claim", "G", "Mind Stone", Gains)]
    [InlineData("Sip of Hemlock", "4BB", "Grizzly Bears", Loses)]
    [InlineData("Smash to Smithereens", "1R", "Mind Stone", Damage)]
    [InlineData("Cleansing Wildfire", "1R", "Mountain", Search)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Creature)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Predefined)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Gains)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Loses)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Damage)]
    [ProvesFamily(F, Scenario.Replacement, Partition = Search)]
    public async Task Replacement_RestInPeaceExilesIt_AndItsControllerIsStillPaid(string name, string mana, string permanent,
        string partition)
    {
        _ = partition;
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        game.SetTurn(game.Alice);
        var target = (Permanent)game.Place(game.Bob, permanent);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        (await game.CastAsync(game.Alice, spell, target)).Should().BeTrue();
        var row = Majik.Core.CardData.EmbeddedCardRepository.Shared.GetByName(name)!;
        var debt = TargetControllerSpellGame.Owed(TargetControllerSpellGame.ParagraphOf(row));
        if (debt.SearchesTapped is not null) TargetControllerSpellGame.Searches(game, game.Bob);
        var counted = debt.AmountOf(target);
        var before = new TargetControllerSpellGame.Before(game);
        await game.ResolveAsync();

        TargetControllerSpellGame.Paid(game, before, debt, game.Bob, counted);
        target.Zone.Should().Be(ZoneType.Exile);
        spell.Zone.Should().Be(ZoneType.Exile);
    }
}
