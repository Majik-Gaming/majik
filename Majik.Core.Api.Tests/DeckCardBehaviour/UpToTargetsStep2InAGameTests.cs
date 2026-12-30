using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

// #5801 (step 2 of #4353) — "up to N target" on a graveyard card or a
// permanent, in real games: the targets are chosen as the spell is cast, the
// ability activated or put on the stack (CR 601.2c, 602.2b, 603.3d), none may
// be chosen (CR 115.1b), and they are checked again as it resolves
// (CR 608.2b). A card in a graveyard can have no hexproof or protection
// (CR 702.11b, 702.16b), so those are tested only for Phelia and Drakuseth.

internal static class UpToGame
{
    public static TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Wastes", 10)]);

    public static void Move(TestGame game, ICard card, ZoneType to) =>
        game.Services.Zones.MoveCard(card, card.Zone, to, card.Owner);

    /// <summary><paramref name="meanwhile"/> happens at <paramref name="player"/>'s
    /// first priority in <paramref name="step"/>: with what was announced or
    /// triggered still on the stack.</summary>
    public static void Meanwhile(TestGame game, Player player, StepStateType step, Action meanwhile) =>
        game.Script(player).QueuePriorityAt(step, _ =>
        {
            meanwhile();
            return PriorityAction.Pass;
        });

    /// <summary>The damage marked on each of <paramref name="creatures"/> after combat, before
    /// the cleanup step removes it (CR 514.2). Filled as the turn runs.</summary>
    public static List<int> DamageAfterCombat(TestGame game, Player active, params Permanent[] creatures)
    {
        var marked = new List<int>();
        Meanwhile(game, active, StepStateType.PostCombatMain,
            () => marked.AddRange(creatures.Select(creature => creature.MarkedDamage)));
        return marked;
    }

    public static void Attacks(TestGame game, Player attacker, Player defender, Permanent creature) =>
        game.Script(attacker).QueueAttackers(new CombatPlan([new AttackerDeclaration(creature, defender)]));
}

public sealed class ConjurersBaubleInAGameTests
{
    private const string Bauble = "Conjurer's Bauble";

    private static async Task<bool> Activate(TestGame game, ICard bauble, params object[] targets)
    {
        game.Script(game.Alice).QueueTargets(targets);
        var ability = bauble.Abilities.OfType<ActivatedAbility>().Single();
        return await game.ActAsync(game.Alice, new PriorityAction.ActivateAbility(ability, []));
    }

    [Fact]
    [Validates(Bauble, 1)]
    public async Task Rule602_2b_ForNoMana_ItBottomsTheTargetCard_AndDraws()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var bauble = game.Place(game.Alice, Bauble);
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Graveyard);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Bob, "Hill Giant", ZoneType.Graveyard);

        (await Activate(game, bauble, bears)).Should().BeTrue("the printed cost is {T} and a sacrifice, no mana");

        bauble.Zone.Should().Be(ZoneType.Graveyard, "the sacrifice is a cost (CR 701.21a)");
        var request = game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Subject;
        (request.MinTargets, request.MaxTargets).Should().Be((0, 1));
        request.LegalCandidates.Should().BeEquivalentTo(new object[] { bolt, bears },
            "only cards in your graveyard, and the Bauble is not there as targets are chosen (CR 601.2c, 601.2h)");

        await game.ResolveAsync();

        game.Alice.Zones.Library.GetCards().Last().Should().BeSameAs(bears);
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle();
        bolt.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Rule115_1b_WithNoTarget_ItStillDraws(bool cardInGraveyard)
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var bauble = game.Place(game.Alice, Bauble);
        var bears = cardInGraveyard ? game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard) : null;

        (await Activate(game, bauble)).Should().BeTrue();
        await game.ResolveAsync();

        var request = game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Subject;
        (request.MinTargets, request.MaxTargets).Should().Be((0, 1));
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle();
        game.Alice.Zones.Library.GetCards().Should().HaveCount(9);
        if (bears is not null) bears.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task Rule608_2b_ItsOnlyTargetGone_NothingIsDrawn()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var bauble = game.Place(game.Alice, Bauble);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);

        (await Activate(game, bauble, bears)).Should().BeTrue();
        UpToGame.Move(game, bears, ZoneType.Exile);
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Exile);
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheOnlyCardPutOnTheBottomIsTheCardDrawn(bool fourSeats)
    {
        using var game = new TestGame(carol: fourSeats ? new() : null, dave: fourSeats ? new() : null);
        var bauble = game.Place(game.Alice, Bauble);
        var target = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.Alice.Zones.Library.GetCards().Should().BeEmpty();

        (await Activate(game, bauble, target)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Should().ContainSingle().Which.Should().BeSameAs(target);
        game.Alice.HasLost.Should().BeFalse();
    }

    [Fact]
    public async Task Rule115_1_ThreeSeats_OnlyItsControllersGraveyardIsOffered()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat(), carol: UpToGame.Seat());
        var bauble = game.Place(game.Alice, Bauble);
        var mine = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Bob, "Hill Giant", ZoneType.Graveyard);
        game.Place(game.Carol, "Lightning Bolt", ZoneType.Graveyard);

        (await Activate(game, bauble, mine)).Should().BeTrue();
        await game.ResolveAsync();

        game.Script(game.Alice).TargetRequestsSeen.Single().LegalCandidates.Should().Equal(mine);
        mine.Zone.Should().Be(ZoneType.Library);
    }

    [Fact]
    public async Task ABotWithACardInItsGraveyardStillTakesIt()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var bauble = game.Place(game.Alice, Bauble);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Burn")));
        var ability = bauble.Abilities.OfType<ActivatedAbility>().Single();

        (await game.ActAsync(game.Alice, new PriorityAction.ActivateAbility(ability, []))).Should().BeTrue();
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Library);
    }
}

public sealed class HeritageReclamationInAGameTests
{
    private const string Heritage = "Heritage Reclamation";

    /// <summary>The printed modes, by the index a player answers with.</summary>
    private const int ArtifactMode = 0, EnchantmentMode = 1, ExileMode = 2;

    /// <summary>Cast by Alice with mana in her pool, the mode and its targets queued.</summary>
    private static async Task<ICard> Cast(TestGame game, int mode, params object[] targets)
    {
        var card = game.Place(game.Alice, Heritage, ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        game.Script(game.Alice).QueueMode(mode);
        game.Script(game.Alice).QueueTargets(targets);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue(
            string.Join("; ", game.Script(game.Alice).ActionsReversed));
        return card;
    }

    // Regression guard: the destroy modes held before this change too.
    [Theory]
    [InlineData(ArtifactMode, "Sol Ring", "Pacifism")]
    [InlineData(EnchantmentMode, "Pacifism", "Sol Ring")]
    [Validates(Heritage, 1, 1, 2)]
    public async Task Rule701_8_ADestroyModeDestroysItsTarget(int mode, string destroyed, string kept)
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var target = game.Place(game.Bob, destroyed);
        var other = game.Place(game.Bob, kept);
        // An Aura needs something to enchant, or it goes to the graveyard (CR 704.5m).
        var aura = (Permanent)(destroyed == "Pacifism" ? target : other);
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        aura.AttachTo(bears);

        await Cast(game, mode, target);
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Graveyard);
        other.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty("only the third mode draws");
        var request = game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Subject;
        (request.MinTargets, request.MaxTargets).Should().Be((1, 1));
    }

    [Fact]
    [Validates(Heritage, 1, 3)]
    public async Task Rule601_2c_TheExileModeExilesTheTargetCard_AndDraws()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var theirs = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);

        await Cast(game, ExileMode, theirs);
        await game.ResolveAsync();

        theirs.Zone.Should().Be(ZoneType.Exile);
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle();
        var request = game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Subject;
        (request.MinTargets, request.MaxTargets).Should().Be((0, 1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Validates(Heritage, 1, 3)]
    public async Task Rule115_1b_TheExileModeWithNoTarget_IsCast_AndDraws(bool cardInAGraveyard)
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var theirs = cardInAGraveyard ? game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard) : null;

        await Cast(game, ExileMode);
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Should().ContainSingle();
        if (theirs is not null) theirs.Zone.Should().Be(ZoneType.Graveyard);
    }

    // Regression guard: held before this change too.
    [Fact]
    public async Task Rule608_2b_ItsOnlyTargetGone_ItDoesNotResolve_AndNothingIsDrawn()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var theirs = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);

        var heritage = await Cast(game, ExileMode, theirs);
        UpToGame.Move(game, theirs, ZoneType.Hand);
        await game.ResolveAsync();

        theirs.Zone.Should().Be(ZoneType.Hand);
        heritage.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Fact]
    public async Task Rule707_10_ACopyOfACastWithNoTarget_HasNone_AndDrawsForItsOwnController()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var theirs = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var reverberate = game.Place(game.Bob, "Reverberate", ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        await Cast(game, ExileMode);
        var spell = StackEntry.Unwrap(game.Services.Stack.Top!);

        (await game.CastAsync(game.Bob, reverberate, spell)).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.Zones.Hand.GetCards().Should().ContainSingle("Bob's copy draws for Bob");
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle();
        theirs.Zone.Should().Be(ZoneType.Graveyard);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    // Regression guard: held before this change too.
    [Fact]
    public async Task Rule115_4_ThreeSeats_ACardInTheThirdPlayersGraveyardIsExiled()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat(), carol: UpToGame.Seat());
        var carols = game.Place(game.Carol, "Grizzly Bears", ZoneType.Graveyard);

        await Cast(game, ExileMode, carols);
        await game.ResolveAsync();

        carols.Zone.Should().Be(ZoneType.Exile);
    }
}

public sealed class SlogurkInAGameTests
{
    private const string Slogurk = "Slogurk, the Overslime";

    private static Card[] LandsIn(TestGame game, Player player, params string[] names) =>
        [.. names.Select(name => game.Place(player, name, ZoneType.Graveyard))];

    private static async Task Dies(TestGame game, ICard slogurk)
    {
        game.Leave(slogurk, ZoneType.Graveyard);
        await game.ResolveAsync();
    }

    private static TargetRequest Asked(TestGame game) =>
        game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Subject;

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    [Validates(Slogurk, 4)]
    public async Task Rule603_3d_WhenItLeaves_TheChosenLandsReturn_AndNoOthers(int chosen)
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var slogurk = game.Place(game.Alice, Slogurk);
        var lands = LandsIn(game, game.Alice, "Forest", "Island", "Mountain", "Plains");
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        LandsIn(game, game.Bob, "Swamp");
        var picks = lands.AsEnumerable().Reverse().Take(chosen).ToArray();
        game.Script(game.Alice).QueueTargets([.. picks]);

        await Dies(game, slogurk);

        var request = Asked(game);
        (request.MinTargets, request.MaxTargets).Should().Be((0, 3));
        request.LegalCandidates.Should().BeEquivalentTo(lands, "land cards from your graveyard");
        game.Alice.Zones.Hand.GetCards().Should().BeEquivalentTo(picks);
        lands.Except(picks).Should().OnlyContain(land => land.Zone == ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task Rule601_2c_AFourthLandCannotBeChosen()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var slogurk = game.Place(game.Alice, Slogurk);
        var lands = LandsIn(game, game.Alice, "Forest", "Island", "Mountain", "Plains");
        game.Script(game.Alice).QueueTargets([.. lands]);
        game.Script(game.Alice).QueueTargets([.. lands.Take(3)]);

        await Dies(game, slogurk);

        game.Script(game.Alice).TargetRequestsSeen.Should().HaveCount(2, "four are refused and asked again (CR 603.3d)");
        game.Alice.Zones.Hand.GetCards().Should().BeEquivalentTo(lands.Take(3));
        lands[3].Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task Rule608_2b_OneOfTwoTargetsGone_TheOtherReturns()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var slogurk = game.Place(game.Alice, Slogurk);
        var lands = LandsIn(game, game.Alice, "Forest", "Island", "Mountain", "Plains");
        game.Script(game.Alice).QueueTargets([lands[2], lands[3]]);
        UpToGame.Meanwhile(game, game.Alice, StepStateType.PreCombatMain,
            () => UpToGame.Move(game, lands[2], ZoneType.Exile));

        await Dies(game, slogurk);

        lands.Select(land => land.Zone).Should().Equal(
            ZoneType.Graveyard, ZoneType.Graveyard, ZoneType.Exile, ZoneType.Hand);
    }

    [Fact]
    public async Task Rule115_1b_WithNoLandCard_ItStillResolves()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var slogurk = game.Place(game.Alice, Slogurk);
        game.Script(game.Alice).QueueTargets([]);

        await Dies(game, slogurk);

        Asked(game).LegalCandidates.Should().BeEmpty();
        game.Services.Stack.IsEmpty.Should().BeTrue();
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Fact]
    public async Task Rule109_5_ThreeSeats_AStolenSlogurkReturnsLandsOfTheControllerItLeftUnder()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat(), carol: UpToGame.Seat());
        var slogurk = (Permanent)game.Place(game.Bob, Slogurk);
        for (var i = 0; i < 5; i++) game.Place(game.Alice, "Mountain");
        var conscripts = game.Place(game.Alice, "Zealous Conscripts", ZoneType.Hand);
        var mine = LandsIn(game, game.Alice, "Forest");
        var bobs = LandsIn(game, game.Bob, "Island");
        LandsIn(game, game.Carol, "Swamp");
        (await game.CastAsync(game.Alice, conscripts)).Should().BeTrue();
        game.Script(game.Alice).QueueTargets([slogurk]);
        await game.ResolveAsync();
        slogurk.Controller.Should().BeSameAs(game.Alice);
        game.Script(game.Alice).QueueTargets([.. mine]);

        await Dies(game, slogurk);

        game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates.Should().Equal(mine);
        mine[0].Zone.Should().Be(ZoneType.Hand);
        bobs[0].Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task Rule707_2_ACopyHasTheSameLeaveTrigger_ForItsOwnController()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var original = game.Place(game.Alice, Slogurk);
        var alices = LandsIn(game, game.Alice, "Forest");
        var bobs = LandsIn(game, game.Bob, "Island", "Swamp");
        game.Script(game.Bob).QueueFromBattlefield(original);
        var image = await game.EnterAsync(game.Bob, "Phantasmal Image");
        game.Script(game.Bob).QueueTargets([bobs[1]]);

        await Dies(game, image);

        bobs.Select(land => land.Zone).Should().Equal(ZoneType.Graveyard, ZoneType.Hand);
        alices[0].Zone.Should().Be(ZoneType.Graveyard);
    }

    // Regression guard: the lands came back by themselves before; the bot now chooses them.
    [Fact]
    public async Task ABotStillReturnsItsLands()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var slogurk = game.Place(game.Alice, Slogurk);
        var lands = LandsIn(game, game.Alice, "Forest", "Island", "Mountain", "Plains");
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Burn")));

        await Dies(game, slogurk);

        // A bot with priority may play one of the returned lands.
        lands.Count(land => land.Zone != ZoneType.Graveyard).Should().Be(3);
    }
}

public sealed class PheliaInAGameTests
{
    private const string Phelia = "Phelia, Exuberant Shepherd";

    private static Permanent On(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rule601_2c_UpToOne_NoneMayBeChosen(bool anotherPermanent)
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var phelia = On(game, game.Alice, Phelia);
        var bears = anotherPermanent ? On(game, game.Bob, "Grizzly Bears") : null;
        UpToGame.Attacks(game, game.Alice, game.Bob, phelia);
        game.Script(game.Alice).QueueTargets([]);

        await game.RunTurnAsync(game.Alice);

        var request = game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Subject;
        (request.MinTargets, request.MaxTargets).Should().Be((0, 1));
        if (bears is not null) bears.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Stack.IsEmpty.Should().BeTrue();
        game.Bob.LifeTotal.Should().Be(18);
    }

    // Regression guard: hexproof and protection already applied to this request;
    // a land, and Phelia itself ("other"), are not offered either.
    [Fact]
    public async Task Rule702_11b_ThreeSeats_HexproofAndProtectionAreNotOffered_AndTheThirdSeatsPermanentIs()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat(), carol: UpToGame.Seat());
        var phelia = On(game, game.Alice, Phelia);
        On(game, game.Bob, "Slippery Bogle");
        On(game, game.Bob, "Black Knight");
        On(game, game.Bob, "Forest");
        var carols = On(game, game.Carol, "Grizzly Bears");
        UpToGame.Attacks(game, game.Alice, game.Bob, phelia);
        game.Script(game.Alice).QueueTargets([carols]);
        var exiled = false;
        UpToGame.Meanwhile(game, game.Alice, StepStateType.PostCombatMain,
            () => exiled = carols.Zone == ZoneType.Exile);

        await game.RunTurnAsync(game.Alice);

        game.Script(game.Alice).TargetRequestsSeen.Single().LegalCandidates.Should().Equal(carols);
        exiled.Should().BeTrue();
        carols.Zone.Should().Be(ZoneType.Battlefield, "it returns at the end step");
        carols.Controller.Should().BeSameAs(game.Carol);
    }

    // Regression guard: held before this change too.
    [Fact]
    public async Task Rule608_2b_ATargetThatLeftIsNotExiled()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var phelia = On(game, game.Alice, Phelia);
        var bears = On(game, game.Bob, "Grizzly Bears");
        UpToGame.Attacks(game, game.Alice, game.Bob, phelia);
        game.Script(game.Alice).QueueTargets([bears]);
        UpToGame.Meanwhile(game, game.Alice, StepStateType.DeclareAttackers,
            () => UpToGame.Move(game, bears, ZoneType.Hand));

        await game.RunTurnAsync(game.Alice);

        bears.Zone.Should().Be(ZoneType.Hand);
        game.Bob.Zones.Exile.GetCards().Should().BeEmpty();
    }
}

public sealed class DrakusethInAGameTests
{
    private const string Drakuseth = "Drakuseth, Maw of Flames";
    private static Permanent On(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheProductionGateAdmitsADrakusethCommanderDeck(int seats)
    {
        var repo = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Drakuseth], repo, seats).Should().BeEmpty();
        DeckCheck.Problems([new(Drakuseth, 1, IsCommander: true), new("Mountain", 99)], [],
            GameFormat.Commander, repo, seats).Should().BeEmpty();
    }



    /// <summary>Drakuseth attacks <paramref name="game"/>.Bob, its two requirements answered in turn.</summary>
    private static async Task Attacks(TestGame game, Permanent drakuseth, params object[][] answers)
    {
        UpToGame.Attacks(game, game.Alice, game.Bob, drakuseth);
        foreach (var answer in answers) game.Script(game.Alice).QueueTargets(answer);
        await game.RunTurnAsync(game.Alice);
    }

    private static List<TargetRequest> Asked(TestGame game) => game.Script(game.Alice).TargetRequestsSeen;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFirstDamageEventSeesBothRecipientsDamaged(bool fourSeats)
    {
        var extra = fourSeats ? UpToGame.Seat() : null;
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat(), carol: extra, dave: extra);
        var drakuseth = On(game, game.Alice, Drakuseth);
        var first = On(game, game.Bob, "Colossal Dreadmaw");
        var second = On(game, game.Bob, "Wall of Stone");
        var seen = new List<(int, int)>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(e =>
        {
            if (e.SourceCard == drakuseth && e.TargetCard is not null)
                seen.Add((first.MarkedDamage, second.MarkedDamage));
        });

        await Attacks(game, drakuseth, [first], [second]);

        seen.Should().Equal((4, 3), (4, 3));
    }

    [Fact]
    [Validates(Drakuseth, 2)]
    public async Task Rule601_2c_FourToTheFirstTarget_AndThreeToEachOfTwoOthers()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var drakuseth = On(game, game.Alice, Drakuseth);
        var first = On(game, game.Bob, "Colossal Dreadmaw");
        var second = On(game, game.Bob, "Craw Wurm");
        var marked = UpToGame.DamageAfterCombat(game, game.Alice, first, second);
        var dealt = game.Record<DamageDealtEvent>();

        await Attacks(game, drakuseth, [game.Bob], [first, second]);

        game.Bob.LifeTotal.Should().Be(20 - 4 - 7, "4 from the trigger and 7 combat damage");
        marked.Should().Equal(3, 3);
        dealt.Where(e => e.Amount is 3 or 4).Should().HaveCount(3)
            .And.OnlyContain(e => e.SourceCard == drakuseth, "Drakuseth deals the damage (CR 120.1)");
        Asked(game).Select(r => (r.MinTargets, r.MaxTargets)).Should().Equal((1, 1), (0, 2));
    }

    [Fact]
    [Validates(Drakuseth, 2)]
    public async Task Rule115_3_TheSameObjectCannotBeBothOtherTargets()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var drakuseth = On(game, game.Alice, Drakuseth);
        var dreadmaw = On(game, game.Bob, "Colossal Dreadmaw");

        var marked = UpToGame.DamageAfterCombat(game, game.Alice, dreadmaw);

        await Attacks(game, drakuseth, [game.Bob], [dreadmaw, dreadmaw], [dreadmaw]);

        Asked(game).Should().HaveCount(3, "a target chosen twice is refused and asked again (CR 603.3d)");
        marked.Should().Equal(3);
    }

    [Fact]
    [Validates(Drakuseth, 2)]
    public async Task Rule115_3_AnOtherTargetIsNotTheFirstTarget()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var drakuseth = On(game, game.Alice, Drakuseth);
        var dreadmaw = On(game, game.Bob, "Colossal Dreadmaw");

        var marked = UpToGame.DamageAfterCombat(game, game.Alice, dreadmaw);

        await Attacks(game, drakuseth, [dreadmaw], [dreadmaw], []);

        Asked(game)[1].LegalCandidates.Should().NotContain(dreadmaw).And.Contain(drakuseth,
            "\"other\" means other than the first target; Drakuseth itself is legal");
        marked.Should().Equal(4);
    }

    [Fact]
    [Validates(Drakuseth, 2)]
    public async Task Rule115_1b_NoneOfTheOtherTargetsMayBeChosen()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var drakuseth = On(game, game.Alice, Drakuseth);
        var dreadmaw = On(game, game.Bob, "Colossal Dreadmaw");

        var marked = UpToGame.DamageAfterCombat(game, game.Alice, dreadmaw);

        await Attacks(game, drakuseth, [dreadmaw], []);

        marked.Should().Equal(4);
        game.Bob.LifeTotal.Should().Be(13);
        Asked(game).Select(r => (r.MinTargets, r.MaxTargets)).Should().Equal((1, 1), (0, 2));
    }

    // Regression guard: the removed factory test dealt the first clause to a planeswalker.
    [Fact]
    public async Task Rule306_8_APlaneswalkerTargetLosesThatMuchLoyalty()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var drakuseth = On(game, game.Alice, Drakuseth);
        var walker = game.Place(game.Bob, new Planeswalker("Walker", "{3}", 9));
        var other = new Planeswalker("Other Walker", "{3}", 5);
        game.Place(game.Bob, other);

        await Attacks(game, drakuseth, [walker], [other]);

        walker.Loyalty.Should().Be(5);
        other.Loyalty.Should().Be(2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Rule608_2b_OneTargetGone_TheOthersTakeTheirDamage(bool theFirst)
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var drakuseth = On(game, game.Alice, Drakuseth);
        var first = On(game, game.Bob, "Colossal Dreadmaw");
        var other = On(game, game.Bob, "Craw Wurm");
        var gone = theFirst ? first : other;
        var left = theFirst ? other : first;
        UpToGame.Meanwhile(game, game.Alice, StepStateType.DeclareAttackers,
            () => UpToGame.Move(game, gone, ZoneType.Hand));
        var marked = UpToGame.DamageAfterCombat(game, game.Alice, left);

        await Attacks(game, drakuseth, [first], [other]);

        gone.Zone.Should().Be(ZoneType.Hand);
        marked.Should().Equal(theFirst ? 3 : 4);
    }

    [Fact]
    public async Task Rule115_4_ThreeSeats_FourToOnePlayerAndThreeToAnother()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat(), carol: UpToGame.Seat());
        var drakuseth = On(game, game.Alice, Drakuseth);

        await Attacks(game, drakuseth, [game.Bob], [game.Carol]);

        game.Bob.LifeTotal.Should().Be(9);
        game.Carol.LifeTotal.Should().Be(17);
    }

    // Regression guard: hexproof and protection already applied to this request.
    [Fact]
    public async Task Rule702_11b_AHexproofPlayerAndAProtectedCreatureAreNotOffered()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var drakuseth = On(game, game.Alice, Drakuseth);
        On(game, game.Bob, "Leyline of Sanctity");
        var firewalker = On(game, game.Bob, "Kor Firewalker");

        await Attacks(game, drakuseth, [drakuseth], []);

        Asked(game).Should().HaveCount(2);
        Asked(game)[0].LegalCandidates.Should().NotContain(game.Bob).And.NotContain(firewalker)
            .And.Contain(game.Alice);
        Asked(game)[1].LegalCandidates.Should().NotContain(game.Bob).And.NotContain(firewalker);
    }

    [Fact]
    public async Task Rule707_2_ACopyHasTheSameTrigger_ForItsOwnController()
    {
        using var game = new TestGame(UpToGame.Seat(), UpToGame.Seat());
        var original = On(game, game.Alice, Drakuseth);
        var dreadmaw = On(game, game.Alice, "Colossal Dreadmaw");
        game.Script(game.Bob).QueueFromBattlefield(original);
        var image = (Permanent)await game.EnterAsync(game.Bob, "Phantasmal Image");
        UpToGame.Attacks(game, game.Bob, game.Alice, image);
        game.Script(game.Bob).QueueTargets([game.Alice]);
        game.Script(game.Bob).QueueTargets([dreadmaw]);
        var marked = UpToGame.DamageAfterCombat(game, game.Bob, dreadmaw);

        await game.RunTurnAsync(game.Bob);

        game.Alice.LifeTotal.Should().Be(20 - 4 - 7);
        marked.Should().Equal(3);
    }
}
