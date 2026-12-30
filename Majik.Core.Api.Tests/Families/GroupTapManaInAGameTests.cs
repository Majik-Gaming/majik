using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "[Group] you control has "{T}: Add {G}."" (CR 605.1a, 611.3a, 613.1f): one game per card that prints it, and the
/// scenarios with the card under a changed controller, as a token copy and at three seats.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(GroupTapManaFamily.FamilyName)]
public sealed class GroupTapManaInAGameTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + GroupTapManaFamily.FamilyName;

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(GroupTapManaFamily.FamilyName);

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayCard(name, Variant.Plain));

    public static TheoryData<string> Cards() => Family.Cards();

    public static TheoryData<LineReading> Readings()
    {
        var data = new TheoryData<LineReading>();
        foreach (var reading in new GroupTapManaProof().PoolReadings) data.Add(reading);
        return data;
    }

    [Fact]
    public void TheGamesPlayTheCardsOfTheirFrame() => Family.PlayedCards().Should().BeEquivalentTo(
        "Brightcap Badger // Fungus Frolic", "Citanul Hierophants", "Night of the Sweets' Revenge",
        "Rok-Tahk, Budding Scientist", "Sachi, Daughter of Seshiro");

    [Theory]
    [InlineData("Creatures you control have \"{T}: Add {G}.\"", "{G};Creatures you control")]
    [InlineData("Creatures you control have \"{T}: Add {G}{G}.\"", "{G}{G};Creatures you control")]
    [InlineData("Elves you control have \"{T}: Add {C}{C}.\"", "{C}{C};Elves you control")]
    [InlineData("Each Fungus and Saproling you control has \"{T}: Add {G}.\"", "{G};Each Fungus and Saproling you control")]
    [InlineData("Elves you control have \"{T}: Add {B}.\"", "{B};Elves you control")]
    public void ALineOfTheFrameIsRead_AndRendersBack(string line, string parameters)
    {
        var card = new CardEntity { Name = "Source", TypeLine = "Creature — Elf", OracleText = line };

        var reading = Family.Read(card, line)!;

        reading.Parameters.Should().Be(parameters);
        Family.TryRender(reading).Should().Be(line);
    }

    [Theory]
    [InlineData("Creatures you control have \"{T}: Add {G} or {U}.\"")]
    [InlineData("Creatures you control have \"{T}: Add one mana of any color.\"")]
    [InlineData("Creatures you control have \"{T}: Add {2}.\"")]
    [InlineData("Tokens you control have \"{T}: Add {G}.\"")]
    [InlineData("Each creature you control with a counter on it has \"{T}: Add {G}.\"")]
    [InlineData("Attacking creatures you control have \"{T}: Add {G}.\"")]
    [InlineData("Creatures your opponents control have \"{T}: Add {G}.\"")]
    [InlineData("All creatures have \"{T}: Add {G}.\"")]
    [InlineData("Creatures you control has \"{T}: Add {G}.\"")]
    [InlineData("Creatures you control have \"{T}, Sacrifice this creature: Add {G}.\"")]
    [InlineData("Equipped creature has \"{T}: Add {G}.\"")]
    public void AWordTheFamilyDoesNotCarryLeavesTheLineUnread(string line)
    {
        var card = new CardEntity { Name = "Source", TypeLine = "Creature — Elf", OracleText = line };

        Family.Read(card, line).Should().BeNull();
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryCard_GivesItsGroupTheManaAbility(string name) => PlayCard(name, Variant.Plain);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public async Task Baseline_EveryReading_GrantsExactlyTheGroupItNames(LineReading reading)
    {
        var proof = ProofRunner.For(new GroupTapManaProof());
        await proof.Baseline(reading);
        (await proof.KillsLineRemoval(reading)).Should().BeTrue();
        foreach (var mutant in proof.Mutations(reading))
            (await proof.Kills(reading, mutant)).Should().BeTrue($"{mutant} changes the reading");
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange_TheControllersGroupHasIt() =>
        new GroupTapManaProof().Sweep("", Variant.ControlChange, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats_NoOtherPlayersGroupGetsIt() =>
        new GroupTapManaProof().Sweep("", Variant.ThreeSeats, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy_TheTokensControllerGroupHasIt() =>
        new GroupTapManaProof().Sweep("", Variant.Copy, PlayCard, output);

    private static async Task PlayCard(string name, Variant variant)
    {
        var line = Family.LinesOf(name).Should().ContainSingle($"{name} prints the grant once").Subject;
        var (symbol, words) = GroupTapManaProof.Split(line.Parameters);
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var you = table.You;
        var mine = GroupTapManaProof.Place(game, you);
        var others = game.Players.Where(player => !ReferenceEquals(player, you))
            .Select(player => GroupTapManaProof.Place(game, player)).ToArray();
        var before = GroupTapManaProof.Count(game, mine, symbol);
        var theirs = others.Select(probes => GroupTapManaProof.Count(game, probes, symbol)).ToArray();

        var source = (Permanent)table.Put(name);
        source.Controller.Should().BeSameAs(you);
        await game.ResolveAsync();

        GroupTapManaProof.Count(game, mine, symbol).Zip(before, (after, was) => after - was).Should().Equal(
            GroupTapManaProof.Probes.Select(probe => GroupTapManaProof.Names(words, probe.Characteristics) ? 1 : 0),
            $"{name} names {words}");
        foreach (var (probes, was) in others.Zip(theirs))
            GroupTapManaProof.Count(game, probes, symbol).Should().Equal(was, "no other player's permanents gain it");

        var bearer = mine.Zip(GroupTapManaProof.Probes).First(pair => GroupTapManaProof.Names(words, pair.Second.Characteristics)).First;
        bearer.ClearSummoningSickness();
        game.SetTurn(you);
        var output = ManaCost.Parse(symbol);
        var ability = Payment.AbilitiesOf(bearer, game.Services.Effects).Last(mana => mana.ManaGenerated == output);
        Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(bearer, ability)));
        Assert.True(bearer.IsTapped);

        game.Leave(source, ZoneType.Graveyard);
        GroupTapManaProof.Count(game, mine, symbol).Should().Equal(before, "the grant ends with its source (CR 611.3a)");
    }
}
