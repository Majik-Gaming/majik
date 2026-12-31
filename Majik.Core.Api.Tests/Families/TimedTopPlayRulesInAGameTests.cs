using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Real cards that exile the top of a library to be played for a time: when the permission ends, what it lets a
/// player do, and whose it is (CR 305.2, 400.7, 601.3, 611.2a).</summary>
[WholeCards.OwnCardRows("how long each printed deadline lasts through every turn of the table, and what playing the exiled card still costs")]
public sealed class TimedTopPlayRulesInAGameTests
{
    private static TestSeat Forests(int n = 20) => new(Deck: [.. Enumerable.Repeat("Forest", n)]);

    private static TestGame Table(int seats, params string[] top) => new(
        new TestSeat(Deck: [.. top, .. Enumerable.Repeat("Forest", 20)]), Forests(),
        seats == 4 ? Forests() : null, dave: seats == 4 ? Forests() : null);

    private static List<PriorityAction> Offers(TestGame game, Player player, ICard card) =>
        [.. OfferedPriorityActions.For(game.Context(player)).Where(a =>
            a is PriorityAction.CastSpell c && c.Card == card || a is PriorityAction.PlayLand l && l.Land == card)];

    private static Card Top(Player p) => (Card)p.Zones.Library.CardsView[0];

    private static async Task Use(TestGame game, Player player, Permanent source, string mana)
    {
        game.AddMana(player, mana);
        Assert.True(await game.ActivateAsync(player, source.Abilities.OfType<ActivatedAbility>().First()));
        await game.ResolveAsync();
    }

    // CR 514.2, 611.2a: "your next turn" is still to come when the permission starts in an opponent's turn.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALongPermissionGivenInAnOpponentsTurnEndsWithYourNextTurn(int seats)
    {
        using var game = Table(seats, "Lightning Bolt");
        var you = game.Alice;
        var toy = game.Place(you, "Clockwork Percussionist");
        var top = Top(you);
        game.SetTurn(game.Bob, turn: 2);
        game.Leave(toy, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, top.Zone);
        game.AddMana(you, "R");
        Assert.Single(Offers(game, you, top));
        Assert.Empty(Offers(game, game.Bob, top));
        you.EmptyManaPool();
        await game.BeginStepAsync(StepStateType.Cleanup);
        var turn = 3;
        foreach (var p in game.Players.Skip(2)) await game.RunTurnAsync(p, turn++);
        Assert.Same(you, top.RuntimeExileCastAllowedCaster);
        var inEnd = false;
        game.Script(you).QueuePriorityAt(StepStateType.End, c => { inEnd = top.RuntimeExileCastAllowedCaster == you; return PriorityAction.Pass; });
        await game.RunTurnAsync(you, turn);
        Assert.True(inEnd);
        Assert.Null(top.RuntimeExileCastAllowedCaster);
    }

    // CR 116.2a, 307.1: a land and a sorcery-speed spell keep their own timing.
    [Theory]
    [InlineData(2, "Lightning Bolt", true)]
    [InlineData(4, "Lightning Bolt", true)]
    [InlineData(4, "Ambush Viper", true)]
    [InlineData(2, "Grizzly Bears", false)]
    [InlineData(2, "Lava Spike", false)]
    [InlineData(2, "Forest", false)]
    public async Task AbilityUsedInAnOpponentsTurnAllowsOnlyWhatTheirTurnAllows(int seats, string name, bool offered)
    {
        using var game = Table(seats, name);
        var you = game.Alice;
        var caravan = (Permanent)game.Place(you, "Aerial Caravan");
        var top = Top(you);
        game.SetTurn(game.Bob, turn: 2);
        await Use(game, you, caravan, "1UU");
        game.AddMana(you, "RRGG");
        Assert.Equal(offered, Offers(game, you, top).Count > 0);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Same(you, top.RuntimeExileCastAllowedCaster);
        await game.BeginStepAsync(StepStateType.Cleanup);
        Assert.Null(top.RuntimeExileCastAllowedCaster);
        Assert.Equal(ZoneType.Exile, top.Zone);
    }

    // CR 513.1, 611.2a: the end step the spell resolves in has begun already, so the next one is a turn away.
    [Theory]
    [InlineData(2, "main")]
    [InlineData(4, "main")]
    [InlineData(2, "end")]
    [InlineData(4, "end")]
    [InlineData(2, "theirs")]
    [InlineData(4, "theirs")]
    public async Task UntilYourNextEndStepEndsAsThatStepBegins(int seats, string when)
    {
        using var game = Table(seats, "Lightning Bolt");
        var you = game.Alice;
        var bear = game.Place(you, "Grizzly Bears");
        var spell = game.Place(you, "Haste Magic", ZoneType.Hand);
        var top = Top(you);
        if (when == "theirs") game.SetTurn(game.Bob, turn: 2);
        else game.SetTurn(you, when == "end" ? StepStateType.End : StepStateType.PreCombatMain);
        game.AddMana(you, "1R");
        Assert.True(await game.CastAsync(you, spell, bear));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, top.Zone);
        game.AddMana(you, "R");
        Assert.Single(Offers(game, you, top));
        you.EmptyManaPool();
        var turn = 3;
        if (when == "main")
        {
            await game.BeginStepAsync(StepStateType.End);
            Assert.Null(top.RuntimeExileCastAllowedCaster);
            game.AddMana(you, "R");
            Assert.Empty(Offers(game, you, top));
            return;
        }
        await game.BeginStepAsync(when == "end" ? StepStateType.Cleanup : StepStateType.End);
        Assert.Same(you, top.RuntimeExileCastAllowedCaster);
        foreach (var p in game.Players.Skip(when == "end" ? 1 : 2)) await game.RunTurnAsync(p, turn++);
        bool? main = null, end = null;
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ => { main = top.RuntimeExileCastAllowedCaster == you; return PriorityAction.Pass; });
        game.Script(you).QueuePriorityAt(StepStateType.End, _ => { end = top.RuntimeExileCastAllowedCaster == you; return PriorityAction.Pass; });
        await game.RunTurnAsync(you, turn);
        Assert.True(main);
        Assert.False(end);
    }

    // CR 514.2.
    [Fact]
    public async Task UntilEndOfTurnStillHoldsInTheEndStep()
    {
        using var game = Table(2, "Lightning Bolt");
        var you = game.Alice;
        var caravan = (Permanent)game.Place(you, "Aerial Caravan");
        var top = Top(you);
        await Use(game, you, caravan, "1UU");
        await game.BeginStepAsync(StepStateType.End);
        game.AddMana(you, "R");
        Assert.Single(Offers(game, you, top));
        game.Script(you).QueueTargets([game.Bob]);
        Assert.True(await game.ActAsync(you, Offers(game, you, top)[0]));
        await game.ResolveAsync();
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, top.Zone);
    }

    // CR 116.2a, 118.6, 601.2b, 702.102a, 712.9, 716.3a: no more and no fewer ways than the card has outside the hand.
    [Theory]
    [InlineData("Ornithopter", "", 1)]
    [InlineData("Ancestral Vision", "UUUUUU", 0)]
    [InlineData("Village Rites", "B", 1)]
    [InlineData("Burst Lightning", "R", 1)]
    [InlineData("Burst Lightning", "4R", 2)]
    [InlineData("Bonecrusher Giant", "2R", 2)]
    [InlineData("Bonecrusher Giant", "1R", 1)]
    [InlineData("Kazandu Mammoth", "", 1)]
    [InlineData("Kazandu Mammoth", "1GG", 2)]
    [InlineData("Dryad Arbor", "", 1)]
    [InlineData("Lightning Bolt", "", 0)]
    [InlineData("Wear // Tear", "1RW", 2)]
    public async Task ThePermissionOffersEveryWayTheCardCanBePlayed(string name, string mana, int ways)
    {
        using var game = Table(2, name);
        var you = game.Alice;
        game.Place(you, "Grizzly Bears");
        game.Place(game.Bob, "Ornithopter");
        game.Place(game.Bob, "Glorious Anthem");
        var caravan = (Permanent)game.Place(you, "Aerial Caravan");
        var top = Top(you);
        await Use(game, you, caravan, "1UU");
        Assert.Equal(ZoneType.Exile, top.Zone);
        if (mana != "") game.AddMana(you, mana);
        var offers = Offers(game, you, top);
        Assert.Equal(ways, offers.Count);
        if (name == "Ancestral Vision")
        {
            Assert.False(await game.CastAsync(you, top));
            Assert.False(await game.ActAsync(you, new PriorityAction.CastSpell(top, [],
                AlternativeCost: new ExileCastAlternativeCost("from exile", ManaCost.Zero))));
        }
    }

    // CR 716.3d.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnAdventureCastFromExileComesBackUnderItsOwnPermission(int seats)
    {
        using var game = Table(seats, "Bonecrusher Giant");
        var you = game.Alice;
        var giant = Top(you);
        await Use(game, you, (Permanent)game.Place(you, "Aerial Caravan"), "1UU");
        game.AddMana(you, "1R");
        game.Script(you).QueueTargets([game.Bob]);
        Assert.True(await game.ActAsync(you, Assert.Single(Offers(game, you, giant))));
        await game.ResolveAsync();
        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Exile, giant.Zone);
        game.AddMana(you, "1R");
        Assert.Empty(Offers(game, you, giant));
        await game.BeginStepAsync(StepStateType.Cleanup);
        game.SetTurn(you, turn: 9);
        game.AddMana(you, "2R");
        var again = Assert.Single(Offers(game, you, giant));
        Assert.True(await game.ActAsync(you, again));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, giant.Zone);
    }

    // CR 305.2, 712.9.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALandBackFaceUsesTheTurnsLandPlay(int seats)
    {
        using var game = Table(seats, "Kazandu Mammoth", "Forest");
        var you = game.Alice;
        var caravan = (Permanent)game.Place(you, "Aerial Caravan");
        var (mdfc, forest) = (Top(you), (Card)you.Zones.Library.CardsView[1]);
        await Use(game, you, caravan, "1UU");
        await Use(game, you, caravan, "1UU");
        Assert.Single(Offers(game, you, forest));
        Assert.True(await game.ActAsync(you, Assert.Single(Offers(game, you, mdfc))));
        Assert.Single(you.Zones.Battlefield.CardsView, c => c.Name == "Kazandu Valley");
        Assert.Empty(Offers(game, you, forest));
    }

    // CR 305.2.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EscapeToTheWildsAllowsTwoLandsThisTurnAndOneTheNext(int seats)
    {
        using var game = Table(seats, "Forest", "Mountain", "Island", "Lightning Bolt", "Memnite");
        var you = game.Alice;
        var five = you.Zones.Library.CardsView.Take(5).Cast<Card>().ToArray();
        game.AddMana(you, "3RG");
        Assert.True(await game.CastAsync(you, game.Place(you, "Escape to the Wilds", ZoneType.Hand)));
        await game.ResolveAsync();
        Assert.All(five, c => Assert.Equal(ZoneType.Exile, c.Zone));
        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(five[0])));
        game.SetTurn(you, StepStateType.BeginningOfCombat);
        Assert.Empty(Offers(game, you, five[1]));
        game.SetTurn(you, StepStateType.PostCombatMain);
        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(five[1])));
        Assert.False(await game.ActAsync(you, new PriorityAction.PlayLand(five[2])));
        await game.BeginStepAsync(StepStateType.Cleanup);
        var turn = 2;
        foreach (var p in game.Players.Skip(1)) await game.RunTurnAsync(p, turn++);
        var landsNext = 0;
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, c =>
        {
            landsNext = c.LandPlayAvailable ? Offers(game, you, five[2]).Count : -1;
            return new PriorityAction.PlayLand(five[2]);
        });
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, c => { landsNext += c.LandPlayAvailable ? 10 : 0; return PriorityAction.Pass; });
        await game.RunTurnAsync(you, turn);
        Assert.Equal(1, landsNext);
        Assert.Equal(ZoneType.Battlefield, five[2].Zone);
        Assert.Null(five[3].RuntimeExileCastAllowedCaster);
    }

    // CR 109.5, 113.7a: a borrowed source, then one that has left.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheControllerOfTheAbilityExilesAndPlays(int seats)
    {
        using var game = Table(seats, "Lightning Bolt");
        var (you, bob) = (game.Alice, game.Bob);
        var caravan = (Permanent)game.Place(bob, "Aerial Caravan");
        game.AddMana(you, "2R");
        var top = Top(you);
        var theirs = Top(bob);
        Assert.True(await game.CastAsync(you, game.Place(you, "Act of Treason", ZoneType.Hand), caravan));
        await game.ResolveAsync();
        Assert.Same(you, caravan.Controller);
        await Use(game, you, caravan, "1UU");
        Assert.Equal(ZoneType.Exile, top.Zone);
        Assert.Equal(ZoneType.Library, theirs.Zone);
        Assert.Same(you, top.RuntimeExileCastAllowedCaster);
        // The source leaves before the next ability resolves.
        var next = Top(you);
        game.AddMana(you, "1UU");
        Assert.True(await game.ActivateAsync(you, caravan.Abilities.OfType<ActivatedAbility>().First()));
        game.Leave(caravan, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, next.Zone);
        Assert.Same(you, next.RuntimeExileLandPlayAllowedPlayer);
    }

    // CR 400.7, 603.2.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASecondTriggerExilesItsOwnCardAndAPlayedCardIsANewObject(int seats)
    {
        using var game = Table(seats, "Lightning Bolt", "Memnite");
        var you = game.Alice;
        var two = you.Zones.Library.CardsView.Take(2).Cast<Card>().ToArray();
        game.Place(you, "Panharmonicon");
        await game.EnterAsync(you, "Clockwork Percussionist");
        await game.EnterAsync(you, "Alania's Pathmaker");
        await game.ResolveAsync();
        Assert.All(two, c => Assert.Equal(ZoneType.Exile, c.Zone));
        Assert.All(two, c => Assert.Same(you, c.RuntimeExileCastAllowedCaster));
        // 400.7: played, back to exile by something else, no permission.
        game.AddMana(you, "R");
        Assert.True(await game.ActAsync(you, Assert.Single(Offers(game, you, two[1]))));
        await game.ResolveAsync();
        game.Leave(two[1], ZoneType.Exile);
        Assert.Equal(ZoneType.Exile, two[1].Zone);
        Assert.Empty(Offers(game, you, two[1]));
        Assert.Single(Offers(game, you, two[0]).DefaultIfEmpty(PriorityAction.Pass));
    }

    // CR 903.8, 903.9a: from exile no tax is added.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task ACommanderSentToTheCommandZoneKeepsNoPermission(int seats, bool toCommand)
    {
        var other = new TestSeat(Deck: ["Forest"], Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(other, other, seats == 4 ? other : null, dave: seats == 4 ? other : null, format: GameFormat.Commander);
        var you = game.Alice;
        var dog = game.CommandersOf(you)[0];
        game.AddMana(you, "W");
        Assert.True(await game.CastAsync(you, dog));
        await game.ResolveAsync();
        game.Script(you).QueueYesNo(false);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(dog, ZoneType.Battlefield, ZoneType.Library, you);
        var caravan = (Permanent)game.Place(you, "Aerial Caravan");
        await Use(game, you, caravan, "1UU");
        Assert.Same(dog, Top(you));
        for (var i = 0; i < 3; i++) game.Script(you).QueueYesNo(toCommand);
        await Use(game, you, caravan, "1UU");
        Assert.Equal(toCommand ? ZoneType.Command : ZoneType.Exile, dog.Zone);
        game.AddMana(you, "W");
        if (toCommand)
        {
            Assert.Null(dog.RuntimeExileCastAllowedCaster);
            Assert.Empty(Offers(game, you, dog));
            game.AddMana(you, "2");
            Assert.Single(Offers(game, you, dog));
        }
        else Assert.Single(Offers(game, you, dog)); // from exile no tax (903.8)
    }

    // CR 510.4.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DoubleStrikeExilesTwiceAndTheFirstCardCanBeCastBetween(int seats)
    {
        using var game = Table(seats, "Forest", "Lightning Bolt", "Memnite");
        var you = game.Alice;
        var speaker = (Creature)game.Place(you, "Prophetic Flamespeaker");
        speaker.ClearSummoningSickness();
        game.Place(you, "Mountain");
        game.Script(you).QueueAttackers(new CombatPlan([new(speaker, game.Bob)]));
        var cast = 0;
        for (var i = 0; i < 4; i++)
            game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, c =>
            {
                var bolt = you.Zones.Exile.CardsView.FirstOrDefault(x => x.Name == "Lightning Bolt");
                if (bolt is null || cast > 0) return PriorityAction.Pass;
                var offer = Offers(game, you, bolt);
                if (offer.Count == 0) return PriorityAction.Pass;
                cast++;
                game.Script(you).QueueTargets([game.Bob]);
                return offer[0];
            });
        var post = 0;
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ => { post = you.Zones.Exile.CardsView.Count; return PriorityAction.Pass; });
        await game.RunTurnAsync(you);
        Assert.Equal(1, cast);
        Assert.Equal(1, post); // the bolt was cast, the Memnite is left
        Assert.Equal(15, game.Bob.LifeTotal);
    }

    // CR 603.4, 800.4a.
    [Theory]
    [InlineData("lost", 2)]
    [InlineData("none", 0)]
    [InlineData("lost then left", 2)]
    public async Task AnOpponentWhoLostLifeAndLeftStillCounts(string how, int exiled)
    {
        using var game = Table(4, "Lightning Bolt", "Memnite");
        var you = game.Alice;
        game.Place(you, "Fireglass Mentor");
        if (how != "none") game.Carol!.LoseLife(1);
        if (how == "lost then left") game.Game.Leave(game.Carol!, LeaveReason.Conceded);
        game.SetTurn(you);
        await game.BeginStepAsync(StepStateType.PostCombatMain);
        Assert.Equal(exiled, you.Zones.Exile.CardsView.Count);
    }

    // CR 608.2d, 702.84a.
    [Fact]
    public async Task AnUnearthedDeskIsUsedAgainAndExiled()
    {
        using var game = Table(2, "Lightning Bolt", "Memnite", "Ornithopter", "Shock");
        var you = game.Alice;
        var desk = (Permanent)game.Place(you, "Mishra's Research Desk");
        game.Script(you).QueueFromRevealed((_, o) => o[1]);
        await Use(game, you, desk, "1");
        Assert.Equal(ZoneType.Graveyard, desk.Zone);
        game.AddMana(you, "1R");
        var unearth = OfferedPriorityActions.For(game.Context(you)).OfType<PriorityAction.ActivateAbility>()
            .Single(a => a.Ability.Source == desk);
        Assert.True(await game.ActAsync(you, unearth));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, desk.Zone);
        game.Script(you).QueueFromRevealed((_, o) => o[0]);
        await Use(game, you, desk, "1");
        Assert.Equal(ZoneType.Exile, desk.Zone);
        var allowed = you.Zones.Exile.CardsView.Cast<Card>().Where(c => c.RuntimeExileCastAllowedCaster == you).Select(c => c.Name).Order();
        Assert.Equal(["Memnite", "Ornithopter"], allowed);
    }
}
