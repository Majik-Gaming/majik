using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>
/// #6454 — the bot keeps a spell that would only help an opponent, only hurt
/// itself, or change nothing, and still casts it when a side it is meant for is
/// there or another instruction is worth the card. Every case is a real game:
/// the bot plays its own turn with four untapped lands.
/// </summary>
public sealed class SpellWithNoOneToHelpTests
{
    private const string Giant = "Hill Giant";
    private const string Bears = "Grizzly Bears";

    private static TestGame Table(string land, int seats = 2)
    {
        var library = Enumerable.Repeat("Wastes", 10).ToArray();
        var game = seats == 2
            ? new TestGame(new(Deck: library), new(Deck: library, Life: 200))
            : new TestGame(new(Deck: library), new(Deck: library, Life: 200), new(Deck: library, Life: 200));
        for (var i = 0; i < 4; i++) game.Place(game.Alice, land);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Midrange", 1));
        return game;
    }

    private static Card InHand(TestGame game, string name) => (Card)game.Place(game.Alice, name, ZoneType.Hand);

    private static Creature Put(TestGame game, Player player, string name) => (Creature)game.Place(player, name);

    private static Task BotTurn(TestGame game) => game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

    private static (int Power, int Toughness) Size(Creature creature) => (creature.Power, creature.Toughness);

    /// <summary>What each creature was at its largest during the turn: an
    /// until-end-of-turn pump is gone once the turn is over (CR 514.2).</summary>
    private static Dictionary<Creature, int> Largest(TestGame game, params Creature[] creatures)
    {
        var largest = creatures.ToDictionary(c => c, c => c.Power);
        game.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.StackObjectResolvedEvent>(_ =>
        {
            foreach (var c in creatures) largest[c] = Math.Max(largest[c], c.Power);
        });
        return largest;
    }

    [Theory]
    [InlineData("Giant Growth", "Forest")]
    [InlineData("Awaken the Bear", "Forest")]
    [InlineData("Mighty Leap", "Plains")]
    [InlineData("Shriek of Dread", "Swamp")]
    public async Task APumpWithOnlyAnOpposingCreature_StaysInHand(string name, string land)
    {
        using var game = Table(land);
        Put(game, game.Bob, Giant);
        var spell = InHand(game, name);

        await BotTurn(game);

        spell.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>CR 601.2c, 702.16b. A shared "target creature" pool still needs
    /// each spell's source. The Crusader can take the red pump and neither green one.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProtectionIsCheckedForEachSpellInTheSameDecision(bool redFirst)
    {
        using var game = Table("Forest");
        game.Place(game.Alice, "Mountain");
        var ours = Put(game, game.Alice, "Mirran Crusader");
        var theirs = Put(game, game.Bob, Giant);
        var largest = Largest(game, ours, theirs);
        var first = InHand(game, redFirst ? "Rush of Adrenaline" : "Giant Growth");
        var second = InHand(game, redFirst ? "Giant Growth" : "Rush of Adrenaline");
        var bear = InHand(game, "Awaken the Bear");

        await BotTurn(game);

        (redFirst ? first : second).Zone.Should().Be(ZoneType.Graveyard);
        (redFirst ? second : first).Zone.Should().Be(ZoneType.Hand);
        bear.Zone.Should().Be(ZoneType.Hand);
        largest[ours].Should().Be(4);
        largest[theirs].Should().Be(3);
    }

    [Theory]
    [InlineData("Glorious Charge", "Plains")]
    [InlineData("Righteous Charge", "Plains")]
    public async Task ATeamPumpWithNoCreature_StaysInHand(string name, string land)
    {
        using var game = Table(land);
        Put(game, game.Bob, Giant);
        var spell = InHand(game, name);

        await BotTurn(game);

        spell.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData("Giant Growth", "Forest")]
    [InlineData("Awaken the Bear", "Forest")]
    [InlineData("Glorious Charge", "Plains")]
    public async Task WithACreatureOfItsOwn_TheBotCastsAndHelpsIt(string name, string land)
    {
        using var game = Table(land);
        var theirs = Put(game, game.Bob, Giant);
        var ours = Put(game, game.Alice, Bears);
        var spell = InHand(game, name);
        var largest = Largest(game, ours, theirs);

        await BotTurn(game);

        spell.Zone.Should().Be(ZoneType.Graveyard);
        largest[ours].Should().BeGreaterThan(2);
        largest[theirs].Should().Be(3);
    }

    /// <summary>CR 108.4, 109.5 — "you control", whoever owns it.</summary>
    [Theory]
    [InlineData("Giant Growth", "Forest")]
    [InlineData("Glorious Charge", "Plains")]
    public async Task ACreatureTheBotControlsButDoesNotOwn_IsItsOwn(string name, string land)
    {
        using var game = Table(land);
        var borrowed = Put(game, game.Bob, Giant);
        borrowed.ChangeController(game.Alice);
        var spell = InHand(game, name);
        var largest = Largest(game, borrowed);

        await BotTurn(game);

        spell.Zone.Should().Be(ZoneType.Graveyard);
        largest[borrowed].Should().BeGreaterThan(3);
    }

    [Theory]
    [InlineData("Giant Growth", "Forest")]
    [InlineData("Glorious Charge", "Plains")]
    public async Task AtAThreeSeatTable_EveryOtherPlayersCreaturesAreOpposing(string name, string land)
    {
        using var game = Table(land, seats: 3);
        Put(game, game.Bob, Giant);
        Put(game, game.Carol, Giant);
        var spell = InHand(game, name);

        await BotTurn(game);

        spell.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData("Murder", "Swamp")]
    [InlineData("Unsummon", "Island")]
    [InlineData("Pacifism", "Plains")]
    public async Task AHarmfulSpellWithOnlyItsOwnCreature_StaysInHand(string name, string land)
    {
        using var game = Table(land);
        Put(game, game.Alice, Bears);
        var spell = InHand(game, name);

        await BotTurn(game);

        spell.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData("Murder", "Swamp")]
    [InlineData("Pacifism", "Plains")]
    public async Task AHarmfulSpellWithAnOpposingCreature_IsCast(string name, string land)
    {
        using var game = Table(land);
        Put(game, game.Alice, Bears);
        Put(game, game.Bob, Giant);
        var spell = InHand(game, name);

        await BotTurn(game);

        spell.Zone.Should().NotBe(ZoneType.Hand);
    }

    [Fact]
    public async Task AHarmfulSpellThatCanAimAtThePlayer_IsStillCast()
    {
        using var game = Table("Mountain");
        var ours = Put(game, game.Alice, Bears);
        var bolt = InHand(game, "Lightning Bolt");

        await BotTurn(game);

        bolt.Zone.Should().Be(ZoneType.Graveyard);
        ours.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task AHelpfulAuraWithOnlyAnOpposingCreature_StaysInHand()
    {
        using var game = Table("Plains");
        Put(game, game.Bob, Giant);
        var aura = InHand(game, "Spirit Mantle");

        await BotTurn(game);

        aura.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task AHelpfulAuraWithItsOwnCreature_IsCastOnIt()
    {
        using var game = Table("Plains");
        var theirs = Put(game, game.Bob, Giant);
        var ours = Put(game, game.Alice, Bears);
        var aura = InHand(game, "Spirit Mantle");

        await BotTurn(game);

        aura.Zone.Should().Be(ZoneType.Battlefield);
        Size(ours).Should().Be((3, 3));
        Size(theirs).Should().Be((3, 3));
    }

    /// <summary>CR 611.2c — a group narrowed by colour or card type has to have a
    /// member of it, not just a creature.</summary>
    [Theory]
    [InlineData("Guardians' Pledge", "Grizzly Bears", "Savannah Lions")]
    [InlineData("Magnetic Flux", "Grizzly Bears", "Ornithopter")]
    public void ATypedTeamPump_IsEmptyWithoutAMemberOfTheGroup(string name, string other, string member)
    {
        using var game = Table("Plains");
        Put(game, game.Alice, other);
        var spell = InHand(game, name);
        var ctx = game.Context(game.Alice);

        EmptySpellRule.DoesNothing(ctx, game.Alice, spell, free: false).Should().BeTrue();

        Put(game, game.Alice, member);
        EmptySpellRule.DoesNothing(ctx, game.Alice, spell, free: false).Should().BeFalse();
    }

    /// <summary>A follow-up ("Untap them") is about the group, not a target.</summary>
    [Theory]
    [InlineData("Rallying Roar")]
    [InlineData("War Flare")]
    public void ATeamPumpWithAFollowUp_IsEmptyWithoutACreature(string name)
    {
        using var game = Table("Plains");
        Put(game, game.Bob, Giant);
        var spell = InHand(game, name);
        var ctx = game.Context(game.Alice);

        EmptySpellRule.DoesNothing(ctx, game.Alice, spell, free: false).Should().BeTrue();

        Put(game, game.Alice, Bears);
        EmptySpellRule.DoesNothing(ctx, game.Alice, spell, free: false).Should().BeFalse();
    }

    /// <summary>CR 508.1 — with nothing to attack with, an attackers' pump has
    /// no one to serve; with an attacker the bot casts it in combat.</summary>
    [Fact]
    public async Task AnAttackersPump_IsCastOnlyWhileSomethingAttacks()
    {
        using var game = Table("Mountain");
        var spell = InHand(game, "Trumpet Blast");

        await BotTurn(game);
        spell.Zone.Should().Be(ZoneType.Hand);

        var ours = Put(game, game.Alice, "Raging Goblin");
        var largest = Largest(game, ours);
        await game.PlayOnAsync(game.Alice, turn: 4, lastTurn: 4);

        spell.Zone.Should().Be(ZoneType.Graveyard);
        largest[ours].Should().Be(3);
    }

    /// <summary>CR 603.2 — an ability that triggers on a cast is a reason to cast
    /// a spell that does nothing else.</summary>
    [Fact]
    public async Task WithAnAbilityThatTriggersOnACast_TheBotStillCasts()
    {
        using var game = Table("Plains");
        game.Place(game.Alice, "Shrine of Burning Rage");
        var spell = InHand(game, "Glorious Charge");

        await BotTurn(game);

        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>It is no reason to destroy the bot's own creature.</summary>
    [Fact]
    public async Task AnAbilityThatTriggersOnACast_DoesNotExcuseDestroyingItsOwnCreature()
    {
        using var game = Table("Swamp");
        var pyromancer = Put(game, game.Alice, "Young Pyromancer");
        var spell = InHand(game, "Murder");

        await BotTurn(game);

        spell.Zone.Should().Be(ZoneType.Hand);
        pyromancer.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>A drawback is a reason to aim at an opposing creature: the card
    /// is not judged.</summary>
    [Fact]
    public void ASpellWithADrawback_IsNotRead()
    {
        using var game = Table("Forest");
        Majik.Bot.Heuristic.SpellShape.Of(InHand(game, "Berserk")).Should().BeNull();
    }

    /// <summary>A second instruction that works whoever is helped: the help to
    /// the opposing creature wears off in this turn's cleanup, before it can
    /// attack (CR 514.2).</summary>
    [Theory]
    [InlineData("Ancestors' Aid", "Mountain")]
    [InlineData("Wildsize", "Forest")]
    public async Task ASpellWithAnotherUsefulInstruction_IsStillCast(string name, string land)
    {
        using var game = Table(land);
        Put(game, game.Bob, Giant);
        var spell = InHand(game, name);

        await BotTurn(game);

        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>On the other player's turn that help would be there for their
    /// attack, so it waits (CR 514.2).</summary>
    [Fact]
    public async Task AHelpThatWouldLastIntoTheirAttack_WaitsForItsOwnTurn()
    {
        using var game = Table("Forest");
        Put(game, game.Bob, Giant);
        var spell = InHand(game, "Wildsize");

        await game.PlayOnAsync(game.Bob, turn: 2, lastTurn: 2);
        spell.Zone.Should().Be(ZoneType.Hand);

        await game.PlayOnAsync(game.Alice, turn: 3, lastTurn: 3);
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }
}
