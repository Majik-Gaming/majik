using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>What the shared sacrifice policy says about a board: each case is a reading it got wrong once
/// (Majik-Gaming/majik#6945).</summary>
public sealed class SacrificeJudgementTests
{
    private static Permanent Put(TestGame game, string name, Player? player = null)
    {
        var permanent = (Permanent)game.Place(player ?? game.Alice, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static int? Net(TestGame game, Permanent source, int index = 0) =>
        CreatureSacrificeActivationPolicy.Net(
            source.Abilities.OfType<ActivatedAbility>().Where(a => a.Costs.OfType<Majik.Core.Costs.ISacrificeChoiceCost>().Any())
                .ElementAt(index), game.Alice, game.Players);

    private static bool Wins(TestGame game, Permanent source) =>
        CreatureSacrificeActivationPolicy.Wins(
            source.Abilities.OfType<ActivatedAbility>().First(a => a.Costs.OfType<Majik.Core.Costs.ISacrificeChoiceCost>().Any()),
            game.Alice, game.Players);

    private static void Attack(TestGame game, Player active, params (Permanent Attacker, Permanent[] Blockers)[] fights)
    {
        game.SetTurn(active, StepStateType.DeclareBlockers);
        var defender = ReferenceEquals(active, game.Alice) ? game.Bob : game.Alice;
        var combat = game.Game.BeginCombat(active);
        combat.DeclareAttackers(fights.Select(f => new AttackerDeclaration(f.Attacker, defender)));
        combat.DeclareBlockers(fights.SelectMany(f => f.Blockers.Select(b => new BlockerDeclaration(b, f.Attacker))));
    }

    private static int? Buys(TestGame game, string spell, Permanent fodder) =>
        SacrificeGain.OfSpell(game.Place(game.Alice, spell, ZoneType.Hand), game.Alice, game.Players, fodder);

    // ── A win is one ────────────────────────────────────────────────────

    [Fact]
    public void AnAbilityUsableOnceEachTurn_IsNotCountedTwice()
    {
        using var game = new TestGame(bob: new TestSeat(Life: 7));
        var avalanchers = Put(game, "Akki Avalanchers");
        for (var i = 0; i < 5; i++) Put(game, "Mountain");
        Attack(game, game.Alice, (avalanchers, []));

        Wins(game, avalanchers).Should().BeFalse("+2/+0 once is three damage, not seven");
        game.Bob.LoseLife(4);
        Wins(game, avalanchers).Should().BeTrue();
    }

    [Theory]
    [InlineData(4, 0, false)]
    [InlineData(20, 6, true)]
    public void AnInfectAttackerIsPumpedForPoison_NotForLife(int life, int poison, bool wins)
    {
        using var game = new TestGame(bob: new TestSeat(Life: life));
        var imp = Put(game, "Flesh-Eater Imp");
        for (var i = 0; i < 2; i++) Put(game, "Grizzly Bears");
        if (poison > 0) game.Bob.AddPoisonCounters(poison);
        Attack(game, game.Alice, (imp, []));

        Wins(game, imp).Should().Be(wins);
    }

    [Theory]
    [InlineData("Leyline of Sanctity")]
    [InlineData("Worship")]
    public void DamageThatCannotFinishThePlayer_IsNoWin(string answer)
    {
        using var game = new TestGame(bob: new TestSeat(Life: 2));
        var bombardment = Put(game, "Goblin Bombardment");
        for (var i = 0; i < 3; i++) Put(game, "Grizzly Bears");
        Put(game, "Hill Giant", game.Bob);
        Wins(game, bombardment).Should().BeTrue();

        game.Enter(game.Bob, answer);

        Wins(game, bombardment).Should().BeFalse("everyone can see it on the battlefield");
    }

    [Fact]
    public void ThrowingTheBoardAtOneOpponent_IsNoWin_WhenAnotherThenKills()
    {
        using var game = new TestGame(new TestSeat(Life: 5), new TestSeat(Life: 3), new TestSeat(), dave: new TestSeat());
        var bombardment = Put(game, "Goblin Bombardment");
        for (var i = 0; i < 3; i++) Put(game, "Grizzly Bears");
        Wins(game, bombardment).Should().BeTrue("the others have nothing that kills back");

        Put(game, "Colossal Dreadmaw", game.Carol);

        Wins(game, bombardment).Should().BeFalse();
    }

    // ── A pump ──────────────────────────────────────────────────────────

    [Fact]
    public void APumpThatNeedsTwoActivations_IsNotPaidForOnce()
    {
        using var game = new TestGame();
        var vampire = Put(game, "Blood Bairn");
        Put(game, "Grizzly Bears");
        Put(game, "Grizzly Bears");
        Attack(game, game.Alice, (vampire, [Put(game, "Colossal Dreadmaw", game.Bob)]));

        Net(game, vampire).Should().BeNegative("4/4 neither lives nor kills a 6/6, and the bot activates once");
    }

    [Fact]
    public void ThePumpDoesNotHelpTheCreatureItGivesUp()
    {
        using var game = new TestGame();
        var raider = Put(game, "Mogg Raider");
        raider.Tap();
        var guide = Put(game, "Goblin Guide");
        Attack(game, game.Alice, (guide, [Put(game, "Hill Giant", game.Bob)]));

        Net(game, raider).Should().BeLessThanOrEqualTo(0, "the Guide is both the only fighter and what is given up");
    }

    // ── What it can and cannot hit ──────────────────────────────────────

    [Theory]
    [InlineData("Darksteel Myr")]
    [InlineData("Slippery Bogle")]
    public void OnlyWhatTheSpellCanDestroyIsBought(string theirs)
    {
        using var game = new TestGame();
        var memnite = Put(game, "Memnite");
        Put(game, theirs, game.Bob);

        Buys(game, "Bone Splinters", memnite).Should().Be(0);
    }

    [Fact]
    public void ACardReturnedFromTheGraveyard_IsNotAnOpponentsPermanentRemoved()
    {
        using var game = new TestGame();
        var engineer = Put(game, "Goblin Engineer");
        Put(game, "Memnite");
        Put(game, "Coalition Relic", game.Bob);
        Net(game, engineer).Should().BeNegative("the graveyard is empty");

        game.Place(game.Alice, "Primeval Titan", ZoneType.Graveyard);
        Net(game, engineer).Should().BeNegative("a Titan is not an artifact card with mana value 3 or less");

        game.Place(game.Alice, "Coalition Relic", ZoneType.Graveyard);
        Net(game, engineer).Should().BePositive();
    }

    [Theory]
    [InlineData("Bog Naughty", "Hill Giant", true)]
    [InlineData("Bog Naughty", "Colossal Dreadmaw", false)]
    [InlineData("Plagued Rusalka", "Prodigal Sorcerer", true)]
    [InlineData("Plagued Rusalka", "Hill Giant", false)]
    public void AShrinkIsWorthTheCreatureItKills(string card, string theirs, bool worth)
    {
        using var game = new TestGame();
        var source = Put(game, card);
        Food(game);
        Put(game, "Memnite");
        var target = Put(game, theirs, game.Bob);

        var gain = Net(game, source)!.Value;
        if (worth) gain.Should().BePositive().And.BeLessThan(SacrificeTradePolicy.Value(target));
        else gain.Should().BeNegative();
    }

    private static void Food(TestGame game) =>
        game.Place(game.Alice, Majik.Core.Tokens.TokenFactory.CreateFood(game.Alice));

    [Fact]
    public void EveryFoodOfTheCostIsCounted()
    {
        using var game = new TestGame();
        var sam = Put(game, "Samwise Gamgee");
        for (var i = 0; i < 3; i++) Food(game);
        var one = SacrificeTradePolicy.CostOfGivingUp(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().First(p => p.IsToken));

        Net(game, sam).Should().Be(-3 * one, "three Foods for nothing in the graveyard");
    }

    /// <summary>A Desert is worth giving up for a graveyard only when what lies there is worth more.</summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData("Grizzly Bears", false)]
    [InlineData("Faithless Looting", false)]
    [InlineData("Griselbrand", true)]
    public void AGraveyardIsWorthTheThreatInIt(string? theirs, bool offered)
    {
        using var game = new TestGame();
        var grounds = Put(game, "Scavenger Grounds");
        Put(game, "Mountain");
        Put(game, "Mountain");
        if (theirs is not null) game.Place(game.Bob, theirs, ZoneType.Graveyard);

        (Net(game, grounds) > 0).Should().Be(offered);
        Majik.Bot.Search.LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice)
            .OfType<PriorityAction.ActivateAbility>().Any(a => ReferenceEquals(a.Ability.Source, grounds) && a.Ability is not IManaAbility)
            .Should().Be(offered);
    }

    /// <summary>A creature nobody would hold the exile for is one while a spell is returning it.</summary>
    [Fact]
    public async Task ASpellReturningACreature_IsAThreat()
    {
        using var game = new TestGame();
        var bears = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        int Worth() => GraveyardHateActivationPolicy.ThreatValue(game.Alice, game.Players, game.Game.Services.Stack);
        Worth().Should().Be(0);

        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "BBBB");
        (await game.CastAsync(game.Bob, game.Place(game.Bob, "Zombify", ZoneType.Hand), bears)).Should().BeTrue();

        Worth().Should().Be(SacrificeTradePolicy.CardValue(bears));
    }

    [Fact]
    public void NoSpellDrawsBeyondTheLibrary()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Swamp", ZoneType.Library);
        Buys(game, "Village Rites", Put(game, "Memnite")).Should().Be(int.MinValue, "CR 704.5b");
    }

    // ── Leaving anyway ──────────────────────────────────────────────────

    [Theory]
    [InlineData("Wrath of God", "Grizzly Bears", true)]
    [InlineData("Retribution of the Meek", "Grizzly Bears", false)]
    [InlineData("Retribution of the Meek", "Colossal Dreadmaw", false)]
    [InlineData("Virtue's Ruin", "Grizzly Bears", false)]
    [InlineData("Wrath of God", "Darksteel Myr", false)]
    [InlineData("Final Judgment", "Darksteel Myr", true)]
    [InlineData("Akroma's Vengeance", "Mind Stone", true)]
    [InlineData("Ruinous Ultimatum", "Mind Stone", true)]
    [InlineData("Ruinous Ultimatum", "Forest", false)]
    public void ASweeperDoomsOnlyWhatItSurelyTakes(string spell, string mine, bool doomed)
    {
        using var game = new TestGame();
        var permanent = Put(game, mine);
        game.PushSpell(game.Bob, game.Place(game.Bob, spell, ZoneType.Hand));

        SacrificeSituation.IsDoomed(permanent).Should().Be(doomed);
    }

    [Fact]
    public void TwoBlockersThatKillTheAttackerTogether_AreNotFree()
    {
        using var game = new TestGame();
        Permanent one = Put(game, "Hill Giant"), two = Put(game, "Hill Giant");
        Attack(game, game.Bob, (Put(game, "Craw Wurm", game.Bob), [one, two]));

        SacrificeSituation.IsDoomed(one).Should().BeFalse("3 + 3 is more than the Wurm's 4 toughness");
    }

    [Theory]
    [InlineData("Typhoid Rats", "Craw Wurm", false)]
    [InlineData("Hill Giant", "Colossal Dreadmaw", false)]
    [InlineData("Grizzly Bears", "Craw Wurm", true)]
    public void ABlockerIsFree_OnlyWhenItDiesForNothing(string mine, string attacker, bool doomed)
    {
        using var game = new TestGame();
        var blocker = Put(game, mine);
        Attack(game, game.Bob, (Put(game, attacker, game.Bob), [blocker]));

        SacrificeSituation.IsDoomed(blocker).Should().Be(doomed, "deathtouch kills, and a trampler tramples over no one");
    }

    [Fact]
    public void ABorrowedCreatureIsGivenUpFirst_OnceItHasAttacked()
    {
        using var game = new TestGame();
        var mine = Put(game, "Memnite");
        var titan = Put(game, "Primeval Titan", game.Bob);
        game.Services.Effects.Register(Majik.Core.Effects.ControlEffects.GainUntilEndOfTurn(titan, game.Alice));

        SacrificeTradePolicy.LeastValuableFirst(new[] { titan, mine })[0].Should().BeSameAs(mine, "it can still attack");
        titan.Tap();
        SacrificeTradePolicy.LeastValuableFirst(new[] { mine, titan })[0].Should().BeSameAs(titan, "it goes back at end of turn");
        SacrificeTradePolicy.CostOfGivingUp(titan).Should().Be(0);
    }

    // ── The last blocker ────────────────────────────────────────────────

    [Theory]
    [InlineData(5, false)]
    [InlineData(20, true)]
    public void TheBlockerThatKeepsTheBotAlive_IsNotGivenUpForCards(int life, bool casts)
    {
        using var game = new TestGame(new TestSeat(Life: life, Deck: Enumerable.Repeat("Swamp", 5).ToArray()));
        Put(game, "Memnite");
        Put(game, "Colossal Dreadmaw", game.Bob);
        var rites = game.Place(game.Alice, "Village Rites", ZoneType.Hand);
        var ctx = game.Context();

        var net = CreatureSacrificeActivationPolicy.NetCast(rites, null, null, ctx);

        (net > 0).Should().Be(casts);
    }
}
