using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using FluentAssertions;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 117.1a, 709.3a, 716.3b — a card read as another face (a split half, an inset) has that face's timing:
/// its own type and Flash, and the permissions that cover that spell. Flash on the front is not lent to it.
/// Every case asks both the offer and the real cast.
/// </summary>
public sealed class FaceCastTimingInAGameTests
{
    private static readonly string[] Library = ["Forest", "Island", "Mountain", "Swamp", "Plains", "Shock"];

    private static TestGame NewGame(string[]? library = null)
    {
        var seat = new TestSeat(Deck: library ?? Library);
        return new(seat, seat);
    }

    private static SpellDef Draw => new(default, new EffectDef.Draw(QuantityDef.Of(1)));

    private static CardDefinition Adventurer(CardType insetType = CardType.Sorcery, bool flashFront = false,
        bool flashInset = false, CardType frontType = CardType.Creature, string frontCost = "{4}{U}")
    {
        var front = new FaceDef(
            new PrintedFace("Test Drake", frontCost, Seq.Of(frontType), default, default,
                frontType == CardType.Creature ? 3 : null, frontType == CardType.Creature ? 3 : null),
            flashFront ? Seq.Of<Layers.AbilityDef>(new Layers.AbilityDef.Keyword("Flash")) : default);
        var inset = new FaceDef(
            new PrintedFace("Test Gust", "{1}{G}", Seq.Of(insetType), Seq.Of(CardSubtype.Adventure), default),
            flashInset ? Seq.Of<Layers.AbilityDef>(new Layers.AbilityDef.Keyword("Flash")) : default, Draw);
        return new("Test Drake // Test Gust", Layout.Adventure, Seq.Of(front, inset));
    }

    private static Card Give(TestGame game, CardDefinition definition, ZoneType zone = ZoneType.Hand) =>
        game.Place(game.Alice, (Card)DefinitionBuild.Build(definition,
            new CardBuildContext(game.Alice, null, game.Services)), zone);

    private static Card Card(TestGame game, string name, ZoneType zone = ZoneType.Hand) =>
        game.Place(game.Alice, (Card)game.Game.CreateCard(game.Alice, name), zone);

    /// <summary>Alice's Teferi resolves its +1: she may cast sorcery spells as though they had flash
    /// until her next turn.</summary>
    private static async Task TeferiGivesSorceriesFlash(TestGame game)
    {
        var teferi = game.Enter(game.Alice, "Teferi, Time Raveler");
        game.SetTurn(game.Alice);
        var plusOne = teferi.Abilities.OfType<LoyaltyAbility>().First();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(plusOne, []))).Should().BeTrue();
        await game.ResolveAsync();
    }

    /// <summary>A permission over Alice's sorcery spells that the test can take away again, as its
    /// source leaving would.</summary>
    private static object PermitSorceries(TestGame game)
    {
        var token = new object();
        using var scope = game.Game.EnterScope();
        FlashGrantRegistry.AddGrant(token, card => card.Owner == game.Alice && card.HasType(CardType.Sorcery));
        return token;
    }

    private static void Withdraw(TestGame game, object permission)
    {
        using var scope = game.Game.EnterScope();
        FlashGrantRegistry.RemoveGrant(permission);
    }

    private static void BobsUpkeep(TestGame game) => game.SetTurn(game.Bob, StepStateType.Upkeep, 2);

    private static CastOption[] Options(TestGame game, Card card)
    {
        // The priority offer's own two steps: the candidates, then each one run dry.
        using var scope = game.Game.EnterScope();
        var context = game.Context(game.Alice);
        var dry = new OfferDryRun(context, game.Services.Effects, game.Alice);
        return CastOptions.Candidates(game.Alice, context)
            .Where(o => o.Card == card && dry.WhyNotCast(card, o.Alternative, o.Additional, o.BackFace == true) is null).ToArray();
    }

    private static Task<bool> Cast(TestGame game, Card card, IAlternativeCost? way) =>
        game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: way));

    private static AdventureAlternativeCost Inset(Card card) => new(card.AdventureSpec!);

    /// <summary>The offer lists the inset exactly when the real cast accepts it.</summary>
    private static async Task InsetIs(TestGame game, Card card, bool castable, string because)
    {
        game.AddMana(game.Alice, "1G");
        Options(game, card).Any(o => o.Alternative is AdventureAlternativeCost).Should().Be(castable, because);
        (await Cast(game, card, Inset(card))).Should().Be(castable, because);
    }

    [Fact]
    public async Task ASorceryInset_UnderASorceryFlashPermission_IsCastOnAnOpponentsTurn()
    {
        using var game = NewGame();
        await TeferiGivesSorceriesFlash(game);
        var card = Give(game, Adventurer());
        BobsUpkeep(game);

        await InsetIs(game, card, castable: true, "sorcery spells have flash");

        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public async Task ASorceryInset_WithoutAPermission_IsNotCastOnAnOpponentsTurn()
    {
        using var game = NewGame();
        var card = Give(game, Adventurer());
        BobsUpkeep(game);

        await InsetIs(game, card, castable: false, "a sorcery (CR 117.1a)");
    }

    [Fact]
    public async Task APermissionForCreatureSpells_DoesNotCoverTheSorceryInset()
    {
        using var game = NewGame();
        game.Enter(game.Alice, "Yeva, Nature's Herald");
        var card = Give(game, Adventurer(frontCost: "{4}{G}"));
        BobsUpkeep(game);

        await InsetIs(game, card, castable: false, "the inset is not a creature spell (CR 716.3b)");
        game.AddMana(game.Alice, "4G");
        Options(game, card).Select(o => o.Kind).Should().Equal([CastOptions.NormalKind], "the green front has flash");
    }

    [Fact]
    public async Task AFlashFront_IsOfferedOnAnOpponentsTurn_AndLendsItsSorceryInsetNothing()
    {
        using var game = NewGame();
        var card = Give(game, Adventurer(flashFront: true));
        BobsUpkeep(game);
        game.AddMana(game.Alice, "4U1G");

        Options(game, card).Select(o => o.Kind).Should().Equal(CastOptions.NormalKind);
        (await Cast(game, card, Inset(card))).Should().BeFalse("the inset does not have the front's flash");
        (await Cast(game, card, null)).Should().BeTrue("the front has flash");
    }

    [Fact]
    public async Task AnInsetsOwnFlash_LetsItBeCastOnAnOpponentsTurn()
    {
        using var game = NewGame();
        var card = Give(game, Adventurer(flashInset: true));
        BobsUpkeep(game);

        await InsetIs(game, card, castable: true, "the inset itself has flash (CR 702.8a)");
    }

    [Fact]
    public async Task AnInstantInset_OnACreatureFront_IsCastOnAnOpponentsTurn()
    {
        using var game = NewGame();
        var card = Give(game, Adventurer(CardType.Instant));
        BobsUpkeep(game);

        await InsetIs(game, card, castable: true, "an instant");
    }

    [Fact]
    public async Task APlayerLimitedToSorceryTiming_CannotCastAnInstantInsetOnAnOpponentsTurn()
    {
        using var game = NewGame();
        game.Enter(game.Bob, "Teferi, Time Raveler");
        var card = Give(game, Adventurer(CardType.Instant));
        BobsUpkeep(game);

        await InsetIs(game, card, castable: false, "only any time they could cast a sorcery (CR 601.3)");
    }

    [Fact]
    public async Task APermissionThatLeftBeforeTheCast_NoLongerApplies()
    {
        using var game = NewGame();
        var permission = PermitSorceries(game);
        var card = Give(game, Adventurer());
        BobsUpkeep(game);
        Withdraw(game, permission);

        await InsetIs(game, card, castable: false, "nothing gives flash now");
    }

    [Fact]
    public async Task APermissionThatLeftAfterTheCast_DoesNotStopTheSpellResolving()
    {
        using var game = NewGame();
        var permission = PermitSorceries(game);
        var card = Give(game, Adventurer());
        BobsUpkeep(game);
        await InsetIs(game, card, castable: true, "sorcery spells have flash");

        Withdraw(game, permission);
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData("{1}{G}{U}", false)]
    [InlineData("{4}{W}{U}", true)]
    public async Task ASorcerySplitHalf_IsCastWithAPermission_AndNotWithout(string mana, bool right)
    {
        foreach (var (permission, mine) in new[] { (false, true), (false, false), (true, false) })
        {
            using var game = NewGame();
            if (permission) await TeferiGivesSorceriesFlash(game);
            var card = Card(game, "Beck // Call");
            if (mine) game.SetTurn(game.Alice);
            else BobsUpkeep(game);
            game.AddMana(game.Alice, mana);
            var castable = mine || permission;
            var label = right ? "Cast Call" : "Cast Beck";

            var option = Options(game, card).SingleOrDefault(o => o.Label == label);

            (option is not null).Should().Be(castable, $"{label}: own turn {mine}, permission {permission}");
            var way = right ? new SplitCardCastCost(SplitCards.For(card)!, fused: false) : null;
            (await Cast(game, card, way)).Should().Be(castable, $"{label}: own turn {mine}, permission {permission}");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFaceDownCreatureSpell_IsCastOnAnOpponentsTurn_OnlyUnderACreaturePermission(bool permission)
    {
        using var game = NewGame();
        if (permission) game.Enter(game.Alice, "Vivien, Champion of the Wilds");
        // A real print's own face-down binding on a playable creature card (CR 702.37).
        var card = (Permanent)Card(game, "Grizzly Bears");
        var binding = Card(game, "Canyon Lurkers", ZoneType.Exile).Abilities.OfType<FaceDownCastAbility>().Single();
        card.AddAbility(binding.Definition.CreateAbility(card, game.Alice));
        BobsUpkeep(game);
        game.AddMana(game.Alice, "3");

        var morph = Options(game, card).SingleOrDefault(o => o.Kind == CastOptions.MorphKind);

        (morph is not null).Should().Be(permission, "a face-down spell is a creature spell (CR 708.4)");
        if (morph is not null) (await Cast(game, card, morph.Alternative)).Should().BeTrue();
    }

    /// <summary>The command kinds of the window decide whether it is passed automatically, so they are
    /// judged as the cast is.</summary>
    [Theory]
    [InlineData("inset", false, false)]
    [InlineData("inset", true, true)]
    [InlineData("split", false, false)]
    [InlineData("split", true, true)]
    [InlineData("Divination", false, false)]
    [InlineData("Divination", true, true)]
    public async Task TheWindowOffersASpellCast_ExactlyWhenAPermissionCoversASpell(string held, bool permission, bool offered)
    {
        using var game = NewGame();
        if (permission) await TeferiGivesSorceriesFlash(game);
        _ = held switch
        {
            "inset" => Give(game, Adventurer()),
            "split" => Card(game, "Beck // Call"),
            _ => Card(game, held),
        };
        BobsUpkeep(game);

        using var scope = game.Game.EnterScope();
        PriorityKinds.Build(game.Context(game.Alice)).Contains(typeof(CastSpellCommand)).Should().Be(offered);
    }

    [Theory]
    [InlineData(TopPlayFilter.Any, true)]
    [InlineData(TopPlayFilter.Creatures, false)]
    [InlineData(TopPlayFilter.Lands, false)]
    [InlineData(TopPlayFilter.Colorless, false)]
    public async Task ALandsInset_FromTheTopOfTheLibrary_NeedsAPermissionForThatSpell(TopPlayFilter filter, bool castable)
    {
        using var game = NewGame(library: []);
        var card = Give(game, Adventurer(frontType: CardType.Land), ZoneType.Library);
        using (game.Game.EnterScope())
        {
            game.Alice.Zones.Library.GetCards().First().Should().BeSameAs(card);
            LibraryTopPlayPermissions.AddGrant(new object(), game.Alice, filter);
        }

        await InsetIs(game, card, castable, $"{filter}");

        Options(game, card).Should().NotContain(o => o.Alternative == null, "a land is played, never cast (CR 305.9)");
    }

    /// <summary>A permission over every spell that is not a creature spell.</summary>
    private static void PermitNoncreatureSpells(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        FlashGrantRegistry.AddGrant(new object(), card => !card.HasType(CardType.Creature));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    public async Task ARoomsDoor_IsCastOnAnOpponentsTurn_OnlyUnderAPermission(bool permission, int door)
    {
        using var game = NewGame();
        if (permission) PermitNoncreatureSpells(game);
        var room = Card(game, "Bottomless Pool // Locker Room");
        BobsUpkeep(game);
        game.AddMana(game.Alice, "{4}{U}");
        var id = door == 0 ? CastOptions.SplitLeftId : CastOptions.SplitRightId;

        Options(game, room).Any(o => o.Id == id).Should().Be(permission, "an enchantment spell (CR 709.5)");
        Offered(game).Should().Be(permission);
        (await Cast(game, room, new RoomDoorCastCost(room.PrintedDefinition!, door))).Should().Be(permission);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFusedSorcery_IsCastOnAnOpponentsTurn_OnlyUnderAPermission(bool permission)
    {
        using var game = NewGame();
        if (permission) await TeferiGivesSorceriesFlash(game);
        var card = Card(game, "Beck // Call");
        BobsUpkeep(game);
        game.AddMana(game.Alice, "{4}{G}{U}{W}{U}");

        // The fused spell lists its halves as two modes, both chosen.
        game.Script(game.Alice).QueueModes(0, 1);

        Options(game, card).Any(o => o.Kind == CastOptions.FuseKind).Should().Be(permission, "CR 702.102c");
        (await Cast(game, card, new SplitCardCastCost(SplitCards.For(card)!, fused: true))).Should().Be(permission);
    }

    /// <summary>The back is an artifact spell and the front a creature spell (CR 712.6).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AModalBackFace_IsCastOnAnOpponentsTurn_UnderAPermissionForThatSpellOnly(bool permission)
    {
        using var game = NewGame();
        if (permission) PermitNoncreatureSpells(game);
        var card = Card(game, "Birgi, God of Storytelling");
        BobsUpkeep(game);
        game.AddMana(game.Alice, "{4}{R}{R}");

        Options(game, card).Select(o => o.BackFace).Should().Equal(permission ? new bool?[] { true } : []);
        Offered(game).Should().Be(permission);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], MdfcBackFace: true))).Should().Be(permission);
    }

    private static bool Offered(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        return PriorityKinds.Build(game.Context(game.Alice)).Contains(typeof(CastSpellCommand));
    }

    /// <summary>CR 708.4: the face-down spell is colorless, its green front is not.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheWindowOffersAFaceDownCast_UnderAPermissionOnlyThatSpellMeets(bool permission)
    {
        using var game = NewGame();
        if (permission)
        {
            using var scope = game.Game.EnterScope();
            FlashGrantRegistry.AddGrant(new object(), card => CardColors.GetColors(card).Count == 0);
        }
        var card = (Permanent)Card(game, "Grizzly Bears");
        var binding = Card(game, "Canyon Lurkers", ZoneType.Exile).Abilities.OfType<FaceDownCastAbility>().Single();
        card.AddAbility(binding.Definition.CreateAbility(card, game.Alice));
        BobsUpkeep(game);
        game.AddMana(game.Alice, "3");

        Options(game, card).Any().Should().Be(permission);
        Offered(game).Should().Be(permission);
    }

    /// <summary>CR 305.9: a permission that only the land itself meets lets nothing be cast, and one with a
    /// price of its own casts the inset at that price (CR 716.3a).</summary>
    [Theory]
    [InlineData(TopPlayFilter.Any, false, true)]
    [InlineData(TopPlayFilter.Colorless, false, false)]
    [InlineData(TopPlayFilter.Any, true, true)]
    public void TheWindowOffersALandsInsetFromTheLibrary_ExactlyWhenItIsOffered(TopPlayFilter filter, bool ownPrice, bool offered)
    {
        using var game = NewGame(library: []);
        var card = Give(game, Adventurer(frontType: CardType.Land, frontCost: ""), ZoneType.Library);
        using (game.Game.EnterScope())
            LibraryTopPlayPermissions.AddGrant(new object(), game.Alice, filter,
                topCastAltCostFactory: ownPrice ? () => new PayLifeEqualToManaValueAlternativeCost() : null);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1G");

        Options(game, card).Any().Should().Be(offered);
        Offered(game).Should().Be(offered);
    }
}
