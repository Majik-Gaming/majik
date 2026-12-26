using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games play each claimed card in a Commander game where no two seats share an identity and each seat's commander has
/// a creature type no other seat's has (CR 903.4, 205.3m): its controller's mana, spent on a creature spell that shares a type
/// with that controller's commander, scries, and the same games run with the card taken from its owner (CR 108.3, 109.5), at three
/// seats, and as a token copy (CR 707.2). The card can leave with its mana in the pool and the trigger still happens
/// (CR 113.7a, 603.7a). A replacement that changes the mana the card adds leaves the rider on it (CR 614.1a, 106.6a).
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[CatalogOwner(typeof(CommanderIdentityScryManaFamily))]
[PlaysFamily(CommanderIdentityScryManaFamily.FamilyName)]
public sealed class CommanderIdentityScryManaLinesInAGameTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + CommanderIdentityScryManaFamily.FamilyName;

    /// <summary>The first three seats: no two share an identity, and only the first has an Angel.</summary>
    private static string[]?[] Seats => CommanderIdentityManaGames.Seats;

    // Each seat's own creature spell: an Angel for Aurelia, a Human for Tasigur and for Zur.
    private static string SpellOf(TestGame game, Majik.Core.Players.Player you) =>
        game.Players.ToList().IndexOf(you) == 0 ? CommanderIdentityScryManaGames.AngelSpell : CommanderIdentityScryManaGames.HumanSpell;

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    private static CommanderIdentityScryManaFamily Family => FamilyRegistry.Reader<CommanderIdentityScryManaFamily>();

    public static TheoryData<string> Cards() => Family.Cards();

    public static TheoryData<LineReading> Readings()
    {
        var readings = new TheoryData<LineReading>();
        foreach (var reading in new CommanderIdentityScryManaProof().PoolReadings) readings.Add(reading);
        return readings;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimPlaysItsPrintedLine(string name) => PlayCard(name, Variant.Plain);

    [Fact]
    public void TheFamilyClaimsPathOfAncestryAndItsCitationsRoundTrip()
    {
        Family.PlayedCards().Should().BeEquivalentTo("Path of Ancestry");
        foreach (var line in Family.All())
        {
            var card = EmbeddedCardRepository.Shared.GetByName(line.Card)!;
            Family.TryRender(line.Reading).Should().Be(line.Text, line.Card);
            Family.Uncite(Family.Cite(line.Reading), card).Should().Be(line.Reading, line.Card);
        }
    }

    // The generated definition holds what the two printed lines say and nothing else.
    [Fact]
    public void TheGeneratedDefinition_HasNoUnprintedAbility() =>
        Majik.Core.CardData.Defined.Generated.PathOfAncestry.Definition.Faces[0].Abilities.Should().Equal(
            new Majik.Core.Definitions.EntersTappedDef(), Family.Define(Family.All().Single().Reading)!.Value.Single());

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public Task Baseline_TheReadingScriesTheNumberOfCardsItSaysForTheSpellItPays(LineReading reading) =>
        ProofRunner.For(new CommanderIdentityScryManaProof()).Baseline(reading);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange_TheControllersCommanderAndNotTheOwnersIsRead() =>
        new CommanderIdentityScryManaProof().Sweep("", Variant.ControlChange, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats_ASeatThatIsNeitherFirstNorActiveScriesForItsOwnCommander() =>
        new CommanderIdentityScryManaProof().Sweep("", Variant.ThreeSeats, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy_TheTokensControllerSpendsItsMana() =>
        new CommanderIdentityScryManaProof().Sweep("", Variant.Copy, PlayCard, output);

    // CR 113.7a, 603.7a, 608.2h — the permanent leaves the battlefield with its mana in the pool; the mana carries the
    // rider, and the trigger it makes is the one of the player who spent it.
    [Theory]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Hand)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public async Task LastKnownInformation_ThePermanentLeavesBeforeItsManaIsSpent_AndTheTriggerStillHappens(ZoneType to)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, commanders: Seats);
        var table = Table.Of(game);
        var path = table.Put("Path of Ancestry");
        var top = game.Alice.Zones.Library.GetCards().First().Name;
        var ability = CouldProduceManaGames.Usable(game, path).First(a => !a.ManaGenerated.IsZero);
        (await game.ActAsync(table.You, new Majik.Core.Players.Agents.PriorityAction.ActivateManaAbility(path, ability))).Should().BeTrue();
        ScenarioKit.Leave(game, path, to);
        var card = game.Place(table.You, CommanderIdentityScryManaGames.AngelSpell, ZoneType.Hand);
        game.AddMana(table.You, "1W");

        (await game.CastAsync(table.You, card)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Library.GetCards().First().Name.Should().NotBe(top, "the scry resolved");
        card.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 614.1a, 106.6a — False Dawn changes the colored mana the abilities its caster controls add to white: the unit is
    // another color and still carries the rider.
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement)]
    public async Task Replacement_TheMeansToWhiteReplacesTheColor_AndTheManaStillScries()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, commanders: Seats);
        var table = Table.Of(game);
        var path = table.Put("Path of Ancestry");
        var dawn = game.Place(table.You, "False Dawn", ZoneType.Hand);
        game.AddMana(table.You, "1W");
        (await game.CastAsync(table.You, dawn)).Should().BeTrue();
        await game.ResolveAsync();
        var top = game.Alice.Zones.Library.GetCards().First().Name;

        var cast = await CommanderIdentityScryManaGames.CastWith(game, table.You, path, CommanderIdentityScryManaGames.AngelSpell);
        await game.ResolveAsync();

        cast.Triggers.Should().Be(1);
        game.Alice.Zones.Library.GetCards().First().Name.Should().NotBe(top);
    }

    private static async Task PlayCard(string name, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library, commanders: Seats);
        var table = Table.Of(game);
        var source = table.Put(name);
        var you = table.You;
        // The card as the game built it, or the token that copies it: the line's six abilities and none it does not print.
        // (Its tapped entry is a replacement, not an ability object; the definition below lists it.)
        source.Abilities.Select(a => a.GetType()).Should().Equal(Enumerable.Repeat(typeof(Majik.Core.Abilities.ManaAbility), 6), name);
        var library = you.Zones.Library.GetCards().Select(c => c.Name).ToList();

        var cast = await CommanderIdentityScryManaGames.CastWith(game, you, source, SpellOf(game, you));
        cast.Triggers.Should().Be(1, $"{name}: one unit of its mana pays for a creature spell that shares a type with {you.Name}'s commander");
        await game.ResolveAsync();

        you.Zones.Library.GetCards().Select(c => c.Name).Should().Equal(library.Skip(1).Append(library[0]), name);
        source.Controller.Should().BeSameAs(you);
    }
}
