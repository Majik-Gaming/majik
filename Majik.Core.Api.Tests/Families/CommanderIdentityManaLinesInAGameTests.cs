using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games play each claimed card under its controller in a Commander game where no two seats share an identity
/// (CR 903.4): it makes exactly the colors of its controller's commanders, and the same games run with the card taken
/// from its owner (CR 108.3, 109.5), at three seats, and as a token copy (CR 707.2). A replacement that changes the
/// mana a player's abilities add changes what the card makes (CR 614.1a). With no commander, or with commanders that
/// have no color, the ability can still be activated: the permanent taps and no mana is added, so nothing that
/// triggers on tapping for mana does (CR 106.5, 106.12a, 605.2, 903.4f).
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[CatalogOwner(typeof(CommanderIdentityManaFamily))]
[PlaysFamily(CommanderIdentityManaFamily.FamilyName)]
public sealed class CommanderIdentityManaLinesInAGameTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + CommanderIdentityManaFamily.FamilyName;

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    private static CommanderIdentityManaFamily Family => FamilyRegistry.Reader<CommanderIdentityManaFamily>();

    public static TheoryData<string> Cards() => Family.Cards();

    public static TheoryData<LineReading> Readings()
    {
        var readings = new TheoryData<LineReading>();
        foreach (var reading in new CommanderIdentityManaProof().PoolReadings) readings.Add(reading);
        return readings;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimPlaysItsPrintedLine(string name) => PlayCard(name, Variant.Plain);

    [Fact]
    public void TheFamilyClaimsTheBuiltCardsAndTheirCitationsRoundTrip()
    {
        Family.PlayedCards().Should().BeEquivalentTo("Arcane Signet", "Command Tower", "Commander's Sphere", "Hidden Hideout");
        foreach (var line in Family.All())
        {
            var card = EmbeddedCardRepository.Shared.GetByName(line.Card)!;
            Family.TryRender(line.Reading).Should().Be(line.Text, line.Card);
            Family.Uncite(Family.Cite(line.Reading), card).Should().Be(line.Reading, line.Card);
        }
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public Task Baseline_TheReadingMakesExactlyTheColorsOfTheCombinedIdentity(LineReading reading) =>
        ProofRunner.For(new CommanderIdentityManaProof()).Baseline(reading);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange_TheControllersCommanderAndNotTheOwnersIsRead() =>
        new CommanderIdentityManaProof().Sweep("", Variant.ControlChange, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats_ASeatThatIsNeitherFirstNorActiveReadsItsOwnCommander() =>
        new CommanderIdentityManaProof().Sweep("", Variant.ThreeSeats, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy_TheTokensControllerReadsTheirOwnCommander() =>
        new CommanderIdentityManaProof().Sweep("", Variant.Copy, PlayCard, output);

    // CR 614.1a, 106.7 — False Dawn changes the colored mana the abilities its caster controls add, whatever colors the
    // line may add: the permanent is tapped for a color of its identity and makes white.
    [Theory]
    [InlineData("Command Tower")]
    [InlineData("Arcane Signet")]
    [InlineData("Commander's Sphere")]
    [ProvesFamily(FamilyId, Scenario.Replacement)]
    public async Task Replacement_TheMeansToWhiteReplacesTheColorTheLineAdds(string name)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, commanders: CommanderIdentityManaGames.Seats);
        var table = Table.Of(game);
        var source = table.Put(name);
        var dawn = game.Place(table.You, "False Dawn", ZoneType.Hand);
        game.AddMana(table.You, "1W");
        (await game.CastAsync(table.You, dawn)).Should().BeTrue();
        await game.ResolveAsync();

        (await CouldProduceManaGames.TapForEach(game, table.You, source)).Should().Be("W");
    }

    // CR 903.4, 702.124c — one color, two, three, five, partners (their colors together), and no color at all.
    [Theory]
    [InlineData("Command Tower", "W", "Isamaru, Hound of Konda")]
    [InlineData("Command Tower", "WR", "Aurelia, the Warleader")]
    [InlineData("Command Tower", "UBG", "Tasigur, the Golden Fang")]
    [InlineData("Command Tower", "WUBRG", "The Ur-Dragon")]
    [InlineData("Command Tower", "WUBG", "Thrasios, Triton Hero", "Tymna the Weaver")]
    [InlineData("Arcane Signet", "W", "Isamaru, Hound of Konda")]
    [InlineData("Arcane Signet", "WR", "Aurelia, the Warleader")]
    [InlineData("Arcane Signet", "UBG", "Tasigur, the Golden Fang")]
    [InlineData("Arcane Signet", "WUBRG", "The Ur-Dragon")]
    [InlineData("Arcane Signet", "WUBG", "Thrasios, Triton Hero", "Tymna the Weaver")]
    [InlineData("Commander's Sphere", "WR", "Aurelia, the Warleader")]
    [InlineData("Commander's Sphere", "UBG", "Tasigur, the Golden Fang")]
    public async Task ItMakesEachColorOfTheCommandersIdentity_AndNoOther(string name, string made, params string[] commanders)
    {
        using var game = new TestGame(format: GameFormat.Commander, alice: new(Commanders: commanders),
            bob: new(Commanders: [CommanderIdentityManaGames.Kozilek]));
        var source = (Permanent)game.Place(game.Alice, name);

        (await CouldProduceManaGames.TapForEach(game, game.Alice, source)).Should().Be(made);
    }

    // CR 903.4f, 106.5, 106.12a — the ability is there to be activated: the permanent taps, no mana is added, and
    // a "whenever you tap a permanent for mana" trigger does not happen because no mana was produced.
    [Theory]
    [InlineData("Command Tower", false)]
    [InlineData("Command Tower", true)]
    [InlineData("Arcane Signet", false)]
    [InlineData("Arcane Signet", true)]
    [InlineData("Commander's Sphere", false)]
    [InlineData("Commander's Sphere", true)]
    public async Task WithNoCommanderOrAColorlessOne_ItTapsAndAddsNoMana(string name, bool colorless)
    {
        // Every seat of a Commander game has a commander (CR 903.3), so a player with none is at a game of another
        // format. The opponent of the colorless commander has colors, and they are not yours.
        using var game = colorless
            ? new TestGame(format: GameFormat.Commander, alice: new(Commanders: [CommanderIdentityManaGames.Kozilek]),
                bob: new(Commanders: [CommanderIdentityManaGames.Tasigur]))
            : new TestGame();
        var source = (Permanent)game.Place(game.Alice, name);
        var events = game.Record<ManaAbilityActivatedEvent>();

        (await CouldProduceManaGames.TapForEach(game, game.Alice, source)).Should().BeEmpty();

        source.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        events.Should().ContainSingle().Which.TappedForMana.Should().BeFalse("no mana was produced (CR 106.12a)");
    }

    // CR 903.4a — the identity is the one the commanders had as the game began, wherever the card is.
    [Theory]
    [InlineData(ZoneType.Command)]
    [InlineData(ZoneType.Battlefield)]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Exile)]
    public async Task TheIdentityIsTheCommandersWhereverItIs(ZoneType zone)
    {
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new(Commanders: [CommanderIdentityManaGames.Aurelia]), bob: new(Commanders: [CommanderIdentityManaGames.Tasigur]));
        var source = (Permanent)game.Place(game.Alice, "Command Tower");
        var commander = game.CommandersOf(game.Alice).Single();
        // CR 903.9a — a commander in a graveyard or in exile may be put into the command zone: it stays where it is.
        game.Script(game.Alice).QueueYesNo(false);
        if (zone != ZoneType.Command)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(commander, ZoneType.Command, zone, game.Alice);
        }

        commander.Zone.Should().Be(zone);
        (await CouldProduceManaGames.TapForEach(game, game.Alice, source)).Should().Be("WR");
    }

    // CR 903.4a — nor does an effect that changes the commander's color, or a face-down commander (CR 708.2), change it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheIdentityIsFixed_WhenTheCommanderIsRecoloredOrFaceDown(bool faceDown)
    {
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new(Commanders: [CommanderIdentityManaGames.Aurelia]), bob: new(Commanders: [CommanderIdentityManaGames.Tasigur]));
        var source = (Permanent)game.Place(game.Alice, "Command Tower");
        var commander = (Permanent)game.CommandersOf(game.Alice).Single();
        if (faceDown)
        {
            game.Place(game.Alice, commander, ZoneType.Library);
            using var scope = game.Game.EnterScope();
            SeatCardView.RepresentedCard(ManifestEffect.Resolve(game.Alice, game.Services.Zones)!).Should().BeSameAs(commander);
        }
        else
        {
            game.Place(game.Alice, commander, ZoneType.Battlefield);
            using var scope = game.Game.EnterScope();
            game.Services.Effects.Register(ColorEffects.BecomesColors(commander, [ManaColor.Blue]));
            commander.GetEffectiveColors().Should().Equal(ManaColor.Blue);
        }

        (await CouldProduceManaGames.TapForEach(game, game.Alice, source)).Should().Be("WR");
    }

    private static async Task PlayCard(string name, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library, commanders: CommanderIdentityManaGames.Seats);
        var table = Table.Of(game);
        var source = table.Put(name);
        var you = table.You;

        (await CouldProduceManaGames.TapForEach(game, you, source)).Should().Be(CommanderIdentityManaGames.MadeBy(game, you), name);
        source.Controller.Should().BeSameAs(you);
    }
}
