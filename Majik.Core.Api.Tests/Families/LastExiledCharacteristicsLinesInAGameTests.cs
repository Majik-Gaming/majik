using System.Collections.Frozen;
using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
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

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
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
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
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

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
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
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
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
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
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

        giant.Zone.Should().Be(ZoneType.Exile);
        ShouldBe(copy, 3, 3, CardSubtype.Giant, CardSubtype.Shapeshifter);
        ShouldBe(original, 2, 1, CardSubtype.Goblin, CardSubtype.Warrior, CardSubtype.Shapeshifter);
    }

    // CR 205.1: a land that was a creature only by an effect is no creature card in exile.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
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
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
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

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task AChangelingCardGivesEveryCreatureType(string name)
    {
        using var game = Table();
        var changeling = game.Place(game.Bob, "Woodland Changeling");

        var bearer = await Enter(game, name, changeling);

        bearer.GetEffectiveSubtypes().Should().Contain([CardSubtype.Goblin, CardSubtype.Giant, CardSubtype.Shapeshifter]);
    }

    // CR 613.4c, 613.6: later layers apply over the size it took, and losing its abilities takes neither size nor types.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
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
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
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
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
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

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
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

    // CR 707.2: what it took is no copiable value, so a copy that exiled nothing is the printed 2/4 Shapeshifter.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task ACopyThatExilesNothingIsAsPrinted(string name)
    {
        using var game = Table();
        var original = await Enter(game, name, game.Place(game.Bob, "Goblin Piker"));
        game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(original);
        game.Script(game.Alice).QueueTargets([original]);
        game.Script(game.Alice).QueueYesNo(false);

        var copy = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        await game.ResolveAsync();

        ShouldBe(copy, 2, 4, CardSubtype.Shapeshifter);
    }

    // CR 607.2a, 707.7: as a copy of another one it has that card's ability, which exiled nothing; as itself again, its own
    // ability reads its own card.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task ItReadsItsCardOnlyWithItsOwnAbility(string name)
    {
        using var game = Table();
        var bearer = await Enter(game, name, game.Place(game.Bob, "Goblin Piker"));
        var other = (Permanent)game.Place(game.Alice, name);
        using (game.Game.EnterScope())
            CopyEffects.RegisterCopy(game.Services.Effects, bearer, other, expiresAtEndOfTurn: true);
        ShouldBe(bearer, 2, 4, CardSubtype.Shapeshifter);

        await game.RunTurnAsync(game.Alice);

        ShouldBe(bearer, 2, 1, CardSubtype.Goblin, CardSubtype.Warrior, CardSubtype.Shapeshifter);
    }

    // CR 607.2a: the link is the object's, whoever controls it.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(CardsAtSeats))]
    public async Task AnotherControllerChangesNothing(string name, int seats)
    {
        using var game = Table(seats);
        var victim = game.Place(game.Bob, "Goblin Piker");
        var bearer = await Enter(game, name, victim);

        bearer.ChangeController(game.Bob);
        ShouldBe(bearer, 2, 1, CardSubtype.Goblin, CardSubtype.Warrior, CardSubtype.Shapeshifter);

        game.Services.Zones.MoveCard(victim, ZoneType.Exile, ZoneType.Hand, game.Bob);
        ShouldBe(bearer, 2, 4, CardSubtype.Shapeshifter);
    }

    // CR 607.2a, 603.10: the ability resolved for an object that had left; a later object of the card reads nothing.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task ACardExiledAfterItLeftCountsForNoLaterObject(string name)
    {
        using var game = Table();
        var victim = game.Place(game.Bob, "Goblin Piker");
        game.Script(game.Alice).QueueTargets([victim]);
        game.Script(game.Alice).QueueYesNo(true);
        var bearer = (Permanent)game.Enter(game.Alice, name);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Leave(bearer, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();
        victim.Zone.Should().Be(ZoneType.Exile);

        game.Services.Zones.MoveCard(bearer, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);

        ShouldBe(bearer, 2, 4, CardSubtype.Shapeshifter);
    }

    // CR 115.1, 111.1: a token is no legal target, so the bot, which takes the best creature it may, takes the smaller card.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task ATokenIsNoTarget(string name)
    {
        using var game = Table();
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 5)));
        var token = (Permanent)game.Place(game.Bob, "Hill Giant");
        token.IsToken = true;
        var piker = game.Place(game.Bob, "Goblin Piker");

        var bearer = (Permanent)game.Enter(game.Alice, name);
        await game.ResolveAsync();

        token.Zone.Should().Be(ZoneType.Battlefield);
        piker.Zone.Should().Be(ZoneType.Exile);
        ShouldBe(bearer, 2, 1, CardSubtype.Goblin, CardSubtype.Warrior, CardSubtype.Shapeshifter);
    }

    // CR 708.9: a face-down creature is, in exile, the card it stood for.
    [Theory]
    [InlineData("Forest", 2, 4)]
    [InlineData("Goblin Piker", 2, 1)]
    public async Task AFaceDownCreatureCountsAsItsCard(string hidden, int power, int toughness)
    {
        using var game = new TestGame(Deck(), new TestSeat(Deck: [.. Enumerable.Repeat(hidden, 8)]));
        Permanent manifested;
        using (game.Game.EnterScope()) manifested = ManifestEffect.Resolve(game.Bob, game.Services.Zones)!;

        var bearer = await Enter(game, "Duplicant", manifested);

        game.Bob.Zones.Exile.GetCards().Should().ContainSingle(card => card.Name == hidden);
        (bearer.GetEffectivePower(), bearer.GetEffectiveToughness()).Should().Be((power, toughness));
    }

    // CR 715.4: an adventurer card in exile is its creature.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task AnAdventurerCardGivesItsCreature(string name)
    {
        using var game = Table();

        var bearer = await Enter(game, name, game.Place(game.Bob, "Bonecrusher Giant"));

        ShouldBe(bearer, 4, 3, CardSubtype.Giant, CardSubtype.Shapeshifter);
    }

    // CR 613.4c, 613.7: a counter is over the taken size, and a later effect that sets size and types replaces both.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task ACounterAppliesOverItAndALaterSetterReplacesIt(string name)
    {
        using var game = Table();
        var bearer = await Enter(game, name, game.Place(game.Bob, "Goblin Piker"));
        bearer.Counters.Add(CounterType.PlusOnePlusOne, 1);
        ShouldBe(bearer, 3, 2, CardSubtype.Goblin, CardSubtype.Warrior, CardSubtype.Shapeshifter);

        var anchor = (Permanent)game.Place(game.Bob, "Fountain of Youth");
        game.Services.Effects.Register(new DefinedStaticEffect(ContinuousEffectDef.Of(
            Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
            new LayerPart.PtSet(new PtFormula(Quantity.Of(1), Quantity.Of(1)))), Layer.PT_SetBase, anchor));

        ShouldBe(bearer, 2, 2, CardSubtype.Goblin, CardSubtype.Warrior, CardSubtype.Shapeshifter);
    }

    // CR 704.5g: the damage it has is measured against the toughness it now has.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task ADamagedOneDiesAsItTakesASmallerToughness(string name)
    {
        using var game = Table();
        var victim = game.Place(game.Bob, "Goblin Piker");
        game.Script(game.Alice).QueueTargets([victim]);
        game.Script(game.Alice).QueueYesNo(true);
        var bearer = (Permanent)game.Enter(game.Alice, name);
        bearer.MarkDamage(1);

        await game.ResolveAsync();

        victim.Zone.Should().Be(ZoneType.Exile);
        bearer.Zone.Should().Be(ZoneType.Graveyard);
    }

    // The bot looks ahead in a fork: the copy reads its own exiled card.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task AForkedGameReadsItsOwnCard(string name)
    {
        using var game = Table();
        var victim = game.Place(game.Bob, "Goblin Piker");
        var bearer = await Enter(game, name, victim);
        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();

        using (fork.Driver.Open())
        {
            var there = (Permanent)fork.State.CardMap[bearer.InstanceId];
            ShouldBe(there, 2, 1, CardSubtype.Goblin, CardSubtype.Warrior, CardSubtype.Shapeshifter);
            var card = fork.State.CardMap[victim.InstanceId];
            fork.Game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Graveyard, card.Owner!);
            ShouldBe(there, 2, 4, CardSubtype.Shapeshifter);
        }

        ShouldBe(bearer, 2, 1, CardSubtype.Goblin, CardSubtype.Warrior, CardSubtype.Shapeshifter);
    }

    // CR 608.2h: cast, then thrown with Fling: the damage is the power it last had, the exiled card's.
    [Fact]
    public async Task ASacrificedDuplicantsPowerIsTheOneItLastHad()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Duplicant", "Fling"], Battlefield: [.. Enumerable.Repeat("Mountain", 8)]),
            new Seat(Battlefield: ["Hill Giant"]));
        var duplicant = (Permanent)table.In(table.Alice, ZoneType.Hand, "Duplicant");
        var fling = table.In(table.Alice, ZoneType.Hand, "Fling");
        var giant = table.In(table.Bob, ZoneType.Battlefield, "Hill Giant");
        table.PreferTargets.Add(giant.InstanceId);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(duplicant), () =>
        {
            giant.Zone.Should().Be(ZoneType.Exile);
            ShouldBe(duplicant, 3, 3, CardSubtype.Giant, CardSubtype.Shapeshifter);
            table.PreferTargets.Clear();
            return LiveTable.Cast(fling);
        }, () => null));

        table.Problems.Should().BeEmpty();
        duplicant.Zone.Should().Be(ZoneType.Graveyard);
        table.Bob.LifeTotal.Should().Be(17);
    }
}
