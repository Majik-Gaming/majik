using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Majik.Core.Api.Tests.WholeCards;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What the bot does with a card that lends a quoted ability for a turn: it casts it when the ability does
/// something before cleanup takes it (CR 514.2), and keeps it otherwise.</summary>
[OwnCardRows("The bot casts or keeps each card by what the lent ability would do this turn.")]
[Trait("NotAGuard", "Bot games of the quoted-abilities release.")]
public sealed class QuotedForATurnBotGamesTests
{
    [Theory]
    [InlineData("Feign Death", "Swamp", 2)]
    [InlineData("Feign Death", "Swamp", 4)]
    [InlineData("Undying Malice", "Swamp", 2)]
    [InlineData("Supernatural Stamina", "Swamp", 2)]
    public async Task ItAnswersRemovalOfItsCreatureWithTheReturn(string card, string land, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = (Permanent)game.Place(alice, "Grizzly Bears");
        game.Place(alice, land);
        var held = game.Place(alice, card, ZoneType.Hand);
        game.SetAgent(alice, new HeuristicBotAgent());
        var bolt = game.Place(bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(bob, "{R}");

        Assert.True(await game.CastAsync(bob, bolt, bears));
        await game.ResolveAsync();

        Assert.Contains(held, alice.Zones.Graveyard.GetCards());
        Assert.Contains(bears, alice.Zones.Battlefield.GetCards());
    }

    [Theory]
    [InlineData("Feign Death", 2)]
    [InlineData("Undying Malice", 4)]
    [InlineData("Demonic Gifts", 2)]
    public async Task ItKeepsTheReturnWithNothingToAnswer(string card, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        game.Place(alice, "Grizzly Bears");
        game.Place(bob, "Hill Giant");
        game.Place(alice, "Swamp");
        game.Place(alice, "Swamp");
        game.Place(alice, "Swamp", ZoneType.Library);
        var held = game.Place(alice, card, ZoneType.Hand);
        game.SetAgent(alice, new HeuristicBotAgent());

        await game.RunTurnAsync(alice);

        Assert.Contains(held, alice.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ItDrawsWithACreatureThatConnects(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = (Permanent)game.Place(alice, "Grizzly Bears");
        bears.ClearSummoningSickness();
        game.Place(alice, "Forest");
        for (var i = 0; i < 3; i++) game.Place(alice, "Forest", ZoneType.Library);
        var held = game.Place(alice, "Warriors' Lesson", ZoneType.Hand);
        game.SetAgent(alice, new HeuristicBotAgent());

        await game.RunTurnAsync(alice);

        Assert.Contains(held, alice.Zones.Graveyard.GetCards());
        // The turn's draw and the Lesson's.
        Assert.Single(alice.Zones.Library.GetCards());
    }

    [Theory]
    [InlineData("Shoving Match", "Island", 2)]
    [InlineData("Shoving Match", "Island", 4)]
    [InlineData("Brawl", "Mountain", 2)]
    public async Task ItHoldsAGroupGrantThatGivesTheOtherSideMore(string card, string land, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        ((Permanent)game.Place(alice, "Grizzly Bears")).ClearSummoningSickness();
        for (var i = 0; i < 3; i++) ((Permanent)game.Place(bob, "Hill Giant")).ClearSummoningSickness();
        for (var i = 0; i < 5; i++) game.Place(alice, land);
        game.Place(alice, land, ZoneType.Library);
        var held = game.Place(alice, card, ZoneType.Hand);
        game.SetAgent(alice, new HeuristicBotAgent());

        await game.RunTurnAsync(alice);

        Assert.Contains(held, alice.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData("Retraction Helix", 2)]
    [InlineData("Retraction Helix", 4)]
    [InlineData("Banishing Knack", 2)]
    public async Task ItUsesTheTapItLends(string card, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        ((Permanent)game.Place(alice, "Grizzly Bears")).ClearSummoningSickness();
        var theirs = game.Place(bob, "Colossal Dreadmaw");
        game.Place(alice, "Island");
        game.Place(alice, "Island", ZoneType.Library);
        var held = game.Place(alice, card, ZoneType.Hand);
        game.SetAgent(alice, new HeuristicBotAgent());

        await game.RunTurnAsync(alice);

        Assert.Contains(held, alice.Zones.Graveyard.GetCards());
        Assert.Contains(theirs, bob.Zones.Hand.GetCards());
    }

    /// <summary>The engine's bot and the desktop client's, whose own pick of the target is tested without its search.</summary>
    private static void SeatBot(TestGame game, Player seat, bool desktop) => game.SetAgent(seat, desktop
        ? new BotPlayerAgent(seat, new BotConfig("Default", RandomSeed: 1, PrioritySearchEnabled: false)) : new HeuristicBotAgent());

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static int Lent(Permanent permanent) => permanent.Abilities.OfType<TriggeredAbility>().Count();

    // CR 603.10a. A bigger creature stands beside the one that dies.
    [Theory]
    [InlineData("Feign Death", "Lightning Bolt", "{R}", false)]
    [InlineData("Feign Death", "Lightning Bolt", "{R}", true)]
    [InlineData("Fake Your Own Death", "Murder", "{1}{B}{B}", false)]
    [InlineData("Fake Your Own Death", "Murder", "{1}{B}{B}", true)]
    [InlineData("Infuse with Vitality", "Lightning Bolt", "{R}", false)]
    [InlineData("Infuse with Vitality", "Lightning Bolt", "{R}", true)]
    [InlineData("Verdant Rebirth", "Lightning Bolt", "{R}", false)]
    [InlineData("Verdant Rebirth", "Lightning Bolt", "{R}", true)]
    public async Task TheCreatureInDangerGetsTheReturn(string card, string removal, string mana, bool desktop)
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = Ready(game, alice, "Grizzly Bears");
        var dreadmaw = Ready(game, alice, "Colossal Dreadmaw");
        // Enough for the spell alone, so a creature that came back to the hand stays there.
        for (var i = 0; i < (card == "Verdant Rebirth" ? 2 : 3); i++) game.Place(alice, "Bayou");
        for (var i = 0; i < 6; i++) game.Place(alice, "Swamp", ZoneType.Library);
        var held = game.Place(alice, card, ZoneType.Hand);
        SeatBot(game, alice, desktop);
        game.AddMana(bob, mana);

        Assert.True(await game.CastAsync(bob, game.Place(bob, removal, ZoneType.Hand), bears));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, held.Zone);
        Assert.Equal(card == "Verdant Rebirth" ? ZoneType.Hand : ZoneType.Battlefield, bears.Zone);
        Assert.Equal(0, Lent(dreadmaw));
    }

    // CR 704.5g: it isn't destroyed, so it does not die.
    [Theory]
    [InlineData("Shock", "{R}", false)]
    [InlineData("Shock", "{R}", true)]
    [InlineData("Swords to Plowshares", "{W}", false)]
    [InlineData("Swords to Plowshares", "{W}", true)]
    [InlineData("Unsummon", "{U}", false)]
    [InlineData("Unsummon", "{U}", true)]
    public async Task ItKeepsTheReturnWhenTheSpellDoesNotKill(string removal, string mana, bool desktop)
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var dreadmaw = Ready(game, alice, "Colossal Dreadmaw");
        game.Place(alice, "Swamp");
        var held = game.Place(alice, "Feign Death", ZoneType.Hand);
        SeatBot(game, alice, desktop);
        game.AddMana(bob, mana);

        Assert.True(await game.CastAsync(bob, game.Place(bob, removal, ZoneType.Hand), dreadmaw));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, held.Zone);
    }

    // CR 113.7a: an ability on the stack is read for what it does, like a spell.
    [Theory]
    [InlineData("Prodigal Sorcerer", "", "Elvish Mystic", true, false)]
    [InlineData("Prodigal Sorcerer", "", "Elvish Mystic", true, true)]
    [InlineData("Prodigal Sorcerer", "", "Colossal Dreadmaw", false, false)]
    [InlineData("Prodigal Sorcerer", "", "Colossal Dreadmaw", false, true)]
    [InlineData("Goldmeadow Harrier", "{W}", "Elvish Mystic", false, false)]
    [InlineData("Goldmeadow Harrier", "{W}", "Elvish Mystic", false, true)]
    public async Task ItAnswersAnAbilityOnlyWhenItKills(string source, string mana, string victim, bool answers, bool desktop)
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var aimed = Ready(game, alice, victim);
        game.Place(alice, "Swamp");
        var held = game.Place(alice, "Feign Death", ZoneType.Hand);
        var ability = Ready(game, bob, source).Abilities.OfType<ActivatedAbility>().Single();
        SeatBot(game, alice, desktop);
        if (mana.Length > 0) game.AddMana(bob, mana);

        Assert.True(await game.ActivateAsync(bob, ability, aimed));
        await game.ResolveAsync();

        Assert.Equal(answers ? ZoneType.Graveyard : ZoneType.Hand, held.Zone);
        Assert.Equal(ZoneType.Battlefield, aimed.Zone);
    }

    // CR 111.7, 400.7: a token does not come back, and a borrowed creature comes back to its owner.
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ItKeepsTheReturnForACardOfItsOwn(bool token, bool desktop)
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        if (token)
        {
            game.AddMana(alice, "{1}{W}");
            Assert.True(await game.CastAsync(alice, game.Place(alice, "Raise the Alarm", ZoneType.Hand)));
            await game.ResolveAsync();
        }
        else Ready(game, bob, "Grizzly Bears").ChangeController(alice);
        var aimed = alice.Zones.Battlefield.GetCards().OfType<Permanent>().First();
        game.Place(alice, "Swamp");
        var held = game.Place(alice, "Feign Death", ZoneType.Hand);
        SeatBot(game, alice, desktop);
        game.AddMana(bob, "{R}");

        Assert.True(await game.CastAsync(bob, game.Place(bob, "Lightning Bolt", ZoneType.Hand), aimed));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, held.Zone);
    }

    // CR 400.7: the second return would find no card.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ItLendsOneReturnNotTwo(bool desktop)
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = Ready(game, alice, "Grizzly Bears");
        for (var i = 0; i < 2; i++) game.Place(alice, "Swamp");
        for (var i = 0; i < 2; i++) game.Place(alice, "Feign Death", ZoneType.Hand);
        SeatBot(game, alice, desktop);
        game.AddMana(bob, "{R}");

        Assert.True(await game.CastAsync(bob, game.Place(bob, "Lightning Bolt", ZoneType.Hand), bears));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, bears.Zone);
        Assert.Single(alice.Zones.Hand.GetCards());
    }

    // CR 603.3d: the lent trigger needs a target.
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ShowstopperWaitsForACreatureToHit(bool opposed, bool desktop)
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = Ready(game, alice, "Grizzly Bears");
        var theirs = opposed ? Ready(game, bob, "Walking Corpse") : null;
        for (var i = 0; i < 3; i++) game.Place(alice, "Badlands");
        var held = game.Place(alice, "Showstopper", ZoneType.Hand);
        SeatBot(game, alice, desktop);
        game.AddMana(bob, "{R}");

        Assert.True(await game.CastAsync(bob, game.Place(bob, "Lightning Bolt", ZoneType.Hand), bears));
        await game.ResolveAsync();

        Assert.Equal(opposed ? ZoneType.Graveyard : ZoneType.Hand, held.Zone);
        if (theirs is not null) Assert.Equal(ZoneType.Graveyard, theirs.Zone);
    }

    [Theory]
    [InlineData("Infuse with Vitality", false)]
    [InlineData("Infuse with Vitality", true)]
    [InlineData("Verdant Rebirth", false)]
    [InlineData("Verdant Rebirth", true)]
    // No bot uses the lent taps well, so none is lent.
    [InlineData("Shoving Match", false)]
    [InlineData("Shoving Match", true)]
    public async Task ItKeepsTheSpellWithNothingForItToDo(string card, bool desktop)
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        foreach (var name in new[] { "Grizzly Bears", "Hill Giant", "Savannah Lions" }) Ready(game, alice, name);
        for (var i = 0; i < 2; i++) game.Place(alice, "Bayou");
        for (var i = 0; i < 2; i++) game.Place(alice, "Tropical Island");
        game.Place(alice, "Forest", ZoneType.Library);
        // Nothing attacks into it, so no creature of the bot's is about to die.
        var held = game.Place(alice, card, ZoneType.Hand);
        Ready(game, bob, "Ornithopter");
        SeatBot(game, alice, desktop);

        await game.RunTurnAsync(alice);

        Assert.Equal(ZoneType.Hand, held.Zone);
    }

    // CR 510.4, 704.5g-h: what the fight really does decides, not the power across the table.
    [Theory]
    [InlineData("Grizzly Bears", "Hill Giant", false)]
    [InlineData("White Knight", "Grizzly Bears", true)]
    [InlineData("Colossal Dreadmaw", "Typhoid Rats", false)]
    [InlineData("Colossal Dreadmaw", "Hill Giant", true)]
    public async Task ItLendsTheReturnInAFightItsCreatureLoses(string attacker, string blocker, bool holds)
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var (own, theirs) = (Ready(game, alice, attacker), Ready(game, bob, blocker));
        game.Place(alice, "Swamp", ZoneType.Library);
        var held = game.Place(alice, "Feign Death", ZoneType.Hand);
        bool? asked = null;
        game.Script(alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(own, bob)]));
        game.Script(bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(theirs, own)]));
        game.Script(alice).QueuePriorityAt(StepStateType.DeclareBlockers, context =>
        {
            asked = TurnChangePolicy.HoldsSpell(context.SpellDefinitions!.Invoke(held, alice), held, alice, context);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(alice);

        Assert.Equal(holds, asked);
    }

    // CR 510.1c, 603.2: an attacker that gets through takes the artifact with it; with no attack there is no target for it.
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task DreadmawsIreGoesToAnAttackerThatConnects(bool attacks, bool desktop)
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = (Permanent)game.Place(alice, "Grizzly Bears");
        if (attacks) bears.ClearSummoningSickness();
        else bears.Tap();
        var ring = game.Place(bob, "Sol Ring");
        game.Place(alice, "Mountain");
        for (var i = 0; i < 6; i++) game.Place(alice, "Mountain", ZoneType.Library);
        var held = game.Place(alice, "Dreadmaw's Ire", ZoneType.Hand);
        SeatBot(game, alice, desktop);

        await game.PlayOnAsync(alice, 1, 1);

        Assert.Equal(attacks ? (ZoneType.Graveyard, ZoneType.Graveyard, 16) : (ZoneType.Hand, ZoneType.Battlefield, 20),
            (held.Zone, ring.Zone, bob.LifeTotal));
    }

    // CR 122.1c: the shield counter goes, the creature stays.
    [Theory]
    [InlineData("Murder", "{1}{B}{B}", false)]
    [InlineData("Murder", "{1}{B}{B}", true)]
    [InlineData("Lightning Bolt", "{R}", false)]
    [InlineData("Lightning Bolt", "{R}", true)]
    public async Task ItKeepsTheReturnForACreatureItsShieldCounterSaves(string removal, string mana, bool desktop)
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = Ready(game, alice, "Grizzly Bears");
        CountersService.Add(bears, CounterType.Shield, 1);
        game.Place(alice, "Swamp");
        var held = game.Place(alice, "Feign Death", ZoneType.Hand);
        SeatBot(game, alice, desktop);
        game.AddMana(bob, mana);

        Assert.True(await game.CastAsync(bob, game.Place(bob, removal, ZoneType.Hand), bears));
        await game.ResolveAsync();

        Assert.Equal((ZoneType.Hand, ZoneType.Battlefield), (held.Zone, bears.Zone));
        Assert.Equal(0, bears.Counters.Count(CounterType.Shield));
    }
}
