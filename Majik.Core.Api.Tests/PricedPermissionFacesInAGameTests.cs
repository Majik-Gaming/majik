using FluentAssertions;
using Majik.Core.Api.BotReplay;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 601.3e, 709.3, 709.4b, 715.3, 715.3a, 715.3d, 720.3 — a permission with a
/// price of its own (exile, graveyard, library top) offers every spell the card
/// can be, each at its own price, and only the ones its filter covers.
/// </summary>
public sealed class PricedPermissionFacesInAGameTests
{
    private const string Giant = "Bonecrusher Giant";
    private const string Wear = "Wear // Tear";

    // The ways the engine offers as legal (dry run included), with the engine objects each carries.
    private static List<CastOption> Offers(TestGame game, Player player, ICard card)
    {
        var context = game.Context(player);
        var legal = PriorityLegalActions.Build(context).CastOptions!
            .Where(o => o.CardInstanceId == card.InstanceId).Select(o => o.Id).ToHashSet();
        return CastOptions.Candidates(player, context)
            .Where(o => o.Card.InstanceId == card.InstanceId && legal.Contains(o.Id)).ToList();
    }

    private static (string Id, string Cost)[] Priced(TestGame game, Player player, ICard card) =>
        Offers(game, player, card).Select(o => (o.Id, CastOptions.Braces(o.ManaCost))).ToArray();

    /// <summary>Casts the offered way <paramref name="id"/>, as a player or a bot does.</summary>
    private static async Task<bool> Take(TestGame game, Player player, ICard card, string id, params object[] targets)
    {
        var way = Offers(game, player, card).Single(o => o.Id == id);
        foreach (var target in targets) game.Script(player).QueueTargets([target]);
        return await game.ActAsync(player, new PriorityAction.CastSpell(card, [], AlternativeCost: way.Alternative,
            AdditionalCosts: way.Additional, MdfcBackFace: way.BackFace));
    }

    private static void Stock(TestGame game, Player player, params string[] topFirst)
    {
        foreach (var name in topFirst) game.Place(player, name, ZoneType.Library);
    }

    private static void Ready(TestGame game, Player player, string mana = "")
    {
        game.SetTurn(player);
        if (mana.Length > 0) game.AddMana(player, mana);
    }

    // Something for each half of Wear // Tear to target.
    private static (ICard Artifact, ICard Enchantment) Targets(TestGame game) =>
        (game.Place(game.Bob, "Mind Stone"), game.Place(game.Bob, "Glorious Anthem"));

    private static async Task<(Card Giant, Card Wear)> Impulse(TestGame game)
    {
        var alice = game.Alice;
        Stock(game, alice, Giant, Wear);
        var giant = (Card)alice.Zones.Library.GetCards().First();
        var split = (Card)alice.Zones.Library.GetCards().Skip(1).First();
        var impulse = game.Place(alice, "Reckless Impulse", ZoneType.Hand);
        Ready(game, alice, "1R");
        (await game.CastAsync(alice, impulse)).Should().BeTrue();
        await game.ResolveAsync();
        giant.Zone.Should().Be(ZoneType.Exile);
        split.Zone.Should().Be(ZoneType.Exile);
        return (giant, split);
    }

    [Fact]
    public async Task AnImpulseDraw_OffersEveryFace_AtItsOwnCost()
    {
        using var game = new TestGame();
        Targets(game);
        var (giant, split) = await Impulse(game);
        Ready(game, game.Alice, "RRWW");

        Priced(game, game.Alice, giant).Should().BeEquivalentTo(
            new[] { ("exile", "{2}{R}"), ("exile-adventure", "{1}{R}") });
        Priced(game, game.Alice, split).Should().BeEquivalentTo(
            new[] { ("exile-split-left", "{1}{R}"), ("exile-split-right", "{W}") });
    }

    [Fact]
    public async Task AnImpulseDraw_CastsTheAdventure_ThenOnlyTheCreature()
    {
        using var game = new TestGame();
        var (giant, _) = await Impulse(game);
        Ready(game, game.Alice, "1R");

        (await Take(game, game.Alice, giant, "exile-adventure", game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(18);
        giant.Zone.Should().Be(ZoneType.Exile);
        Ready(game, game.Alice, "2RRR");
        Priced(game, game.Alice, giant).Should().Equal(("exile", "{2}{R}"));
    }

    [Fact]
    public async Task AnAdventuresOwnExile_RefusesTheAdventureAgain()
    {
        using var game = new TestGame();
        var giant = (Card)game.Place(game.Alice, Giant, ZoneType.Hand);
        Ready(game, game.Alice, "1R");
        (await Take(game, game.Alice, giant, "adventure", game.Bob)).Should().BeTrue();
        await game.ResolveAsync();
        Ready(game, game.Alice, "2R");

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(giant, [],
            AlternativeCost: new AdventureAlternativeCost(giant.AdventureSpec!)))).Should().BeFalse();
        Priced(game, game.Alice, giant).Should().Equal(("exile", "{2}{R}"));
    }

    [Theory]
    [InlineData("exile-split-left", "1R")]
    [InlineData("exile-split-right", "W")]
    public async Task AnImpulseDraw_CastsOneHalfOfASplitCard_ForThatHalf(string id, string mana)
    {
        using var game = new TestGame();
        var (artifact, enchantment) = Targets(game);
        var (_, split) = await Impulse(game);
        var target = id.EndsWith("left") ? artifact : enchantment;
        Ready(game, game.Alice, mana);

        (await Take(game, game.Alice, split, id, target)).Should().BeTrue();
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Graveyard);
        split.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    [Fact]
    public async Task AnImpulseDraw_CastsABackSpellFace_ForItsOwnCost()
    {
        using var game = new TestGame();
        Stock(game, game.Alice, "Birgi, God of Storytelling", "Plains");
        var birgi = (Card)game.Alice.Zones.Library.GetCards().First();
        var impulse = game.Place(game.Alice, "Reckless Impulse", ZoneType.Hand);
        Ready(game, game.Alice, "1R");
        (await game.CastAsync(game.Alice, impulse)).Should().BeTrue();
        await game.ResolveAsync();
        Ready(game, game.Alice, "4R");

        Priced(game, game.Alice, birgi).Should().BeEquivalentTo(
            new[] { ("exile", "{2}{R}"), ("exile-back-face", "{4}{R}") });
        var cast = await Take(game, game.Alice, birgi, "exile-back-face");
        game.Script(game.Alice).ActionsReversed.Should().BeEmpty();
        cast.Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().Should().Contain(c => c.Name == "Harnfel, Horn of Bounty");
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    [Fact]
    public async Task AGraveyardPermission_OffersEveryFace_AndCastsTheInset()
    {
        using var game = new TestGame();
        Targets(game);
        var giant = (Card)game.Place(game.Alice, Giant, ZoneType.Graveyard);
        var split = (Card)game.Place(game.Alice, Wear, ZoneType.Graveyard);
        game.SetTurn(game.Alice);
        using (game.Game.EnterScope())
        {
            // Emry's and Yawgmoth's Will's permission: "you may cast that card this turn".
            ZonePlayPermissions.CardFromGraveyardUntilEndOfTurn(giant, game.Alice);
            ZonePlayPermissions.CardFromGraveyardUntilEndOfTurn(split, game.Alice);
        }
        Ready(game, game.Alice, "RRRW");

        Priced(game, game.Alice, giant).Should().BeEquivalentTo(
            new[] { ("graveyard", "{2}{R}"), ("graveyard-adventure", "{1}{R}") });
        Priced(game, game.Alice, split).Should().BeEquivalentTo(
            new[] { ("graveyard-split-left", "{1}{R}"), ("graveyard-split-right", "{W}") });
        (await Take(game, game.Alice, giant, "graveyard-adventure", game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(18);
        giant.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 118.9 — Bolas's Citadel charges life equal to the mana value of the spell cast.
    [Theory]
    [InlineData("library-life-adventure", 2)]
    [InlineData("library-life", 3)]
    public async Task APricedLibraryTopPermission_ChargesEachFacesOwnLife(string id, int life)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Bolas's Citadel");
        Stock(game, game.Alice, Giant);
        var giant = game.Alice.Zones.Library.GetCards().First();
        Ready(game, game.Alice);

        Offers(game, game.Alice, giant).Select(o => o.Id).Should().BeEquivalentTo("library-life", "library-life-adventure");
        (await Take(game, game.Alice, giant, id, id.EndsWith("adventure") ? [game.Bob] : [])).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20 - life);
    }

    // CR 601.3e — Lurrus casts permanent spells with mana value 2 or less.
    [Fact]
    public async Task AFilteredGraveyardPermission_OffersOnlyTheFaceItCovers()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Lurrus of the Dream-Den");
        var borrower = (Card)game.Place(game.Alice, "Embereth Shieldbreaker", ZoneType.Graveyard);
        Ready(game, game.Alice, "RRRR");

        // The creature is {1}{R}, a permanent; the adventure is a sorcery.
        Priced(game, game.Alice, borrower).Should().Equal(("graveyard-once", "{1}{R}"));
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(borrower, [],
            AlternativeCost: new AdventureAlternativeCost(borrower.AdventureSpec!)))).Should().BeFalse();
    }

    // CR 118.9, 601.3 — cast without paying: each face is free, another player's card, three seats.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFreeCastOfAnotherPlayersCard_OffersEveryFaceFree(bool threeSeats)
    {
        using var game = threeSeats ? new TestGame(carol: new()) : new TestGame();
        Targets(game);
        var split = (Card)game.Place(game.Bob, Wear, ZoneType.Library);
        var giant = (Card)game.Place(game.Bob, Giant, ZoneType.Library);
        game.SetTurn(game.Alice);
        var shinobi = (Permanent)game.Place(game.Alice, "Fallen Shinobi");
        game.Services.EventBus.Publish(new CombatDamageDealtEvent(shinobi, game.Bob, 5));
        await game.ResolveAsync();
        giant.Zone.Should().Be(ZoneType.Exile);
        split.Zone.Should().Be(ZoneType.Exile);
        Ready(game, game.Alice);

        Priced(game, game.Alice, giant).Should().BeEquivalentTo(new[] { ("exile", "{0}"), ("exile-adventure", "{0}") });
        Priced(game, game.Alice, split).Should().BeEquivalentTo(
            new[] { ("exile-split-left", "{0}"), ("exile-split-right", "{0}") });
        foreach (var other in game.Players.Where(p => p != game.Alice))
            Offers(game, other, giant).Should().BeEmpty("the permission is Alice's");

        (await Take(game, game.Alice, giant, "exile-adventure", game.Bob)).Should().BeTrue();
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(18);
        giant.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 118.9 — a fabricated price for a face is not the permission's.
    [Fact]
    public async Task AFaceAtAPriceThePermissionDoesNotName_IsRefused()
    {
        using var game = new TestGame();
        var (giant, split) = await Impulse(game);
        Ready(game, game.Alice, "RRRWW");

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(split, [],
            AlternativeCost: new ExileCastAlternativeCost("joined", split.ManaCostValue)))).Should().BeFalse();
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(giant, [],
            AlternativeCost: new AdventureAlternativeCost(giant.AdventureSpec!)))).Should().BeFalse();
        split.Zone.Should().Be(ZoneType.Exile);
        giant.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 715.3d — a copy of the game keeps each face's price and the Adventure's own exile.
    [Fact]
    public async Task AGameFork_OffersTheSameFaces()
    {
        using var game = new TestGame();
        Targets(game);
        var (giant, split) = await Impulse(game);
        var spent = (Card)game.Place(game.Alice, Giant, ZoneType.Hand);
        Ready(game, game.Alice, "1R");
        (await Take(game, game.Alice, spent, "adventure", game.Bob)).Should().BeTrue();
        await game.ResolveAsync();
        game.SetTurn(game.Alice);

        var fork = SandboxGame.From(game.Players, new GameRandom(1),
            _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using var open = fork.Driver.Open();
        var alice = fork.State.PlayerFor(game.Alice);
        fork.Driver.SetPosition(alice, 1, StepStateType.PreCombatMain);
        StartingMana.AddManaToPool(alice, ManaCost.Parse("RRRRWW"));
        (string, string)[] Offered(Card live) => CastOptions.Candidates(alice, fork.Driver.ContextFor(alice))
            .Where(o => o.Card.InstanceId == live.InstanceId)
            .Select(o => (o.Id, CastOptions.Braces(o.ManaCost))).ToArray();

        Offered(giant).Should().BeEquivalentTo(new[] { ("exile", "{2}{R}"), ("exile-adventure", "{1}{R}") });
        Offered(split).Should().BeEquivalentTo(
            new[] { ("exile-split-left", "{1}{R}"), ("exile-split-right", "{W}") });
        Offered(spent).Should().Equal(("exile", "{2}{R}"));
    }

    // The one list a bot picks from, and the exile probe it prices with, agree with the judge.
    [Fact]
    public async Task ABot_IsOfferedEveryFace_AndItsExileProbeNamesTheLeftHalfsPrice()
    {
        using var game = new TestGame();
        var (artifact, _) = Targets(game);
        var (giant, split) = await Impulse(game);
        Ready(game, game.Alice, "RRRWW");

        OfferedPriorityActions.For(game.Context(game.Alice)).OfType<PriorityAction.CastSpell>()
            .Where(a => a.Card == split).Select(a => a.AlternativeCost!.AlternativeManaCost.ToBraceString())
            .Should().BeEquivalentTo("{1}{R}", "{W}");
        OfferedPriorityActions.For(game.Context(game.Alice)).OfType<PriorityAction.CastSpell>()
            .Where(a => a.Card == giant).Should().HaveCount(2);

        var probed = new RuntimeExileCastAltCostProbe()
            .CandidatesFor(split, game.Alice, game.Context(game.Alice)).Single();
        probed.AlternativeManaCost.ToBraceString().Should().Be("{1}{R}");
        game.Script(game.Alice).QueueTargets([artifact]);
        var cast = await game.ActAsync(game.Alice, new PriorityAction.CastSpell(split, [], AlternativeCost: probed));
        game.Script(game.Alice).ActionsReversed.Should().BeEmpty();
        cast.Should().BeTrue();
    }

    // CR 119.4, 704.5a — a bot does not pay its last life, whichever face the life buys.
    [Theory]
    [InlineData(3, "library-life-adventure")]
    [InlineData(2)]
    public void ABotsLifeGuard_CountsTheLifeOfTheFaceItWouldCast(int life, params string[] accepted)
    {
        using var game = new TestGame(alice: new(Life: life));
        game.Place(game.Alice, "Bolas's Citadel");
        Stock(game, game.Alice, Giant);
        Ready(game, game.Alice);

        var offered = Offers(game, game.Alice, game.Alice.Zones.Library.GetCards().First()).Select(o => o.Id).ToList();
        var casts = OfferedPriorityActions.For(game.Context(game.Alice)).OfType<PriorityAction.CastSpell>().ToList();

        offered.Should().Contain("library-life-adventure");
        casts.Where(c => !BotLifePolicy.Refuses(c, game.Alice, game.Players, game.Alice))
            .Select(c => c.AlternativeCost is AdventureAlternativeCost ? "library-life-adventure" : "library-life")
            .Should().Equal(accepted);
    }

    // CR 601.2b — two permissions offer one face: a recorded bot cast names the one it chose.
    [Fact]
    public void ARecordedCastOfAFace_NamesItsPermission()
    {
        using var game = new TestGame();
        var (giant, _) = TwoLifePermissions(game.Game, game.Alice, game.Place(game.Alice, Giant, ZoneType.Graveyard));
        Stock(game, game.Alice, Giant);
        game.Place(game.Alice, "Bolas's Citadel");
        using (game.Game.EnterScope()) LibraryTopPlayPermissions.AddGrant(new object(), game.Alice, TopPlayFilter.Any);
        Ready(game, game.Alice, "RRRR");
        var ctx = game.Context(game.Alice);

        var insets = OfferedPriorityActions.For(ctx).OfType<PriorityAction.CastSpell>()
            .Where(c => c.AlternativeCost is AdventureAlternativeCost).ToList();

        insets.Should().HaveCount(4, "two ways from the graveyard and two from the library");
        foreach (var cast in insets)
        {
            var again = (PriorityAction.CastSpell)BotDecisionCodec.DecodePriority(
                BotDecisionCodec.EncodePriority(cast), ctx, game.Alice);
            again.Card.Should().BeSameAs(cast.Card);
            BotLifePolicy.LifePaidBy(again).Should().Be(BotLifePolicy.LifePaidBy(cast));
            again.AlternativeCost!.PermissionCost.GetType().Should().Be(cast.AlternativeCost!.PermissionCost.GetType());
        }
        giant.Zone.Should().Be(ZoneType.Graveyard);
    }

    private static (Card Card, object Token) TwoLifePermissions(Majik.Core.Game.Game game, Player player, Card card)
    {
        var token = new object();
        using var scope = game.EnterScope();
        foreach (var life in new[] { 1, 2 })
            ZonePlayPermissions.Add(new object(), player,
                new ZonePlayPermission { From = ZoneType.Graveyard, Spells = static _ => true, AdditionalLife = life });
        return (card, token);
    }

    [Theory]
    [InlineData("graveyard-life1-adventure", 19)]
    [InlineData("graveyard-life2-adventure", 18)]
    public async Task ASavedGame_ReplaysTheFaceUnderThePermissionChosen(string id, int lifeLeft)
    {
        GameFacade Position()
        {
            var facade = LiveTable.Create(new Seat(Graveyard: [Giant], Battlefield: ["Mountain", "Mountain"]), new Seat()).Facade;
            TwoLifePermissions(facade.Game, facade.Alice, (Card)facade.Alice.Zones.Graveyard.GetCards().Single());
            return facade;
        }

        using var ids = Majik.Core.Game.DeterministicIdScope.Push(new Majik.Core.Game.DeterministicIdSource(12));
        using var original = Position();
        var giant = original.Alice.Zones.Graveyard.GetCards().Single();
        var cast = false;
        var saved = await FaceRecoveryGameTests.Drive(original, p =>
        {
            if (!cast && p.LegalActions?.CastOptions?.Any(o => o.Id == id) == true)
            {
                cast = true;
                return new CastSpellCommand(giant.InstanceId, [], null, null, id);
            }
            return p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                ? new ChooseTargetsCommand([original.Bob.Id])
                : FaceRecoveryGameTests.Default(p);
        }, p => cast && p.LegalActions is not null && original.LiveStack.Count == 0);
        original.Alice.LifeTotal.Should().Be(lifeLeft);

        using var replay = await GameFacade.FromSnapshot(saved, Position);

        replay.Alice.LifeTotal.Should().Be(lifeLeft);
        replay.Bob.LifeTotal.Should().Be(18);
        replay.Alice.Zones.Exile.GetCards().Should().ContainSingle(c => c.Name == Giant);
    }

    // CR 601.2h — a once-each-turn permission is used by whichever face is cast.
    [Fact]
    public async Task AOnceEachTurnPermission_IsSpentByAnyFace()
    {
        using var game = new TestGame();
        var (_, enchantment) = Targets(game);
        var split = (Card)game.Place(game.Alice, Wear, ZoneType.Graveyard);
        var giant = (Card)game.Place(game.Alice, Giant, ZoneType.Graveyard);
        using (game.Game.EnterScope())
            ZonePlayPermissions.Add(new object(), game.Alice,
                new ZonePlayPermission { From = ZoneType.Graveyard, Spells = static _ => true, OnceEachTurn = true });
        Ready(game, game.Alice, "RRRRWW");

        (await Take(game, game.Alice, split, "graveyard-once-split-right", enchantment)).Should().BeTrue();
        await game.ResolveAsync();

        Offers(game, game.Alice, giant).Should().BeEmpty();
        Offers(game, game.Alice, split).Should().BeEmpty();
    }

    // CR 609.4b — mana of any colour pays for the inset too; CR 117.1a — and the inset keeps its own timing.
    [Fact]
    public async Task AnyColourSpending_AndTiming_AreTheFaces()
    {
        using var game = new TestGame();
        var giant = (Card)game.Place(game.Bob, Giant, ZoneType.Exile);
        var end = ExilePlayPermission.Grant(giant, game.Alice, PermittedCastPrice.ItsManaCost, spendAsAnyColor: true);
        Ready(game, game.Bob);
        game.AddMana(game.Alice, "UUU");

        Priced(game, game.Alice, giant).Select(o => o.Id).Should().Equal("exile-adventure");
        Offers(game, game.Bob, giant).Should().BeEmpty();
        var way = Offers(game, game.Alice, giant).Single();
        (await Take(game, game.Alice, giant, "exile-adventure", game.Bob)).Should().BeTrue();
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(18);
        game.Alice.ManaPool.Total.Should().Be(1);

        // CR 611.2a — a permission that has ended lets no face be cast.
        var other = (Card)game.Place(game.Bob, Giant, ZoneType.Exile);
        end = ExilePlayPermission.Grant(other, game.Alice, PermittedCastPrice.ItsManaCost, spendAsAnyColor: true);
        way = Offers(game, game.Alice, other).SingleOrDefault() ?? way;
        game.AddMana(game.Alice, "UU");
        end();
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(other, [], AlternativeCost: way.Alternative))).Should().BeFalse();
        Offers(game, game.Alice, other).Should().BeEmpty();
    }

    // CR 702.35a — madness names one price, for whichever spell of the card is cast.
    [Fact]
    public void AMadnessWindow_PricesEveryFaceAtTheMadnessCost()
    {
        using var game = new TestGame();
        var giant = (Card)game.Place(game.Alice, Giant, ZoneType.Exile);
        giant.GrantMadnessCast(game.Alice, ManaCost.Parse("{R}"));
        Ready(game, game.Alice, "R");

        Priced(game, game.Alice, giant).Should().BeEquivalentTo(new[] { ("exile", "{R}"), ("exile-adventure", "{R}") });
    }

    // CR 709.5 — a Room is cast as one door, at that door's price.
    [Theory]
    [InlineData(PermittedCastPrice.ItsManaCost)]
    [InlineData(PermittedCastPrice.WithoutPayingItsManaCost)]
    public async Task ARoomInExile_IsCastAsEitherDoor(PermittedCastPrice price)
    {
        using var game = new TestGame();
        var room = (Card)game.Place(game.Alice, "Bottomless Pool // Locker Room", ZoneType.Exile);
        ExilePlayPermission.Grant(room, game.Alice, price);
        var free = price == PermittedCastPrice.WithoutPayingItsManaCost;
        Ready(game, game.Alice, free ? "" : "UUUUU");

        Priced(game, game.Alice, room).Should().BeEquivalentTo(new[]
            { ("exile-split-left", free ? "{0}" : "{U}"), ("exile-split-right", free ? "{0}" : "{4}{U}") });
        (await Take(game, game.Alice, room, "exile-split-right")).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.Zones.Battlefield.GetCards().Should().Contain(c => c.Name == "Locker Room");
    }

    // CR 712.8a, 202.3 — the back face costs life equal to its own mana value.
    [Fact]
    public async Task APricedLibraryTopPermission_ChargesTheBackFacesLife()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Bolas's Citadel");
        Stock(game, game.Alice, "Birgi, God of Storytelling");
        var birgi = game.Alice.Zones.Library.GetCards().First();
        Ready(game, game.Alice);

        (await Take(game, game.Alice, birgi, "library-life-back-face")).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(15);
        game.Alice.Zones.Battlefield.GetCards().Should().Contain(c => c.Name == "Harnfel, Horn of Bounty");
    }

    // CR 406.3a — a card exiled face down is offered to the seat that may cast it and to no other.
    [Fact]
    public void AFaceDownExiledCard_IsOfferedOnlyToItsCaster()
    {
        using var game = new TestGame(carol: new());
        var bears = (Card)game.Place(game.Bob, "Grizzly Bears", ZoneType.Library);
        using (game.Game.EnterScope())
        {
            game.Services.Zones.ExileFaceDown(bears, ZoneType.Library, [game.Alice]);
            ExilePlayPermission.Grant(bears, game.Alice, PermittedCastPrice.ItsManaCost);
        }
        bears.IsExiledFaceDown.Should().BeTrue();
        Ready(game, game.Alice, "GG");

        Priced(game, game.Alice, bears).Should().BeEquivalentTo(new[] { ("exile", "{1}{G}") });
        foreach (var other in new[] { game.Bob, game.Carol })
        {
            Offers(game, other, bears).Should().BeEmpty();
            SeatCardView.MayLookAtFaceDown(bears, other).Should().BeFalse();
        }
    }
}
