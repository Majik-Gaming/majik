using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.OptionalCastPriceInAGameTests;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A bonus that depends on a player's hand, life or spells while an optional price is paid, and the resources one
/// price takes from another (CR 601.2g–h, 611.3a, 704.3).</summary>
[OwnCardRows("a standing bonus or a source of mana while another card's price is paid")]
public sealed class PaidPriceMeetsStandingBonusTests
{
    // CR 611.3a, 704.3: the discard ends the bonus, so the damaged creature dies before anyone can respond.
    [Theory, InlineData("Akki Underling", 2, 1), InlineData("Deathmask Nezumi", 2, 2)]
    public async Task ABonusForSevenCardsEndsAsBuybackDiscardsAndComesBackWithTheSpell(string name, int power, int toughness)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            using var game = new TestGame();
            var hurt = (Creature)game.Place(game.Alice, name);
            var whole = (Creature)game.Place(game.Alice, name);
            var forbid = game.Place(game.Alice, "Forbid", ZoneType.Hand);
            for (var i = 0; i < 8; i++) game.Place(game.Alice, "Island", ZoneType.Hand);
            Assert.Equal((power + 2, toughness + 1), Body(whole));
            hurt.TakeDamage(toughness);
            Assert.False(game.CheckStateBasedActions());
            var opt = game.Place(game.Players[^1], "Opt", ZoneType.Hand);
            var target = game.PushSpell(game.Players[^1], opt);
            game.AddMana(game.Alice, "1UU");
            game.Script(game.Alice).QueueTargets([target]);

            Assert.True(await game.ActAsync(game.Alice, Action(PaidWay(game, forbid))));

            Assert.Equal(6, game.Alice.Zones.Hand.Count);
            Assert.True(game.CheckStateBasedActions());
            Assert.Equal(ZoneType.Graveyard, hurt.Zone);
            Assert.Equal((power, toughness), Body(whole));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, opt.Zone);
            Assert.Equal(ZoneType.Hand, forbid.Zone);
            Assert.Equal((power + 2, toughness + 1), Body(whole));
        }
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task ABonusForAnEmptyHandEndsWhenTheBoughtSpellReturns(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var lizard = (Creature)game.Place(game.Alice, "Thresher Lizard");
        var neheb = (Creature)game.Place(game.Alice, "Neheb, the Worthy");
        var forbid = game.Place(game.Alice, "Forbid", ZoneType.Hand);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Island", ZoneType.Hand);
        Assert.Equal(((3, 2), (2, 2)), (Body(lizard), Body(neheb)));
        var target = game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));
        game.AddMana(game.Alice, "1UU");
        game.Script(game.Alice).QueueTargets([target]);
        Assert.True(await game.ActAsync(game.Alice, Action(PaidWay(game, forbid))));

        Assert.Equal(((4, 4), (4, 2)), (Body(lizard), Body(neheb)));
        lizard.TakeDamage(3);
        Assert.False(game.CheckStateBasedActions());
        await game.ResolveAsync();

        Assert.Equal(2, game.Alice.Zones.Hand.Count);
        Assert.Equal((2, 2), Body(neheb));
        Assert.Equal(ZoneType.Graveyard, lizard.Zone);
    }

    [Theory]
    [InlineData("Divinity of Pride", 4, 4, 4, 4)]
    [InlineData("Angel of Vitality", 2, 2, 2, 2)]
    [InlineData("Honor Troll", 2, 3, 2, 1)]
    public async Task ABonusForHighLifeEndsAsBuybackTakesTheLife(string name, int power, int toughness, int morePower, int moreToughness)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            using var game = new TestGame();
            game.Alice.LifeTotal = 25;
            var hurt = (Creature)game.Place(game.Alice, name);
            var whole = (Creature)game.Place(game.Alice, name);
            Assert.Equal((power + morePower, toughness + moreToughness), Body(whole));
            hurt.TakeDamage(toughness);
            Assert.False(game.CheckStateBasedActions());
            var target = game.Place(game.Players[^1], "Grizzly Bears");
            var slaughter = game.Place(game.Alice, "Slaughter", ZoneType.Hand);
            game.AddMana(game.Alice, "2BB");
            game.Script(game.Alice).QueueTargets([target]);

            Assert.True(await game.ActAsync(game.Alice, Action(PaidWay(game, slaughter))));

            // Paying life is a loss: no "that much plus 1" changes it (CR 119.4).
            Assert.Equal(21, game.Alice.LifeTotal);
            Assert.True(game.CheckStateBasedActions());
            Assert.Equal(ZoneType.Graveyard, hurt.Zone);
            Assert.Equal((power, toughness), Body(whole));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, target.Zone);
            Assert.Equal(ZoneType.Hand, slaughter.Zone);

            var faith = game.Place(game.Alice, "Renewed Faith", ZoneType.Hand);
            game.AddMana(game.Alice, "2W");
            Assert.True(await game.CastAsync(game.Alice, faith));
            await game.ResolveAsync();
            Assert.Equal(name == "Divinity of Pride" ? 27 : 28, game.Alice.LifeTotal);
            Assert.Equal((power + morePower, toughness + moreToughness), Body(whole));
        }
    }

    // CR 614.5, 616.1: each replacement changes its own controller's gain once.
    [Theory, InlineData(2), InlineData(4)]
    public async Task ThatMuchPlusOneCountsOnceForEachControllerOfAGroupGain(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var angel = (Creature)game.Place(game.Alice, "Angel of Vitality");
        var last = game.Players[^1];
        var foesAngel = (Creature)game.Place(last, "Angel of Vitality");
        game.Place(last, "Honor Troll");
        var events = game.Record<LifeChangedEvent>();

        await game.EnterAsync(game.Alice, "Centaur Peacemaker");
        await game.ResolveAsync();

        Assert.Equal(25, game.Alice.LifeTotal);
        Assert.Equal(26, last.LifeTotal);
        foreach (var other in game.Players.Skip(1).SkipLast(1)) Assert.Equal(24, other.LifeTotal);
        Assert.Equal(game.Players.Count, events.Count);
        Assert.Equal(((4, 4), (4, 4)), (Body(angel), Body(foesAngel)));

        // The gain is the target's, whoever cast the spell.
        var hands = game.Place(game.Alice, "Healing Hands", ZoneType.Hand);
        game.Place(game.Alice, "Island", ZoneType.Library);
        game.AddMana(game.Alice, "2W");
        Assert.True(await game.CastAsync(game.Alice, hands, last));
        await game.ResolveAsync();
        Assert.Equal((25, 32), (game.Alice.LifeTotal, last.LifeTotal));
    }

    // CR 601.2i, 707.10: a countered spell was cast, a copy was not.
    [Theory, InlineData(2, false), InlineData(4, true)]
    public async Task ASpellBoughtBackIsCastAgainAndItsCopyIsNot(int seats, bool countered)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var zealot = (Creature)game.Place(game.Alice, "Brightspear Zealot");
        var frog = (Creature)game.Place(game.Alice, "Leapfrog");
        var knight = (Creature)game.Place(game.Alice, "Xerex Strobe-Knight");
        knight.ClearSummoningSickness();
        var makes = Assert.Single(knight.Abilities.OfType<ActivatedAbility>());
        var whispers = game.Place(game.Alice, "Whispers of the Muse", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        Assert.False(frog.HasEffectiveKeyword("Flying"));
        game.AddMana(game.Alice, "5U");
        Assert.True(await game.ActAsync(game.Alice, Action(PaidWay(game, whispers))));
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, Assert.IsType<Spell>(game.Services.Stack.Top), game.Alice);

        Assert.True(frog.HasEffectiveKeyword("Flying"));
        Assert.Equal((2, 4), Body(zealot));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, whispers.Zone);
        Assert.False(await game.ActivateAsync(game.Alice, makes));

        game.AddMana(game.Alice, "5U");
        Assert.True(await game.ActAsync(game.Alice, Action(PaidWay(game, whispers))));
        if (countered) await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", game.Services.Stack.Top!);
        await game.ResolveAsync();
        Assert.Equal(countered ? ZoneType.Graveyard : ZoneType.Hand, whispers.Zone);
        Assert.Equal((4, 4), Body(zealot));
        Assert.True(await game.ActivateAsync(game.Alice, makes));
        await game.ResolveAsync();
        Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
    }

    // CR 601.2g–h: what is sacrificed for mana is gone when the price is paid.
    [Theory]
    [InlineData("Constant Mists", "G", 1, true)]
    [InlineData("Solar Tide", "2WW", 2, true)]
    [InlineData("Solar Tide", "WW", 2, false)]
    [InlineData("Betrayal of Flesh", "2B", 3, true)]
    [InlineData("Betrayal of Flesh", "1B", 3, false)]
    public async Task ALandThatMakesManaBySacrificeNeverPaysTheLandPriceToo(string name, string pool, int veins, bool payable)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            using var game = new TestGame();
            for (var i = 0; i < veins; i++) game.Place(game.Alice, "Crystal Vein");
            game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
            game.Place(game.Bob, "Grizzly Bears");
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            if (pool.Length > 0) game.AddMana(game.Alice, pool);
            var sacrificed = game.Record<PermanentSacrificedEvent>();
            game.Script(game.Alice).OtherTargets = request => request.LegalCandidates.Take(request.MinTargets).ToArray();

            var offered = Offers(game, spell).Where(way => way.HasOptionalPrice).ToArray();
            Assert.Equal(payable ? 1 : 0, offered.Length);
            if (!payable) continue;
            Assert.True(await game.ActAsync(game.Alice, Action(offered[0])), string.Join(" ", game.Script(game.Alice).ActionsReversed));

            Assert.Equal(veins, sacrificed.Count);
            Assert.Empty(game.Alice.Zones.Battlefield.CardsView);
            Assert.True(game.Alice.ManaPool.IsEmpty);
        }
    }

    // The automatic payment keeps the lands the price needs, though each could give two mana.
    [Theory, InlineData(2), InlineData(4)]
    public async Task TheAutomaticPaymentKeepsALandForBuyback(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Dwarven Ruins");
        game.Place(game.Alice, "Forest");
        var fog = game.Place(game.Alice, "Constant Mists", ZoneType.Hand);

        Assert.True(await game.ActAsync(game.Alice, Action(PaidWay(game, fog))));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, fog.Zone);
        Assert.Equal(2, game.Alice.Zones.Battlefield.Count);
    }

    [Theory]
    [InlineData("Tinker", "Crosis's Attendant", "1", "Memnite")]
    [InlineData("Natural Order", "Skyshroud Elf", "2G", "")]
    [InlineData("Altar of Bone", "Skyshroud Elf", "W", "")]
    public async Task APermanentSacrificedForManaIsNotTheSacrificeTheSpellAsks(string name, string source, string pool, string other)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            using var game = new TestGame();
            var permanent = (Permanent)game.Place(game.Alice, source);
            permanent.ClearSummoningSickness();
            var found = game.Place(game.Alice, name == "Tinker" ? "Sol Ring" : "Llanowar Elves", ZoneType.Library);
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            game.AddMana(game.Alice, pool);
            game.Script(game.Alice).QueueLibraryPick(cards => cards.Single(card => card == found));
            if (other.Length > 0)
            {
                Assert.Empty(Offers(game, spell));
                game.Place(game.Alice, other);
                // The engine proposes no source that is sacrificed for its mana: the player names it.
                game.Script(game.Alice).QueueManaFrom(permanent);
            }

            Assert.True(await game.ActAsync(game.Alice, Action(Assert.Single(Offers(game, spell)))),
                string.Join(" ", game.Script(game.Alice).ActionsReversed));
            Assert.Equal(ZoneType.Graveyard, permanent.Zone);
            Assert.Empty(game.Alice.Zones.Battlefield.CardsView);
            await game.ResolveAsync();
            Assert.Equal(name == "Altar of Bone" ? ZoneType.Hand : ZoneType.Battlefield, found.Zone);
        }
    }

    // CR 601.2g-h: mana is made before a price is paid, so the defender that is sacrificed still counts for the mana.
    // The automatic payment alone finds it, and nothing is offered when one defender fewer makes too little.
    [Theory]
    [InlineData("Overgrown Battlement;Overgrown Battlement", true)]
    [InlineData("Overgrown Battlement;Wall of Vines;Forest;Forest", true)]
    [InlineData("Overgrown Battlement;Grizzly Bears;Forest;Forest", false)]
    public async Task ADefenderSacrificedForThePriceStillCountsForItsMana(string board, bool offered)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            using var game = new TestGame();
            foreach (var name in board.Split(';')) ((Permanent)game.Place(game.Alice, name)).ClearSummoningSickness();
            game.Place(game.Players[^1], "Wall of Vines");
            var found = game.Place(game.Alice, "Llanowar Elves", ZoneType.Library);
            var spell = game.Place(game.Alice, "Natural Order", ZoneType.Hand);
            game.Script(game.Alice).QueueLibraryPick(cards => cards.Single(card => card == found));
            var before = game.Alice.Zones.Battlefield.Count;

            var offers = Offers(game, spell);
            Assert.Equal(offered, offers.Length > 0);
            if (!offered) continue;
            Assert.True(await game.ActAsync(game.Alice, Action(offers[0])), string.Join(" ", game.Script(game.Alice).ActionsReversed));
            Assert.Equal(before - 1, game.Alice.Zones.Battlefield.Count);
            Assert.True(game.Alice.ManaPool.IsEmpty);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Battlefield, found.Zone);
        }
    }

    // CR 602.1b, 602.5: the condition is asked as the ability is activated, never again.
    [Theory, InlineData(2), InlineData(4)]
    public async Task LibraryOfAlexandriaDrawsAfterBazaarChangedTheHand(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var library = (Permanent)game.Place(game.Alice, "Library of Alexandria");
        var bazaar = (Permanent)game.Place(game.Alice, "Bazaar of Baghdad");
        var goblin = (Creature)game.Place(game.Alice, "Akki Underling");
        for (var i = 0; i < 7; i++) game.Place(game.Alice, "Island", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        var draws = library.Abilities.OfType<ActivatedAbility>().Single(ability => ability is not IManaAbility);
        Assert.True(await game.ActivateAsync(game.Alice, draws));
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(bazaar.Abilities.OfType<ActivatedAbility>())));
        using (game.Game.EnterScope())
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
        Assert.Equal(6, game.Alice.Zones.Hand.Count);
        Assert.Equal((2, 1), Body(goblin));

        await game.ResolveAsync();

        Assert.Equal(7, game.Alice.Zones.Hand.Count);
        Assert.Equal((4, 2), Body(goblin));
        library.Untap();
        Assert.True(await game.ActivateAsync(game.Alice, draws));
        await game.ResolveAsync();
        library.Untap();
        Assert.Equal(8, game.Alice.Zones.Hand.Count);
        Assert.False(await game.ActivateAsync(game.Alice, draws));
    }

    // CR 121.2, 608.2c: each card a joined spell draws counts, and a discard after them takes nothing back.
    [Theory, InlineData(2), InlineData(4)]
    public async Task TwoCardsDrawnByOneJoinedSpellCountForItsControllerOnly(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var stalker = (Creature)game.Place(game.Alice, "Trench Stalker");
        var foes = (Creature)game.Place(game.Players[^1], "Trench Stalker");
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        await ScenarioKit.Cast(game, game.Alice, "Artificer's Epiphany", "2U");
        Assert.False(stalker.HasEffectiveKeyword("Deathtouch"));
        await game.ResolveAsync();

        Assert.Single(game.Alice.Zones.Hand.GetCards());
        Assert.True(stalker.HasEffectiveKeyword("Deathtouch") && stalker.HasEffectiveKeyword("Lifelink"));
        Assert.False(foes.HasEffectiveKeyword("Deathtouch") || foes.HasEffectiveKeyword("Lifelink"));
    }

    // CR 700.2, 702.42: both chosen modes, the answered steps and the standing bonuses are the same in the copied game.
    [Fact]
    public async Task ACopiedGameFinishesTheEntwinedSpellAndTheJoinedStepsOnItsOwn()
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var victim = game.Place(game.Players[^1], "Grizzly Bears");
        var angel = (Creature)game.Place(game.Alice, "Angel of Vitality");
        var zealot = (Creature)game.Place(game.Alice, "Brightspear Zealot");
        var peacemaker = game.Place(game.Alice, "Centaur Peacemaker", ZoneType.Graveyard);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Forest");
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        var betrayal = game.Place(game.Alice, "Betrayal of Flesh", ZoneType.Hand);
        game.AddMana(game.Alice, "5B");
        game.Script(game.Alice).OtherTargets = request => request.LegalCandidates.Contains(victim) ? [victim] : [peacemaker];
        Assert.True(await game.ActAsync(game.Alice, Action(PaidWay(game, betrayal))));
        await ScenarioKit.Cast(game, game.Alice, "Artificer's Epiphany", "2U");
        Assert.Equal((4, 4), Body(zealot));

        var fork = SandboxGame.From(game.Players, new GameRandom(70229), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.True(fork.State.IsComplete);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        Assert.Equal((2, 20, ZoneType.Battlefield), (game.Services.Stack.Count, game.Alice.LifeTotal, victim.Zone));
        Check(fork.Game.Players);

        await game.ResolveAsync();
        Check(game.Players);

        static void Check(IReadOnlyList<Player> players)
        {
            var you = players[0];
            Assert.Equal(new[] { 25, 24, 24, 24 }, players.Select(player => player.LifeTotal));
            Assert.Single(you.Zones.Hand.GetCards());
            Assert.Contains(players[^1].Zones.Graveyard.GetCards(), card => card.Name == "Grizzly Bears");
            Assert.Equal((4, 4), Body(you.Zones.Battlefield.CardsView.OfType<Creature>().Single(card => card.Name == "Angel of Vitality")));
            Assert.Contains(you.Zones.Battlefield.CardsView, card => card.Name == "Centaur Peacemaker");
            Assert.DoesNotContain(you.Zones.Battlefield.CardsView, card => card.Name == "Forest");
        }
    }

    private static CastOption[] Offers(TestGame game, Card card)
    {
        var context = game.Context();
        return [.. CastOptions.Candidates(game.Alice, context).Where(way => ReferenceEquals(way.Card, card))
            .Select(new OfferDryRun(context, game.Services.Effects).Offer).OfType<CastOption>()];
    }

    private static (int Power, int Toughness) Body(Permanent creature) =>
        (creature.GetEffectivePower(), creature.GetEffectiveToughness());
}
