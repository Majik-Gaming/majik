using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "[costs]: Destroy all [group]." and "Exile all [group]." as activated abilities, and the spells of the same lines, on the
/// cards that print them (CR 602.2, 608.2c, 603.10a): each card played whole at two and four seats, and the group as the
/// rules meet it: stolen and token permanents, death watchers that leave together, indestructibility, protection,
/// replacements, the source leaving, a copy, a concession and a saved game.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("each card is played whole with its own board and expected group; the families' own kits play each row")]
public sealed class GroupRemovalActivationInAGameTests
{
    private const string Disk = "Nevinyrral's Disk";
    private const string Magus = "Magus of the Disk";
    private const string Teroh = "Major Teroh";
    private const string Cleric = "Nova Cleric";
    private const string Grove = "Tranquil Grove";

    private static TestSeat Stocked() => new(Deck: [.. Enumerable.Repeat("Island", 30)]);

    private static TestGame Table(int seats) => seats == 4
        ? new TestGame(Stocked(), Stocked(), Stocked(), dave: Stocked())
        : new TestGame(Stocked(), Stocked());

    private static ActivatedAbility Only(ICard source) => ((Permanent)source).Abilities.OfType<ActivatedAbility>().Single();

    private static Permanent Put(TestGame game, Player seat, string name) => (Permanent)game.Place(seat, name);

    public static TheoryData<int, string> Cards()
    {
        var data = new TheoryData<int, string>();
        foreach (var seats in new[] { 2, 4 })
            foreach (var card in new[] { Disk, Magus, Teroh, Cleric, Grove, "Culling Sun", "Granulate", "Plague Wind", "Shatterstorm" })
                data.Add(seats, card);
        return data;
    }

    // What each card takes of one seat's board, written from its printed words. "theirs" is "the caster does not control it".
    private static bool Takes(string card, string permanent, bool theirs) => card switch
    {
        Disk or Magus => permanent is "Sol Ring" or "Grizzly Bears" or "Walking Corpse" or "Seal of Fire",
        Teroh => permanent is "Walking Corpse",
        Cleric or Grove => permanent is "Seal of Fire",
        "Culling Sun" => permanent is "Grizzly Bears" or "Walking Corpse",
        "Granulate" or "Shatterstorm" => permanent is "Sol Ring",
        "Plague Wind" => theirs && permanent is "Grizzly Bears" or "Walking Corpse",
        _ => throw new ArgumentOutOfRangeException(nameof(card), card, "No words written for this card."),
    };

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task EachCard_PlayedWhole_TakesItsPrintedGroupFromEverySeat(int seats, string name)
    {
        using var game = Table(seats);
        CardImplementation.RefusalOf(name)?.Reason.Should().BeNull();
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, row.ManaCost!.Replace("{", "", StringComparison.Ordinal).Replace("}", "", StringComparison.Ordinal));
        var board = new List<(Player Seat, string Name, Permanent Permanent)>();
        foreach (var seat in game.Players)
            foreach (var member in new[] { "Sol Ring", "Grizzly Bears", "Walking Corpse", "Seal of Fire", "Forest" })
                board.Add((seat, member, Put(game, seat, member)));

        (await game.CastAsync(game.Alice, card)).Should().BeTrue(name);
        await game.ResolveAsync();

        var permanent = card as Permanent;
        if (row.TypeLine.Contains("Sorcery", StringComparison.Ordinal))
            card.Zone.Should().Be(ZoneType.Graveyard);
        else
        {
            permanent!.Zone.Should().Be(ZoneType.Battlefield);
            permanent.IsTapped.Should().Be(name is Disk or Magus, "only these two enter tapped");
            // Its controller's next turn: it untaps, and a creature is no longer summoning sick (CR 302.6, 502.3).
            await game.RunTurnAsync(game.Alice, 5);
            permanent.IsTapped.Should().BeFalse();
            permanent.ClearSummoningSickness();
            game.SetTurn(game.Alice, turn: 5);
            game.AddMana(game.Alice, name switch { Disk or Magus => "1", Teroh => "3WWW", Cleric => "2W", _ => "1GG" });
            (await game.ActivateAsync(game.Alice, Only(permanent))).Should().BeTrue(name);
            if (name is Teroh or Cleric) permanent.Zone.Should().Be(ZoneType.Graveyard, "sacrificed as a cost");
            await game.ResolveAsync();
            permanent.Zone.Should().Be(name == Grove ? ZoneType.Battlefield : ZoneType.Graveyard);
        }

        var exiles = name == Teroh;
        foreach (var (seat, member, object_) in board)
        {
            var taken = Takes(name, member, seat != game.Alice);
            object_.Zone.Should().Be(taken ? exiles ? ZoneType.Exile : ZoneType.Graveyard : ZoneType.Battlefield,
                $"{name}: {seat.Name}'s {member}");
            object_.Owner.Should().BeSameAs(seat);
        }
    }

    private static async Task Activate(TestGame game, Permanent source, string mana, Player? by = null)
    {
        by ??= game.Alice;
        source.ClearSummoningSickness();
        game.AddMana(by, mana);
        (await game.ActivateAsync(by, Only(source))).Should().BeTrue(source.Name);
    }

    // "Flying": a creature without flying or reach cannot block it (CR 702.9b, 509.1b).
    [Fact]
    [ExpectsContainedFault]
    public async Task MajorTeroh_CannotBeBlockedByACreatureWithoutFlyingOrReach()
    {
        using var game = Table(2);
        var teroh = (Creature)Put(game, game.Alice, Teroh);
        var bears = (Creature)Put(game, game.Bob, "Grizzly Bears");
        teroh.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(teroh, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(bears, teroh)]));

        await game.RunTurnAsync(game.Alice);

        game.Bob.LifeTotal.Should().Be(18);
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task NevinyrralsDisk_EverythingLeavesTogether_IncludingItself_AndWatchersSeeEachOther()
    {
        using var game = Table(4);
        var disk = Put(game, game.Alice, Disk);
        var artist = Put(game, game.Alice, "Blood Artist");
        var zulaport = Put(game, game.Bob, "Zulaport Cutthroat");
        var forest = Put(game, game.Carol, "Forest");
        var moved = game.Record<CardMovedEvent>();
        foreach (var _ in Enumerable.Range(0, 3)) game.Script(game.Alice).QueueTargets([game.Bob]);

        await Activate(game, disk, "1");
        await game.ResolveAsync();

        foreach (var permanent in new[] { disk, artist, zulaport })
            permanent.Zone.Should().Be(ZoneType.Graveyard, permanent.Name);
        forest.Zone.Should().Be(ZoneType.Battlefield);
        // Blood Artist saw both creatures leave, itself included; Zulaport Cutthroat saw its own death only as a
        // creature its controller controls (CR 603.10a). Alice: +2 from Blood Artist. Bob: -2 from the Artist, +1 is
        // not his: Zulaport drains each opponent for its own death.
        game.Alice.LifeTotal.Should().Be(20 + 2 - 1);
        game.Bob.LifeTotal.Should().Be(20 - 2 + 1);
        game.Carol.LifeTotal.Should().Be(20 - 1);
        moved.Where(e => e.ToZone == ZoneType.Graveyard).Select(e => e.Card).Should().Contain([disk, artist, zulaport]);
    }

    [Fact]
    public async Task AStolenPermanentGoesToItsOwner_AndATokenDiesAndCeasesToExist()
    {
        using var game = Table(4);
        var disk = Put(game, game.Alice, Disk);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(bears, game.Carol));
        var token = TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec("Bear", 2, 2,
            Subtypes: [CardSubtype.Bear], Colors: [ManaColor.Green]), game.Carol, game.Services.Zones);
        var moved = game.Record<CardMovedEvent>();

        await Activate(game, disk, "1");
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.Zones.Graveyard.GetCards().Should().Contain(bears, "it goes to its owner's graveyard (CR 400.3)");
        moved.Where(e => e is { FromZone: ZoneType.Battlefield, ToZone: ZoneType.Graveyard }).Select(e => e.Card)
            .Should().Contain(token, "a token dies (CR 111.7, 700.4)");
        game.Carol.Zones.Battlefield.GetCards().Should().BeEmpty();
        game.Carol.Zones.Graveyard.GetCards().Should().NotContain(token, "a token ceases to exist (CR 704.5d)");
    }

    [Fact]
    public async Task IndestructibleSurvivesADestroyedGroup_AndAShieldSaves_ProtectionAndHexproofDoNothing()
    {
        using var game = Table(2);
        var disk = Put(game, game.Alice, Disk);
        var myr = Put(game, game.Bob, "Darksteel Myr");
        var shielded = (Creature)Put(game, game.Bob, "Grizzly Bears");
        shielded.AddRegenerationShield();
        var hexproof = Put(game, game.Bob, "Gladecover Scout");
        var protection = Put(game, game.Bob, "White Knight");
        var ward = Put(game, game.Bob, "Tolarian Terror");

        await Activate(game, disk, "1");
        await game.ResolveAsync();

        myr.Zone.Should().Be(ZoneType.Battlefield, "indestructible (CR 702.12b)");
        shielded.Zone.Should().Be(ZoneType.Battlefield, "a regeneration shield saves it (CR 701.19)");
        shielded.IsTapped.Should().BeTrue();
        foreach (var permanent in new[] { hexproof, protection, ward })
            permanent.Zone.Should().Be(ZoneType.Graveyard, $"a group targets nothing: {permanent.Name}");
    }

    [Fact]
    public async Task MajorTeroh_ExilesAnIndestructibleBlackCreature_AndJudgesColourAsItResolves()
    {
        using var game = Table(2);
        var teroh = Put(game, game.Alice, Teroh);
        var corpse = Put(game, game.Bob, "Walking Corpse");
        var plate = Put(game, game.Bob, "Darksteel Plate");
        using (game.Game.EnterScope()) plate.AttachTo(corpse);
        var bears = Put(game, game.Bob, "Grizzly Bears");

        await Activate(game, teroh, "3WWW");
        // Black only while the ability is on the stack (CR 608.2h, 613).
        using (game.Game.EnterScope())
            game.Services.Effects.Register(ColorEffects.BecomesColors(bears, [ManaColor.Black]));
        await game.ResolveAsync();

        corpse.Zone.Should().Be(ZoneType.Exile, "indestructible does not stop exile (CR 702.12b)");
        bears.Zone.Should().Be(ZoneType.Exile, "it is black as the ability resolves");
    }

    [Fact]
    public async Task RestInPeaceInTheGroup_ExilesEveryCardInIt()
    {
        using var game = Table(2);
        var disk = Put(game, game.Alice, Disk);
        var peace = Put(game, game.Bob, "Rest in Peace");
        var bears = Put(game, game.Bob, "Grizzly Bears");

        await Activate(game, disk, "1");
        await game.ResolveAsync();

        foreach (var permanent in new[] { disk, peace, bears })
            permanent.Zone.Should().Be(ZoneType.Exile, $"it is replaced for all that leave together (CR 614.6): {permanent.Name}");
    }

    [Fact]
    public async Task TranquilGrove_DestroyedInResponse_StillResolves_AndAReturnedGroveIsAnotherObject()
    {
        using var game = Table(2);
        var grove = Put(game, game.Alice, Grove);
        var seal = Put(game, game.Bob, "Seal of Fire");

        await Activate(game, grove, "1GG");
        game.Leave(grove, ZoneType.Graveyard);
        game.MoveOntoBattlefield(game.Alice, grove);
        await game.ResolveAsync();

        seal.Zone.Should().Be(ZoneType.Graveyard);
        grove.Zone.Should().Be(ZoneType.Graveyard, "what returned is no longer the source, so it is one of the others (CR 400.7)");
    }

    [Fact]
    public async Task ACopyOfTheAbility_DestroysTheGroupAgain()
    {
        using var game = Table(2);
        var grove = Put(game, game.Alice, Grove);
        var seal = Put(game, game.Bob, "Seal of Fire");
        await Activate(game, grove, "1GG");
        // The copy Lithoform Engine or Rings of Brighthearth would make (CR 707.10).
        OntoTheStack.CopyActivation(game.Services.Stack, (StackActivation)game.Services.Stack.Top!, game.Alice, game.Services.EventBus);
        game.Services.Stack.Count.Should().Be(2);

        await game.ResolveAsync();

        seal.Zone.Should().Be(ZoneType.Graveyard);
        grove.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task OnAnEmptyBoardItResolvesAndMovesNothing()
    {
        using var game = Table(2);
        var cleric = Put(game, game.Alice, Cleric);
        var moved = game.Record<CardMovedEvent>();

        await Activate(game, cleric, "2W");
        var paid = moved.Count;
        await game.ResolveAsync();

        game.Services.Stack.IsEmpty.Should().BeTrue();
        moved.Count.Should().Be(paid);
    }

    [Fact]
    public async Task APlayerWhoConcedesWithTheAbilityOnTheStack_TakesTheirThingsAndTheOthersStillLose()
    {
        using var game = Table(4);
        var disk = Put(game, game.Alice, Disk);
        var carols = Put(game, game.Carol, "Grizzly Bears");
        var bobs = Put(game, game.Bob, "Grizzly Bears");
        await Activate(game, disk, "1");
        _ = game.Game.ConcedeWhenNextChecked(game.Carol);

        await game.ResolveAsync();

        game.Carol.HasLost.Should().BeTrue();
        carols.Zone.Should().NotBe(ZoneType.Graveyard, "it left the game with its owner (CR 800.4a)");
        bobs.Zone.Should().Be(ZoneType.Graveyard);
        disk.Zone.Should().Be(ZoneType.Graveyard);
    }

    // No activation of a definition is copied into a fork yet.
    [Fact(Skip = "Blocked by https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348858218")]
    public async Task ASimulationForkWithTheAbilityOnTheStack_ResolvesItForItself()
    {
        using var game = Table(2);
        var disk = Put(game, game.Alice, Disk);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        await Activate(game, disk, "1");

        var agent = new ScriptedAgent { PlainAnswers = true };
        var fork = SandboxGame.From(game.Game.Players, new GameRandom(1), _ => agent, game.Services.Stack,
            game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.StackCopyIssues.Should().BeEmpty();
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        fork.State.CardMap[bears.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Battlefield, "the live game is unchanged");
        await game.ResolveAsync();
        bears.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheBot_DoesNotActivateTheDiskWithNothingOfAnOpponentsToDestroy(bool ownPermanents)
    {
        using var game = Table(2);
        var disk = Put(game, game.Alice, Disk);
        if (ownPermanents)
            foreach (var name in new[] { "Grizzly Bears", "Sol Ring", "Forest" }) Put(game, game.Alice, name);
        else Put(game, game.Alice, "Forest");
        Put(game, game.Alice, "Forest");
        var activated = game.Record<AbilityActivatedEvent>();
        game.SetAgent(game.Alice, new Majik.Bot.BotPlayerAgent(game.Alice, new Majik.Bot.BotConfig("Default")));

        await game.RunTurnAsync(game.Alice);

        activated.Where(e => ReferenceEquals(e.Ability.Source, disk)).Should().BeEmpty();
        disk.Zone.Should().Be(ZoneType.Battlefield);
    }
}
