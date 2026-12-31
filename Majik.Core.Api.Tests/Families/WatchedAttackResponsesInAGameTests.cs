using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What changes between a declared attack and the resolution of the ability that watched it.</summary>
[WholeCards.OwnCardRows("A reselected attack, a creature that is a new object, and values that change before the watcher resolves.")]
public sealed class WatchedAttackResponsesInAGameTests
{
    // CR 508.5, 508.7a: "defending player" and "it's attacking" ask what the creature attacks now; "that player" is the
    // one the event named, whom the creature still counts as having attacked.
    [Theory]
    [InlineData("Campaign of Vengeance", true)]
    [InlineData("Leeching Sliver", true)]
    [InlineData("Hellrider", true)]
    [InlineData("Raid Bombardment", true)]
    [InlineData("Cavalcade of Calamity", true)]
    [InlineData("Calculating Lich", false)]
    public async Task TheWordsDecideWhichPlayerARedirectedAttackCosts(string card, bool followsTheAttack)
    {
        using var game = Seats(4);
        var dave = game.Players[3];
        game.Place(game.Alice, card);
        var attacker = new WatchedCreatureFixtures.Creature(Power: 1, Type: CardSubtype.Sliver).Place(game, game.Alice);

        await Redirected(game, attacker, dave, () =>
        {
            Assert.Equal(followsTheAttack ? 20 : 19, game.Bob.LifeTotal);
            Assert.Equal(followsTheAttack ? 19 : 20, dave.LifeTotal);
            Assert.Equal(20, game.Carol.LifeTotal);
        });
    }

    // CR 508.5, 608.2b: the target is no longer a creature the defending player controls.
    [Theory]
    [InlineData("Captain America's Shield")]
    [InlineData("Heart-Piercer Bow")]
    [InlineData("Thunder Lasso")]
    public async Task ATargetOfTheFirstDefenderIsIllegalOnceTheHostAttacksAnotherPlayer(string card)
    {
        using var game = Seats(4);
        var host = Bear(game, game.Alice);
        ((Permanent)game.Place(game.Alice, card)).AttachTo(host);
        var target = new WatchedCreatureFixtures.Creature().Place(game, game.Bob);
        var other = new WatchedCreatureFixtures.Creature().Place(game, game.Players[3]);
        game.Script(game.Alice).QueueTargets([target]);

        await Redirected(game, host, game.Players[3], () =>
        {
            Assert.All(new[] { target, other }, creature => Assert.False(creature.IsTapped));
            Assert.All(new[] { target, other }, creature => Assert.Equal(0, creature.MarkedDamage));
        });
    }

    // CR 400.7: the creature that came back never attacked.
    [Theory]
    [InlineData("Caltrops")]
    [InlineData("Gahiji, Honored One")]
    [InlineData("Gravity Well")]
    [InlineData("Stonebrow, Krosan Hero")]
    [InlineData("Stonehoof Chieftain")]
    [InlineData("Byrke, Long Ear of the Law")]
    public async Task TheWatcherLeavesACreatureThatCameBackAlone(string card)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Seats(seats);
            var body = new WatchedCreatureFixtures.Creature(Keyword: card.StartsWith("Stonebrow", StringComparison.Ordinal) ? "Trample" : "Flying");
            var attacker = body.Place(game, game.Alice);
            attacker.Counters.Add(CounterType.PlusOnePlusOne, 1);
            var source = game.Place(game.Alice, card);
            var hits = game.Record<DamageDealtEvent>();

            await Declare(game, game.Alice, (attacker, game.Players[^1]));
            Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>(), ability => ability.Source == source);
            game.Leave(attacker, ZoneType.Exile);
            game.Place(game.Alice, attacker);
            var keywords = Keywords();
            await game.ResolveAsync();

            Assert.Empty(hits);
            Assert.Equal((2, 3), (attacker.GetEffectivePower(), attacker.GetEffectiveToughness()));
            Assert.Equal(keywords, Keywords());

            (bool, bool, bool) Keywords() => (attacker.HasEffectiveKeyword("Flying"), attacker.HasEffectiveKeyword("Trample"),
                attacker.HasEffectiveKeyword("Indestructible"));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CaughtInTheBrightsExilesItsHostOnceAndNoNewObject(bool blinked)
    {
        using var game = Seats(4);
        var host = Bear(game, game.Bob);
        var aura = (Permanent)game.Place(game.Alice, "Caught in the Brights");
        aura.AttachAura(host);
        var vehicle = new WatchedCreatureFixtures.Creature(Type: CardSubtype.Vehicle);
        var first = vehicle.Place(game, game.Alice);
        var second = vehicle.Place(game, game.Alice);

        await Declare(game, game.Alice, (first, game.Bob), (second, game.Carol));
        Assert.Equal(2, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count());
        if (blinked)
        {
            game.Leave(host, ZoneType.Exile);
            game.Place(game.Bob, host);
        }
        await game.ResolveAsync();

        Assert.Equal(blinked ? ZoneType.Battlefield : ZoneType.Exile, host.Zone);
        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.Equal(ZoneType.Battlefield, second.Zone);
    }

    // CR 113.7a, 608.2h: the creature deals the damage as it last was, for the controller it had.
    [Fact]
    public async Task ExtraArmsDealsDamageFromACreatureThatHasLeft()
    {
        using var game = Seats(4);
        var host = new WatchedCreatureFixtures.Creature(Keyword: "Lifelink").Place(game, game.Bob);
        ((Permanent)game.Place(game.Alice, "Extra Arms")).AttachAura(host);
        var hits = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueueTargets([game.Carol]);

        await Declare(game, game.Bob, (host, game.Players[3]));
        game.Leave(host, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(host, Assert.Single(hits).SourceCard);
        Assert.Equal(18, game.Carol.LifeTotal);
        Assert.Equal(22, game.Bob.LifeTotal);
    }

    // CR 613.7: the loss removes what stands before it, from every source, and nothing that is granted afterwards.
    [Fact]
    public async Task ALostKeywordComesBackOnlyFromALaterGrant()
    {
        using var game = Seats(4);
        game.Place(game.Alice, "Levitation");
        game.Place(game.Carol, "Gravity Well");
        var once = new WatchedCreatureFixtures.Creature(Keyword: "Flying").Place(game, game.Alice);
        var again = new WatchedCreatureFixtures.Creature(Keyword: "Flying").Place(game, game.Alice);

        await Declare(game, game.Alice, (once, game.Bob), (again, game.Carol));
        await game.ResolveAsync();
        Assert.False(once.HasEffectiveKeyword("Flying"));
        Assert.False(again.HasEffectiveKeyword("Flying"));

        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(again, "Flying"));
        Assert.False(once.HasEffectiveKeyword("Flying"));
        Assert.True(again.HasEffectiveKeyword("Flying"));
    }

    // CR 603.2: the declaration alone is asked. Gahiji makes the creature 4/2 before or after the other ability resolves.
    [Fact]
    public async Task AQualifierIsAskedAtTheDeclarationOnly()
    {
        using var game = Seats(4);
        game.Place(game.Alice, "Gahiji, Honored One");
        game.Place(game.Alice, "Master Symmetrist");
        game.Place(game.Alice, "MacCready, Lamplight Mayor");
        var fits = Bear(game, game.Alice);
        var later = new WatchedCreatureFixtures.Creature(Power: 3, Toughness: 5).Place(game, game.Alice);

        await Declare(game, game.Alice, (fits, game.Bob), (later, game.Bob));
        Assert.Equal(4, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count());
        fits.Counters.Add(CounterType.PlusOnePlusOne, 2);
        later.Counters.Add(CounterType.MinusOneMinusOne, 1);
        await game.ResolveAsync();

        Assert.Equal((6, 4), (fits.GetEffectivePower(), fits.GetEffectiveToughness()));
        Assert.True(fits.HasEffectiveKeyword("Trample"));
        Assert.True(fits.HasEffectiveKeyword("Skulk"));
        Assert.False(later.HasEffectiveKeyword("Trample"));
        Assert.False(later.HasEffectiveKeyword("Skulk"));
    }

    // CR 608.2h: both numbers are counted as the ability resolves.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CountersAndDevotionAreCountedAtResolution(bool scales)
    {
        using var game = Seats(4);
        game.Place(game.Alice, "Byrke, Long Ear of the Law");
        if (scales) game.Place(game.Alice, "Hardened Scales");
        var attacker = Bear(game, game.Alice);
        attacker.Counters.Add(CounterType.PlusOnePlusOne, 1);
        var might = (Permanent)game.Place(game.Alice, "Thunderous Might");
        might.AttachAura(attacker);

        await Declare(game, game.Alice, (attacker, game.Bob));
        attacker.Counters.Add(CounterType.PlusOnePlusOne, 2);
        new WatchedCreatureFixtures.Creature(Mana: "{R}{R}{R}").Place(game, game.Alice);
        await game.ResolveAsync();

        var counters = scales ? 7 : 6;
        Assert.Equal(counters, attacker.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal((2 + counters + 4, 2 + counters), (attacker.GetEffectivePower(), attacker.GetEffectiveToughness()));
    }

    // CR 508.5, 608.2h: three people. The attacker's controller is asked as the ability resolves, the defender stays the
    // player it attacked before it left combat, and "you" is the watcher's controller.
    [Theory]
    [InlineData("MacCready, Lamplight Mayor", 2, 0, 0, -2)]
    [InlineData("Blood Reckoning", 0, 0, 0, -1)]
    [InlineData("Curse of the Forsaken", 0, 0, 0, 1)]
    [InlineData("Campaign of Vengeance", 1, 0, -1, 0)]
    [InlineData("Calculating Lich", 0, 0, -1, 0)]
    public async Task AStolenAttackerHasAnotherControllerButTheSameDefender(string card, int you, int actor, int defending, int thief)
    {
        using var game = Seats(4);
        var dave = game.Players[3];
        var source = (Permanent)game.Place(game.Alice, card);
        var yours = card is "Campaign of Vengeance" or "Calculating Lich";
        var active = yours ? game.Alice : game.Bob;
        var defender = card == "Curse of the Forsaken" || yours ? game.Carol : game.Alice;
        if (card == "Curse of the Forsaken") source.AttachAura(game.Carol);
        var attacker = new WatchedCreatureFixtures.Creature(Power: 4, Toughness: 4).Place(game, active);

        await Declare(game, active, (attacker, defender));
        Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>());
        attacker.ChangeController(dave);
        await game.ResolveAsync();

        Assert.Equal((20 + you, 20 + actor, 20 + defending, 20 + thief),
            (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal, dave.LifeTotal));
    }

    // CR 506.4c, 508.5: nothing is attacked any more, and the damage goes to no one.
    [Theory]
    [InlineData("Hellrider")]
    [InlineData("Raid Bombardment")]
    [InlineData("Cavalcade of Calamity")]
    public async Task APlaneswalkerThatHasLeftTakesTheWatchersDamageToNoOne(string card)
    {
        foreach (var gone in new[] { false, true })
        {
            using var game = Seats(4);
            game.Place(game.Alice, card);
            var walker = (Permanent)game.Place(game.Bob, "Karn, the Great Creator");
            var attacker = new WatchedCreatureFixtures.Creature(Power: 1).Place(game, game.Alice);
            var hits = game.Record<DamageDealtEvent>();

            await Declare(game, game.Alice, (attacker, walker));
            if (gone) game.Leave(walker, ZoneType.Exile);
            await game.ResolveAsync();

            Assert.Equal(gone ? 0 : 1, hits.Count);
            Assert.All(game.Players, seat => Assert.Equal(20, seat.LifeTotal));
        }
    }

    // CR 508.5: the defending player of an attacked battle is its protector. A battle is no player and no planeswalker.
    [Fact]
    public async Task AnAttackedBattlesProtectorIsTheDefendingPlayer()
    {
        using var game = Seats(4);
        foreach (var card in new[] { "Campaign of Vengeance", "Raid Bombardment", "Calculating Lich", "Gahiji, Honored One" })
            game.Place(game.Alice, card);
        var battle = await AttackedRecipientInAGameTests.Battle(game, game.Bob);
        var attacker = new WatchedCreatureFixtures.Creature(Power: 1).Place(game, game.Alice);

        await Declare(game, game.Alice, (attacker, battle));
        Assert.Equal(2, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count());
        await game.ResolveAsync();

        Assert.Equal((21, 19), (game.Alice.LifeTotal, game.Bob.LifeTotal));
        Assert.Equal(1, attacker.GetEffectivePower());
    }

    // CR 603.2c, 701.21a: each attacker triggers it, and the second ability finds nothing to sacrifice.
    [Fact]
    public async Task TwoAttackersSacrificeSpiritualAsylumOnce()
    {
        using var game = Seats(4);
        var asylum = (Permanent)game.Place(game.Alice, "Spiritual Asylum");
        var other = (Permanent)game.Place(game.Alice, "Spiritual Asylum");
        var first = Bear(game, game.Alice);
        var second = Bear(game, game.Alice);
        other.ChangeController(game.Carol);

        await Declare(game, game.Alice, (first, game.Bob), (second, game.Carol));
        Assert.Equal(2, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count(ability => ability.Source == asylum));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, asylum.Zone);
        Assert.Equal(ZoneType.Battlefield, other.Zone);
        Assert.All(new[] { first, second }, creature => Assert.Equal(ZoneType.Battlefield, creature.Zone));
    }

    /// <summary>Alice attacks Bob; with the watcher's ability on the stack Carol moves the attack to <paramref name="to"/>.</summary>
    private static async Task Redirected(TestGame game, Permanent attacker, Player to, Action afterwards)
    {
        attacker.ClearSummoningSickness();
        var signpost = game.Place(game.Carol, "Misleading Signpost", ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        var responded = false;
        game.Script(game.Carol).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>());
            responded = true;
            game.AddMana(game.Carol, "2U");
            game.Script(game.Carol).QueueTargets([attacker]);
            game.Script(game.Carol).QueueChoice(_ => [to]);
            return new PriorityAction.CastSpell(signpost, []);
        });
        var seen = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Assert.Same(to, game.Game.Combat!.DefendingPlayerOf(attacker));
            afterwards();
            seen = true;
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(game.Alice, 5, 5);

        Assert.True(responded);
        Assert.True(seen);
    }
}
