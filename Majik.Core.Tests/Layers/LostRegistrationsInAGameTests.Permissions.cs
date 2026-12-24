using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Layers;

public sealed partial class LostRegistrationsInAGameTests
{
    // ---- zone play permissions (CR 305.1, 601.3, 611.3a)

    // What the offer and the judge both read.
    private static bool Offered(TestGame game, Player player, ICard card)
    {
        using var scope = game.Game.EnterScope();
        var context = game.Context(player);
        return PlayPermissions.Lands(player, game.Players, context.ActivePlayer).Contains(card)
            || PlayPermissions.Casts(player, game.Players, context.ActivePlayer, context.TurnNumber)
                .Any(cast => ReferenceEquals(cast.Card, card));
    }

    // The play or cast the offer makes of the card now.
    private static PriorityAction Action(TestGame game, Player player, Card card)
    {
        if (CurrentTypes.HasType(card, Majik.Core.Cards.Types.CardType.Land)) return new PriorityAction.PlayLand(card);
        using var scope = game.Game.EnterScope();
        var context = game.Context(player);
        var cast = PlayPermissions.Casts(player, game.Players, context.ActivePlayer, context.TurnNumber)
            .First(way => ReferenceEquals(way.Card, card));
        return new PriorityAction.CastSpell(card, [], AlternativeCost: cast.Cost);
    }

    // The cards a game's own build gives no rule to (uncalled-overload-losses.tsv) are built with the bus they need.
    private static async Task<Permanent> EnterWithItsRuleAsync(TestGame game, string name)
    {
        var bus = game.Services.EventBus;
        Card? built;
        using (game.Game.EnterScope())
            built = name switch
            {
                "Sigarda's Aid" => SigardasAidFactory.Create(game.Alice, bus, triggers: null),
                "Rattlechains" => RattlechainsFactory.Create(game.Alice, bus, triggers: null, continuousEffects: null),
                "Valley Floodcaller" => ValleyFloodcallerFactory.Create(game.Alice, bus, triggers: null),
                "Witchbane Orb" => WitchbaneOrbFactory.Create(game.Alice, bus, triggers: null),
                "Solitary Confinement" => SolitaryConfinementFactory.Create(game.Alice, bus, replacements: null, triggers: null),
                "Yawgmoth's Bargain" => YawgmothsBargainFactory.Create(game.Alice, registerSkipDraw: true).Card,
                _ => null,
            };
        if (name == "Rattlechains") game.Script(game.Alice).QueueTargets([built!]);
        var source = (Permanent)(built is null
            ? await game.EnterAsync(game.Alice, name)
            : await game.EnterAsync(game.Alice, built));
        await game.ResolveAsync();
        return source;
    }

    private static Card OnTopOfLibrary(TestGame game, Player player, string name)
    {
        var card = (Card)game.Game.CreateCard(player, name);
        game.Place(player, card, ZoneType.Library);
        using var scope = game.Game.EnterScope();
        player.Zones.Library.RemoveCard(card);
        ((Zone)player.Zones.Library).InsertCardAt(0, card);
        return card;
    }

    [Theory]
    [InlineData("Crucible of Worlds", "Forest", false)]
    [InlineData("Ramunap Excavator", "Forest", false)]
    [InlineData("Courser of Kruphix", "Forest", true)]
    [InlineData("Oracle of Mul Daya", "Forest", true)]
    [InlineData("Augur of Autumn", "Forest", true)]
    [InlineData("Glarb, Calamity's Augur", "Serra Angel", true)]
    [InlineData("Mystic Forge", "Sol Ring", true)]
    [InlineData("Bolas's Citadel", "Grizzly Bears", true)]
    [InlineData("Conspicuous Snoop", "Goblin Guide", true)]
    [InlineData("Lurrus of the Dream-Den", "Grizzly Bears", false)]
    [InlineData("Festival of Embers", "Lightning Bolt", false)]
    public async Task APermissionToPlayFromAZone_IsGoneWhileItsSourceHasNoAbilities_AndComesBack(
        string name, string card, bool fromLibrary)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = (Permanent)await game.EnterAsync(game.Alice, name);
        var subject = fromLibrary
            ? OnTopOfLibrary(game, game.Alice, card)
            : game.Place(game.Alice, card, ZoneType.Graveyard);
        Assert.True(Offered(game, game.Alice, subject), "permitted while it has its ability");
        var action = Action(game, game.Alice, subject);

        var lose = Lose(game, source);
        Assert.False(Offered(game, game.Alice, subject), "its source has no abilities");
        game.AddMana(game.Alice, "WWWUUUBBBRRRGGGG");
        Assert.False(await game.ActAsync(game.Alice, action), "the judge agrees");

        End(game, lose);
        Assert.True(Offered(game, game.Alice, subject), "it has its ability back");
        game.Script(game.Alice).QueueTargets([game.Bob]);
        Assert.True(await game.ActAsync(game.Alice, Action(game, game.Alice, subject)), "and it is taken");
    }

    [Theory]
    [InlineData("Lantern of Insight")]
    [InlineData("Oracle of Mul Daya")]
    public async Task ARevealOfTheTopCard_EndsWhileItsSourceHasNoAbilities(string name)
    {
        using var game = new TestGame();
        var source = (Permanent)await game.EnterAsync(game.Alice, name);
        bool Revealed() => Read(game, () => LibraryTopPlayPermissions.VisibilityOfTop(game.Alice) == LibraryTopVisibility.Public);
        Assert.True(Revealed());

        var lose = Lose(game, source);
        Assert.False(Revealed());

        End(game, lose);
        Assert.True(Revealed());
    }

    [Fact]
    public async Task ASpellAlreadyCastUnderAPermission_StillResolvesWhenTheSourceLosesItsAbility()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var lurrus = (Permanent)await game.EnterAsync(game.Alice, "Lurrus of the Dream-Den");
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.AddMana(game.Alice, "1G");
        Assert.True(await game.ActAsync(game.Alice, Action(game, game.Alice, (Card)bears)));

        Lose(game, lurrus);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, bears.Zone);
    }

    [Fact]
    public async Task AUsedOnceEachTurnPermission_IsNotUsedAgainAfterTheAbilityComesBack()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var lurrus = (Permanent)await game.EnterAsync(game.Alice, "Lurrus of the Dream-Den");
        var first = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.AddMana(game.Alice, "1G");
        Assert.True(await game.ActAsync(game.Alice, Action(game, game.Alice, (Card)first)));
        await game.ResolveAsync();
        var second = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var lose = Lose(game, lurrus);
        End(game, lose);
        Assert.False(Offered(game, game.Alice, second));
    }

    [Fact]
    public async Task ABlankCrucibleUnderAnotherController_PermitsNobodyUntilItHasItsAbility()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Bob);
        var crucible = (Permanent)await game.EnterAsync(game.Alice, "Crucible of Worlds");
        var lands = game.Players.ToDictionary(p => p, p => game.Place(p, "Forest", ZoneType.Graveyard));
        var lose = Lose(game, crucible);
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(crucible, game.Bob));
        await game.ResolveAsync();
        foreach (var player in game.Players) Assert.False(Offered(game, player, lands[player]));

        End(game, lose);
        foreach (var player in game.Players)
            Assert.Equal(ReferenceEquals(player, game.Bob), Offered(game, player, lands[player]));
    }

    [Fact]
    public async Task ACopyOfABlankCrucible_PermitsOnItsOwn()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var original = (Permanent)await game.EnterAsync(game.Alice, "Crucible of Worlds");
        var land = game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        Permanent token;
        using (game.Game.EnterScope())
            token = Majik.Core.Tokens.TokenFactory.CreateCopies(original, game.Alice, 1, game.Services.Zones).Single();
        await game.ResolveAsync();

        var lose = Lose(game, original);
        Assert.True(Offered(game, game.Alice, land), "the copy has the ability");
        var both = Lose(game, token);
        Assert.False(Offered(game, game.Alice, land));
        End(game, lose);
        Assert.True(Offered(game, game.Alice, land));
        End(game, both);
    }

    [Fact]
    public async Task ACopiedGame_ReadsItsOwnPermissionSources()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var crucible = (Permanent)await game.EnterAsync(game.Alice, "Crucible of Worlds");
        var land = game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        var lose = Lose(game, crucible);
        using (var copy = new Majik.Core.Tests.Simulation.GameCopy(game))
        {
            var alice = copy.Of(game.Alice);
            var copied = copy.Of(land);
            bool Permits()
            {
                using var scope = copy.Game.EnterScope();
                return PlayPermissions.Lands(alice, copy.Game.Players, alice).Contains(copied);
            }
            Assert.False(Permits(), "blank in the copy too");
            using (copy.Game.EnterScope())
                copy.Services.Effects.Unregister(copy.Services.Effects.RegisteredEffects
                    .Single(e => DefinedEffects.RemovesAllAbilities(e)));
            Assert.True(Permits(), "the copy's source has its ability back");
        }
        Assert.False(Offered(game, game.Alice, land), "the live game is untouched");
        End(game, lose);
        Assert.True(Offered(game, game.Alice, land));
    }

    [Theory]
    [InlineData("Leyline of Sanctity")]
    [InlineData("Witchbane Orb")]
    [InlineData("Solitary Confinement")]
    [InlineData("Serra's Emissary")]
    [InlineData("Necropotence")]
    [InlineData("Sigarda's Aid")]
    public async Task ACopiedGame_ReadsItsOwnSourceOfEveryOtherStore(string name)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        if (name == "Serra's Emissary") game.Script(game.Alice).QueueChoice(options => [options.First(o => o.Equals(Majik.Core.Cards.Types.CardType.Instant))]);
        var source = await EnterWithItsRuleAsync(game, name);
        var equipment = game.Place(game.Alice, "Bonesplitter", ZoneType.Hand);

        bool Applies(Player player, ICard card) => name switch
        {
            "Leyline of Sanctity" or "Witchbane Orb" => PlayerStaticAbilities.HasHexproof(player),
            "Solitary Confinement" => PlayerStaticAbilities.HasShroud(player),
            "Serra's Emissary" => PlayerStaticAbilities.HasProtectionFromCardType(player, Majik.Core.Cards.Types.CardType.Instant),
            "Necropotence" => SkipDrawRegistry.ShouldSkipDraw(player),
            _ => FlashGrantRegistry.HasGrantedFlash(card),
        };

        Assert.True(Read(game, () => Applies(game.Alice, equipment)));
        var lose = Lose(game, source);
        using (var copy = new Majik.Core.Tests.Simulation.GameCopy(game))
        {
            var (alice, card) = (copy.Of(game.Alice), copy.Of((Card)equipment));
            using var scope = copy.Game.EnterScope();
            Assert.False(Applies(alice, card), "blank in the copy too");
            copy.Services.Effects.Unregister(copy.Services.Effects.RegisteredEffects
                .Single(e => DefinedEffects.RemovesAllAbilities(e)));
            Assert.True(Applies(alice, card), "the copy's source has its ability back");
        }
        Assert.False(Read(game, () => Applies(game.Alice, equipment)), "the live game is untouched");
        End(game, lose);
        Assert.True(Read(game, () => Applies(game.Alice, equipment)));
    }

    // The cost of an offer made earlier asks its own permission again (CR 601.2e).
    [Fact]
    public async Task AnOfferMadeBeforeTheLoss_IsNoLongerPermitted()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var lurrus = (Permanent)await game.EnterAsync(game.Alice, "Lurrus of the Dream-Den");
        var bears = (Card)game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var cost = ((PriorityAction.CastSpell)Action(game, game.Alice, bears)).AlternativeCost!;
        Assert.True(Read(game, () => cost.CanPayAtCast(bears, game.Alice)));

        var lose = Lose(game, lurrus);
        Assert.False(Read(game, () => cost.CanPayAtCast(bears, game.Alice)));

        End(game, lose);
        Assert.True(Read(game, () => cost.CanPayAtCast(bears, game.Alice)));
    }

    // No card of the pool writes these two from its own static ability yet: the entry is made as one would be.
    [Fact]
    public void AStandingTopCardGrantAndHexproofFromAColour_AreGoneWhileTheirSourceHasNoAbilities()
    {
        using var game = new TestGame();
        var source = Put(game, game.Alice, "Grizzly Bears");
        using (game.Game.EnterScope())
        using (StandingSource.Of(source))
        {
            LibraryTopPlayPermissions.AddGrant(new object(), game.Alice, TopPlayFilter.Any);
            PlayerStaticAbilities.AddHexproofFrom(new object(), game.Alice, ProtectionQuality.ParseOne("blue"));
        }
        static bool Granted(Player player) => LibraryTopPlayPermissions.HasGrant(player, TopPlayFilter.Any);
        static bool Hexproof(Player player) => PlayerStaticAbilities.HexproofFromQualities(player).Count > 0;
        Assert.True(Read(game, () => Granted(game.Alice)));
        Assert.True(Read(game, () => Hexproof(game.Alice)));

        var lose = Lose(game, source);
        Assert.False(Read(game, () => Granted(game.Alice)));
        Assert.False(Read(game, () => Hexproof(game.Alice)));
        using (var copy = new Majik.Core.Tests.Simulation.GameCopy(game))
        using (copy.Game.EnterScope())
        {
            Assert.False(Granted(copy.Of(game.Alice)));
            Assert.False(Hexproof(copy.Of(game.Alice)));
        }

        End(game, lose);
        Assert.True(Read(game, () => Granted(game.Alice)));
        Assert.True(Read(game, () => Hexproof(game.Alice)));
    }

    // ---- player abilities (CR 702.11, 702.16, 702.18)

    // Bob's Lightning Bolt aimed at Alice; false when the target was refused.
    private static async Task<bool> BoltAliceAsync(TestGame game)
    {
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        var cast = await game.CastAsync(game.Bob, bolt, game.Alice);
        if (cast) await game.ResolveAsync();
        else game.Script(game.Bob).DiscardQueuedAnswers();
        return cast;
    }

    [Theory]
    [InlineData("Leyline of Sanctity")]
    [InlineData("Witchbane Orb")]
    [InlineData("Solitary Confinement")]
    [InlineData("Serra's Emissary")]
    public async Task APlayersProtectionFromTargeting_IsGoneWhileItsSourceHasNoAbilities_AndComesBack(string name)
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        if (name == "Serra's Emissary") game.Script(game.Alice).QueueChoice(options => [options.First(o => o.Equals(Majik.Core.Cards.Types.CardType.Instant))]);
        var source = await EnterWithItsRuleAsync(game, name);
        Assert.False(await BoltAliceAsync(game), "Alice can't be targeted");

        var lose = Lose(game, source);
        Assert.True(await BoltAliceAsync(game), "its source has no abilities");

        End(game, lose);
        Assert.False(await BoltAliceAsync(game), "it has them back");
    }

    [Fact]
    public async Task HexproofAResolvedEffectGave_StaysWhenNothingHasAbilities()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        using (game.Game.EnterScope())
            game.Services.Effects.Register(RuleEffects.PlayersHaveHexproofThisTurn([game.Alice]));
        Lose(game, Put(game, game.Alice, "Grizzly Bears"));
        Assert.False(await BoltAliceAsync(game));
    }

    // ---- flash grants (CR 702.8a, 611.3a)

    // Alice's card is offered at instant timing: it is Bob's turn.
    private static bool HasFlash(TestGame game, ICard card) => Read(game, () => FlashGrantRegistry.HasGrantedFlash(card));

    [Theory]
    [InlineData("Sigarda's Aid", "Bonesplitter")]
    [InlineData("Rattlechains", "Mausoleum Wanderer")]
    [InlineData("Valley Floodcaller", "Divination")]
    [InlineData("Vivien, Champion of the Wilds", "Grizzly Bears")]
    [InlineData("Yeva, Nature's Herald", "Llanowar Elves")]
    public async Task AFlashPermission_IsGoneWhileItsSourceHasNoAbilities_AndComesBack(string name, string card)
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var source = await EnterWithItsRuleAsync(game, name);
        var subject = game.Place(game.Alice, card, ZoneType.Hand);
        Assert.True(HasFlash(game, subject));

        var lose = Lose(game, source);
        Assert.False(HasFlash(game, subject));
        game.AddMana(game.Alice, "WUBRGWUBRG");
        Assert.False(await game.CastAsync(game.Alice, subject), "the judge agrees: it is Bob's turn");

        End(game, lose);
        Assert.True(HasFlash(game, subject));
        Assert.True(await game.CastAsync(game.Alice, subject));
    }

    [Fact]
    public async Task TheFlashTeferisPlusOneGave_StaysWhenTeferiLosesAllAbilities()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var teferi = (Planeswalker)await game.EnterAsync(game.Alice, "Teferi, Time Raveler");
        var plusOne = teferi.Abilities.OfType<Majik.Core.Abilities.LoyaltyAbility>().First();
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(plusOne, [])));
        await game.ResolveAsync();
        Lose(game, teferi);
        var sorcery = game.Place(game.Alice, "Divination", ZoneType.Hand);
        game.SetTurn(game.Bob);
        Assert.True(HasFlash(game, sorcery));
    }

    // ---- skipped draw steps (CR 614.10)

    [Theory]
    [InlineData("Necropotence")]
    [InlineData("Necrodominance")]
    [InlineData("Yawgmoth's Bargain")]
    [InlineData("Solitary Confinement")]
    public async Task ASkippedDrawStep_IsDrawnWhileItsSourceHasNoAbilities_AndSkippedAgainAfter(string name)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = await EnterWithItsRuleAsync(game, name);
        _ = Enumerable.Range(0, 3).Select(_ => game.Place(game.Alice, "Forest", ZoneType.Hand)).ToList();
        for (var i = 0; i < 6; i++)
        {
            game.Place(game.Alice, "Forest", ZoneType.Library);
            game.Place(game.Bob, "Forest", ZoneType.Library);
        }

        // Alice keeps no more than seven cards, so the hand size says whether the draw happened.
        async Task<int> DrawnAsync(int turn)
        {
            var before = game.Alice.Zones.Library.GetCards().Count();
            var script = game.Script(game.Alice);
            script.DiscardQueuedAnswers();
            // Solitary Confinement's upkeep is paid; Necrodominance's end step pays no life.
            if (name == "Solitary Confinement") script.QueueYesNo(true);
            if (name == "Necrodominance") script.QueueX(0);
            await game.RunTurnAsync(game.Alice, turn);
            return before - game.Alice.Zones.Library.GetCards().Count();
        }

        Assert.Equal(0, await DrawnAsync(3));
        var lose = Lose(game, source);
        Assert.Equal(1, await DrawnAsync(5));
        End(game, lose);
        Assert.Equal(0, await DrawnAsync(7));
    }
}
