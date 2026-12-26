using System.Collections.Frozen;
using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 607.2a, 613.1d, 613.4b, 613.6 — "As long as a card exiled with this creature is a creature card, this creature has
/// the power, toughness, and creature types of the last creature card exiled with it. It's still a Shapeshifter.", with the
/// line that exiles the card, played on the card.
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily("last-exiled-characteristics")]
public sealed class LastExiledCharacteristicsLinesInAGameTests
{
    private static WholeLineFamily Family => FamilyRegistry.LineFamily("last-exiled-characteristics");

    public static IPlaysLine LineGame => CardLineGame.OfCard(async name =>
    {
        var games = new LastExiledCharacteristicsLinesInAGameTests();
        await games.ItTakesTheExiledCreatureCardsSizeAndTypesWhileTheCardStaysExiled(name, 2);
        await games.DecliningToExileLeavesItAsPrinted(name);
    });

    public static readonly IReadOnlyDictionary<string, string> NotYet = FrozenDictionary<string, string>.Empty;

    public static TheoryData<string> Cards()
    {
        var data = new TheoryData<string>();
        foreach (var name in Family.PlayedCards()) data.Add(name);
        return data;
    }

    public static TheoryData<string, int> CardsAtSeats()
    {
        var data = new TheoryData<string, int>();
        foreach (var name in Family.PlayedCards())
        {
            data.Add(name, 2);
            data.Add(name, 4);
        }
        return data;
    }

    private static readonly string[] Lands = ["Forest", "Island", "Swamp", "Mountain", "Plains", "Wastes", "Forest", "Island"];

    private static TestSeat Deck() => new(Deck: Lands);

    private static TestGame Table(int seats = 2) => seats == 2
        ? new TestGame(Deck(), Deck())
        : new TestGame(Deck(), Deck(), Deck(), dave: Deck());

    private static async Task<Permanent> Enter(TestGame game, string name, params Card[] targets)
    {
        foreach (var target in targets)
        {
            game.Script(game.Alice).QueueYesNo(true);
            game.Script(game.Alice).QueueTargets([target]);
        }
        var bearer = (Permanent)game.Enter(game.Alice, name);
        await game.ResolveAsync();
        return bearer;
    }

    private static void ShouldBe(Permanent bearer, int power, int toughness, params CardSubtype[] types)
    {
        (bearer.GetEffectivePower(), bearer.GetEffectiveToughness()).Should().Be((power, toughness));
        bearer.GetEffectiveSubtypes().Should().BeEquivalentTo(types);
    }

    [Theory]
    [MemberData(nameof(CardsAtSeats))]
    public async Task ItTakesTheExiledCreatureCardsSizeAndTypesWhileTheCardStaysExiled(string name, int seats)
    {
        using var game = Table(seats);
        var victim = game.Place(game.Bob, "Goblin Piker");

        var bearer = await Enter(game, name, victim);

        victim.Zone.Should().Be(ZoneType.Exile);
        ShouldBe(bearer, 2, 1, CardSubtype.Goblin, CardSubtype.Warrior, CardSubtype.Shapeshifter);

        game.Services.Zones.MoveCard(victim, ZoneType.Exile, ZoneType.Graveyard, game.Bob);

        ShouldBe(bearer, 2, 4, CardSubtype.Shapeshifter);
    }

    // CR 607.2a: the last creature card counts, then the one before it; a card that is no creature card never does. No
    // playable card makes one object's ability exile twice, so the later links are recorded here.
    [Theory]
    [MemberData(nameof(Cards))]
    public async Task TheLastCreatureCardExiledWithItCounts(string name)
    {
        using var game = Table();
        var first = game.Place(game.Bob, "Goblin Piker");
        var bearer = await Enter(game, name, first);
        var second = game.Place(game.Bob, "Hill Giant", ZoneType.Exile);
        var land = game.Place(game.Bob, "Forest", ZoneType.Exile);

        bearer.RecordExiledBy(bearer.Ref, second);
        bearer.RecordExiledBy(bearer.Ref, land);

        ShouldBe(bearer, 3, 3, CardSubtype.Giant, CardSubtype.Shapeshifter);

        game.Services.Zones.MoveCard(second, ZoneType.Exile, ZoneType.Graveyard, game.Bob);

        ShouldBe(bearer, 2, 1, CardSubtype.Goblin, CardSubtype.Warrior, CardSubtype.Shapeshifter);
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task DecliningToExileLeavesItAsPrinted(string name)
    {
        using var game = Table();
        var victim = game.Place(game.Bob, "Goblin Piker");
        game.Script(game.Alice).QueueTargets([victim]);
        game.Script(game.Alice).QueueYesNo(false);

        var bearer = (Permanent)game.Enter(game.Alice, name);
        await game.ResolveAsync();

        victim.Zone.Should().Be(ZoneType.Battlefield);
        ShouldBe(bearer, 2, 4, CardSubtype.Shapeshifter);
    }

    // CR 400.7: the new object exiled nothing with the old one's ability.
    [Theory]
    [MemberData(nameof(Cards))]
    public async Task ABlinkedOneForgetsTheCard(string name)
    {
        using var game = Table();
        var victim = game.Place(game.Bob, "Goblin Piker");
        var bearer = await Enter(game, name, victim);
        game.Script(game.Alice).QueueTargets([bearer]);
        game.Script(game.Alice).QueueYesNo(false);

        game.Leave(bearer, ZoneType.Exile);
        game.Services.Zones.MoveCard(bearer, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();

        victim.Zone.Should().Be(ZoneType.Exile);
        ShouldBe(bearer, 2, 4, CardSubtype.Shapeshifter);
    }

    // CR 707.2, 707.7: a copy of it exiles with its own linked ability; neither reads the other's card.
    [Theory]
    [MemberData(nameof(Cards))]
    public async Task ACopyReadsOnlyTheCardItExiledItself(string name)
    {
        using var game = Table();
        var piker = game.Place(game.Bob, "Goblin Piker");
        var giant = game.Place(game.Bob, "Hill Giant");
        var original = await Enter(game, name, piker);
        game.Script(game.Alice).QueueFromPile(original);
        game.Script(game.Alice).QueueTargets([giant]);
        game.Script(game.Alice).QueueYesNo(true);

        var copy = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        await game.ResolveAsync();

        giant.Zone.Should().Be(ZoneType.Exile, "{0} {1} {2}", copy.Name, string.Join(",", copy.ExiledBy(copy.Ref).Select(c => c.Name)), string.Join(",", original.ExiledBy(original.Ref).Select(c => c.Name)));
        ShouldBe(copy, 3, 3, CardSubtype.Giant, CardSubtype.Shapeshifter);
        ShouldBe(original, 2, 1, CardSubtype.Goblin, CardSubtype.Warrior, CardSubtype.Shapeshifter);
    }

    // CR 205.1: a land that was a creature only by an effect is no creature card in exile.
    [Theory]
    [MemberData(nameof(Cards))]
    public async Task AnAnimatedLandIsNotACreatureCardInExile(string name)
    {
        using var game = Table();
        var vault = (Permanent)game.Place(game.Alice, "Mutavault");
        game.Place(game.Alice, "Forest").Should().NotBeNull();
        (await game.ActivateAsync(game.Alice, vault.Abilities.OfType<ActivatedAbility>()
            .Single(a => a is not IManaAbility))).Should().BeTrue();
        await game.ResolveAsync();
        vault.IsEffectivelyCreature().Should().BeTrue();

        var bearer = await Enter(game, name, vault);

        vault.Zone.Should().Be(ZoneType.Exile);
        ShouldBe(bearer, 2, 4, CardSubtype.Shapeshifter);
    }

    // CR 604.3: a */* card's ability defines its size in exile too.
    [Theory]
    [MemberData(nameof(Cards))]
    public async Task TheExiledCardsOwnDefiningAbilityIsReadInExile(string name)
    {
        using var game = Table();
        var goyf = game.Place(game.Bob, "Tarmogoyf");
        game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        game.Place(game.Bob, "Lightning Bolt", ZoneType.Graveyard);

        var bearer = await Enter(game, name, goyf);

        (bearer.GetEffectivePower(), bearer.GetEffectiveToughness()).Should().Be((2, 3));
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        (bearer.GetEffectivePower(), bearer.GetEffectiveToughness()).Should().Be((3, 4));
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task AChangelingCardGivesEveryCreatureType(string name)
    {
        using var game = Table();
        var changeling = game.Place(game.Bob, "Woodland Changeling");

        var bearer = await Enter(game, name, changeling);

        bearer.GetEffectiveSubtypes().Should().Contain([CardSubtype.Goblin, CardSubtype.Giant, CardSubtype.Shapeshifter]);
    }

    // CR 613.4c, 613.6: later layers apply over the size it took, and losing its abilities takes neither size nor types.
    [Theory]
    [MemberData(nameof(Cards))]
    public async Task AnAnthemAndALostAbilityLeaveTheTakenSizeAndTypes(string name)
    {
        using var game = Table();
        var victim = game.Place(game.Bob, "Goblin Piker");
        var bearer = await Enter(game, name, victim);

        game.Place(game.Alice, "Glorious Anthem");
        ShouldBe(bearer, 3, 2, CardSubtype.Goblin, CardSubtype.Warrior, CardSubtype.Shapeshifter);

        game.Place(game.Alice, "Dress Down");
        await game.ResolveAsync();
        ShouldBe(bearer, 3, 2, CardSubtype.Goblin, CardSubtype.Warrior, CardSubtype.Shapeshifter);
    }

    // CR 800.4a: the card leaves the game with its owner.
    [Theory]
    [MemberData(nameof(Cards))]
    public async Task ItIsAsPrintedOnceTheCardsOwnerLeavesTheGame(string name)
    {
        using var game = Table(4);
        var victim = game.Place(game.Bob, "Goblin Piker");
        var bearer = await Enter(game, name, victim);

        game.Game.Leave(game.Bob, LeaveReason.Conceded);
        await game.ResolveAsync();

        ShouldBe(bearer, 2, 4, CardSubtype.Shapeshifter);
    }

    // The bot takes the best creature of an opponent, and keeps its own.
    [Theory]
    [MemberData(nameof(Cards))]
    public async Task ABotExilesAnOpponentsBestCreatureAndNotItsOwn(string name)
    {
        using var game = Table();
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 5)));
        var mine = game.Place(game.Alice, "Craw Wurm");
        var small = game.Place(game.Bob, "Grizzly Bears");
        var big = game.Place(game.Bob, "Hill Giant");

        var bearer = (Permanent)game.Enter(game.Alice, name);
        await game.ResolveAsync();

        big.Zone.Should().Be(ZoneType.Exile);
        small.Zone.Should().Be(ZoneType.Battlefield);
        mine.Zone.Should().Be(ZoneType.Battlefield);
        ShouldBe(bearer, 3, 3, CardSubtype.Giant, CardSubtype.Shapeshifter);
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task ABotWithOnlyItsOwnCreaturesDeclines(string name)
    {
        using var game = Table();
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 5)));
        var mine = game.Place(game.Alice, "Craw Wurm");

        var bearer = (Permanent)game.Enter(game.Alice, name);
        await game.ResolveAsync();

        mine.Zone.Should().Be(ZoneType.Battlefield);
        bearer.Zone.Should().Be(ZoneType.Battlefield);
        ShouldBe(bearer, 2, 4, CardSubtype.Shapeshifter);
    }
}
