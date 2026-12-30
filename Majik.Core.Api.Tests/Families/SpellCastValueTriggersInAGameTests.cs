using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "Whenever [a player] casts a spell ..." with a mana value or a color to meet (CR 202.3, 601.2i, 603.2), and the counter,
/// damage, life and draw that follow. The mana value and the number of counters are asked as the spell is cast.
/// </summary>
[OwnCardRows("the rows name the spells cast at one card and show which of them its trigger answers")]
public sealed class SpellCastValueTriggersInAGameTests
{
    private const string Chalice = "Chalice of the Void";
    private const string Eidolon = "Eidolon of the Great Revel";
    private const string Beanstalk = "Up the Beanstalk";
    private const string Firewalker = "Kor Firewalker";
    private const string Bishop = "Bygone Bishop";
    private const string Bauble = "Vexing Bauble";

    private static Permanent ChaliceAt(TestGame game, Player owner, int counters)
    {
        var chalice = (Permanent)game.Place(owner, Chalice);
        if (counters > 0) chalice.Counters.Add(CounterType.Charge, counters);
        return chalice;
    }

    private static Card InHand(TestGame game, Player owner, string name, string mana)
    {
        game.AddMana(owner, mana);
        return game.Place(owner, name, ZoneType.Hand);
    }

    // CR 120.7: the damage is the Eidolon's own, so what belongs to its source counts for it.
    [Fact]
    public async Task Eidolon_DealsTheDamageItself_SoItsLifelinkGainsLife()
    {
        using var game = new TestGame();
        var eidolon = (Permanent)game.Place(game.Alice, Eidolon);
        var collar = game.Place(game.Alice, "Basilisk Collar");
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, collar.Abilities.OfType<IActivatedAbility>().Single(), eidolon))
            .Should().BeTrue();
        await game.ResolveAsync();
        var bolt = InHand(game, game.Bob, "Lightning Bolt", "R");
        game.SetTurn(game.Bob);

        (await game.CastAsync(game.Bob, bolt, game.Alice)).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(18, "the Eidolon deals 2 damage to the caster");
        game.Alice.LifeTotal.Should().Be(19, "lifelink gains 2 for that damage (CR 702.15b), then the Bolt takes 3");
    }

    [Theory]
    [InlineData("Lightning Strike", "1R", 18)]  // mana value 2
    [InlineData("Lava Axe", "4R", 20)]          // mana value 5
    [InlineData("Searing Spear", "1R", 18)]     // mana value 2
    public async Task Eidolon_PunishesAManaValueOfThreeOrLess(string spell, string mana, int casterLife)
    {
        using var game = new TestGame();
        game.Place(game.Alice, Eidolon);
        var card = InHand(game, game.Bob, spell, mana);
        game.SetTurn(game.Bob);

        (await game.CastAsync(game.Bob, card, game.Alice)).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(casterLife);
    }

    // CR 202.3e: on the stack X counts as announced.
    [Theory]
    [InlineData(2, 18)]
    [InlineData(3, 20)]
    public async Task Eidolon_CountsTheAnnouncedX(int x, int casterLife)
    {
        using var game = new TestGame();
        game.Place(game.Alice, Eidolon);
        var blaze = InHand(game, game.Bob, "Blaze", x + "R");
        game.Script(game.Bob).QueueX(x);
        game.SetTurn(game.Bob);

        (await game.CastAsync(game.Bob, blaze, game.Alice)).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(casterLife);
    }

    // CR 603.2: the number of counters is compared as the spell is cast. Removing one afterwards changes nothing.
    [Fact]
    public async Task Chalice_CountersAlthoughItsCounterLeavesWhileTheAbilityWaits()
    {
        using var game = new TestGame();
        var chalice = ChaliceAt(game, game.Alice, 1);
        var bolt = InHand(game, game.Bob, "Lightning Bolt", "R");
        game.SetTurn(game.Bob);

        (await game.CastAsync(game.Bob, bolt, game.Alice)).Should().BeTrue();
        chalice.Counters.Remove(CounterType.Charge, 1);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20);
        bolt.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task Chalice_DoesNotTriggerForACounterAddedAfterTheCast()
    {
        using var game = new TestGame();
        var chalice = ChaliceAt(game, game.Alice, 0);
        var bolt = InHand(game, game.Bob, "Lightning Bolt", "R");
        game.SetTurn(game.Bob);

        (await game.CastAsync(game.Bob, bolt, game.Alice)).Should().BeTrue();
        chalice.Counters.Add(CounterType.Charge, 1);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(17);
    }

    [Theory]
    [InlineData(2, 3, false)]
    [InlineData(2, 2, true)]
    public async Task Chalice_CountsTheAnnouncedX(int x, int counters, bool resolves)
    {
        using var game = new TestGame();
        ChaliceAt(game, game.Alice, counters);
        var blaze = InHand(game, game.Bob, "Blaze", x + "R");
        game.Script(game.Bob).QueueX(x);
        game.SetTurn(game.Bob);

        (await game.CastAsync(game.Bob, blaze, game.Alice)).Should().BeTrue();
        await game.ResolveAsync();

        // Blaze for 2 has mana value 3: three counters counter it, two do not.
        game.Alice.LifeTotal.Should().Be(resolves ? 18 : 20);
    }

    // CR 707.10: a copy is not cast.
    [Fact]
    public async Task Chalice_LeavesACopyAlone()
    {
        using var game = new TestGame();
        ChaliceAt(game, game.Alice, 1);
        var bolt = InHand(game, game.Bob, "Lightning Bolt", "R");
        var copy = InHand(game, game.Bob, "Reverberate", "RR");
        game.SetTurn(game.Bob);

        (await game.CastAsync(game.Bob, bolt, game.Alice)).Should().BeTrue();
        var original = game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single();
        (await game.CastAsync(game.Bob, copy, original)).Should().BeTrue();
        game.Script(game.Bob).QueueTargets([game.Alice]); // the copy's new targets (CR 707.10c)
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(17, "the copy resolves and the Bolt itself is countered");
    }

    // CR 101.2: an ability that would counter a spell that can't be countered does nothing to it.
    [Fact]
    public async Task Chalice_LeavesASpellThatCannotBeCountered()
    {
        using var game = new TestGame();
        ChaliceAt(game, game.Alice, 2);
        var bear = game.Place(game.Alice, "Grizzly Bears");
        var decay = InHand(game, game.Bob, "Abrupt Decay", "BG");
        game.SetTurn(game.Bob);

        (await game.CastAsync(game.Bob, decay, bear)).Should().BeTrue();
        await game.ResolveAsync();

        bear.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 608.2h, 400.7: a spell that has left the stack is not countered, wherever its card is by then.
    [Fact]
    public async Task Chalice_DoesNothingToASpellThatHasLeftTheStack()
    {
        using var game = new TestGame();
        ChaliceAt(game, game.Alice, 1);
        var bolt = InHand(game, game.Bob, "Lightning Bolt", "R");
        var bounce = InHand(game, game.Bob, "Unsubstantiate", "1U");
        game.SetTurn(game.Bob);

        (await game.CastAsync(game.Bob, bolt, game.Alice)).Should().BeTrue();
        var spell = game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single();
        (await game.CastAsync(game.Bob, bounce, spell)).Should().BeTrue();
        await game.ResolveAsync();

        bolt.Zone.Should().Be(ZoneType.Hand);
        game.Alice.LifeTotal.Should().Be(20);
    }

    // CR 603.2, 603.6a, 202.3: the entry and each cast of yours with mana value 5 or more draw, with no limit for the turn.
    [Fact]
    public async Task Beanstalk_DrawsAsItEntersAndForEachBigSpellOfItsController()
    {
        using var game = new TestGame(
            alice: new(Deck: ["Wastes", "Wastes", "Wastes", "Wastes"]), bob: new(Deck: ["Wastes", "Wastes"]));
        var stalk = InHand(game, game.Alice, Beanstalk, "1G");
        (await game.CastAsync(game.Alice, stalk)).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.Zones.Library.GetCards().Count().Should().Be(3, "it drew as it entered");

        foreach (var (name, mana) in new[] { ("Lava Axe", "4R"), ("Lava Axe", "4R"), ("Lightning Strike", "1R") })
        {
            var spell = InHand(game, game.Alice, name, mana);
            (await game.CastAsync(game.Alice, spell, game.Bob)).Should().BeTrue();
            await game.ResolveAsync();
        }

        game.Alice.Zones.Library.GetCards().Count().Should().Be(1, "two spells of mana value 5 drew; one of 2 did not");

        var theirs = InHand(game, game.Bob, "Lava Axe", "4R");
        game.SetTurn(game.Bob);
        (await game.CastAsync(game.Bob, theirs, game.Alice)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Library.GetCards().Count().Should().Be(1, "an opponent's spell draws nothing");
    }

    [Theory]
    [InlineData(3, 1)]
    [InlineData(4, 0)]
    [InlineData(6, 0)]
    public async Task Beanstalk_CountsTheAnnouncedX(int x, int left)
    {
        using var game = new TestGame(alice: new(Deck: ["Wastes"]));
        game.Place(game.Alice, Beanstalk);
        var blaze = InHand(game, game.Alice, "Blaze", x + "R");
        game.Script(game.Alice).QueueX(x);

        (await game.CastAsync(game.Alice, blaze, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Library.GetCards().Count().Should().Be(left);
    }

    // CR 105.2, 603.5: any red spell of any player, of several colors too; the life is offered and may be refused.
    [Theory]
    [InlineData("Bob", "Lightning Helix", "RW", true, 21)]
    [InlineData("Bob", "Lightning Helix", "RW", false, 20)]
    [InlineData("Bob", "Shock", "R", true, 21)]
    [InlineData("Alice", "Shock", "R", true, 21)]
    public async Task Firewalker_OffersOneLifeForARedSpell(string caster, string spell, string mana, bool gains, int life)
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, Firewalker);
        var player = caster == "Alice" ? game.Alice : game.Bob;
        var card = InHand(game, player, spell, mana);
        game.Script(game.Alice).QueueYesNo(gains);
        game.SetTurn(player);

        (await game.CastAsync(player, card, game.Carol)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(life);
    }

    [Fact]
    public async Task Firewalker_IgnoresASpellThatIsNotRed()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Firewalker);
        var elf = InHand(game, game.Alice, "Llanowar Elves", "G");

        (await game.CastAsync(game.Alice, elf)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20);
    }

    // CR 109.5, 111.10, 202.3: your creature spell of mana value 3 or less makes a Clue; nothing else does.
    [Theory]
    [InlineData("Alice", "Grizzly Bears", "1G", 1)]
    [InlineData("Alice", "Centaur Courser", "2G", 1)]
    [InlineData("Alice", "Hill Giant", "3R", 0)]
    [InlineData("Alice", "Llanowar Elves", "G", 1)]
    [InlineData("Bob", "Grizzly Bears", "1G", 0)]
    public async Task Bishop_InvestigatesForYourSmallCreatureSpell(string caster, string name, string mana, int clues)
    {
        using var game = new TestGame();
        game.Place(game.Alice, Bishop);
        var player = caster == "Alice" ? game.Alice : game.Bob;
        var creature = InHand(game, player, name, mana);
        game.SetTurn(player);

        (await game.CastAsync(player, creature)).Should().BeTrue();
        await game.ResolveAsync();

        Clues(game.Alice).Should().Be(clues);
    }

    [Fact]
    public async Task Bishop_IgnoresASpellThatIsNoCreature()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Bishop);
        var shock = InHand(game, game.Alice, "Shock", "R");

        (await game.CastAsync(game.Alice, shock, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        Clues(game.Alice).Should().Be(0);
    }

    // CR 202.3e: Walking Ballista for X = 2 has mana value 4 on the stack.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public async Task Bishop_CountsTheAnnouncedX(int x, int clues)
    {
        using var game = new TestGame();
        game.Place(game.Alice, Bishop);
        var ballista = InHand(game, game.Alice, "Walking Ballista", (2 * x).ToString());
        game.Script(game.Alice).QueueX(x);

        (await game.CastAsync(game.Alice, ballista)).Should().BeTrue();
        await game.ResolveAsync();

        Clues(game.Alice).Should().Be(clues);
    }

    // CR 603.4, 701.6a: a spell for which no mana was spent is countered, whoever cast it.
    [Theory]
    [InlineData("Alice", "Memnite", "", true)]
    [InlineData("Bob", "Memnite", "", true)]
    [InlineData("Bob", "Grizzly Bears", "1G", false)]
    public async Task Bauble_CountersASpellForWhichNoManaWasSpent(string caster, string name, string mana, bool countered)
    {
        using var game = new TestGame();
        game.Place(game.Alice, Bauble);
        var player = caster == "Alice" ? game.Alice : game.Bob;
        var creature = InHand(game, player, name, mana);
        game.SetTurn(player);

        (await game.CastAsync(player, creature)).Should().BeTrue();
        await game.ResolveAsync();

        creature.Zone.Should().Be(countered ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    // CR 107.4f: 2 life for the Phyrexian symbol is not mana.
    [Theory]
    [InlineData("G", 4)]
    [InlineData("", 2)]
    public async Task Bauble_CountersASpellPaidWithLifeAlone(string mana, int power)
    {
        using var game = new TestGame();
        game.Place(game.Alice, Bauble);
        var bear = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var growth = InHand(game, game.Bob, "Mutagenic Growth", mana);
        game.SetTurn(game.Bob);

        (await game.CastAsync(game.Bob, growth, bear)).Should().BeTrue();
        await game.ResolveAsync();

        bear.Power.Should().Be(power);
    }

    private static int Clues(Player player) =>
        player.Zones.Battlefield.GetCards().Count(c => c.HasSubtype(CardSubtype.Clue));

    // CR 113.6: the ability works from the battlefield alone.
    [Fact]
    public async Task Firewalker_DoesNothingFromTheGraveyard()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Firewalker, ZoneType.Graveyard);
        var shock = InHand(game, game.Alice, "Shock", "R");

        (await game.CastAsync(game.Alice, shock, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20);
    }
}
