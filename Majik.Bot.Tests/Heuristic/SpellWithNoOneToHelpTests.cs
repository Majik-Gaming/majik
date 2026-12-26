using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

public sealed class SpellWithNoOneToHelpTests
{
    private static TestGame Table(string land, bool threeSeats = false)
    {
        var library = Enumerable.Repeat("Wastes", 10).ToArray();
        var game = new TestGame(new(Deck: library), new(Deck: library, Life: 200),
            threeSeats ? new(Deck: library, Life: 200) : null);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, land);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Midrange", 1));
        return game;
    }

    private static ICard InHand(TestGame game, string name) => game.Place(game.Alice, name, ZoneType.Hand);

    [Theory]
    [InlineData("Giant Growth", "Forest")]
    [InlineData("Awaken the Bear", "Forest")]
    [InlineData("Mighty Leap", "Plains")]
    [InlineData("Glorious Charge", "Plains")]
    [InlineData("Righteous Charge", "Plains")]
    [InlineData("Mutagenic Growth", "Forest")]
    public async Task ABoostStaysInHandWithOnlyOpponentsThenHelpsABorrowedCreature(string name, string land)
    {
        using var game = Table(land, threeSeats: true);
        var borrowed = (Creature)game.Place(game.Bob, "Hill Giant");
        var opposing = (Creature)game.Place(game.Carol, "Hill Giant");
        var spell = InHand(game, name);

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);
        spell.Zone.Should().Be(ZoneType.Hand);

        // A boost waits for combat: the borrowed creature attacks a table with no untapped blocker.
        borrowed.ChangeController(game.Alice);
        borrowed.ClearSummoningSickness();
        opposing.Tap();
        var largest = 3;
        var opposingLargest = 3;
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ =>
        {
            largest = Math.Max(largest, borrowed.Power);
            opposingLargest = Math.Max(opposingLargest, opposing.Power);
        });
        await game.PlayOnAsync(game.Alice, turn: 4, lastTurn: 4);

        spell.Zone.Should().Be(ZoneType.Graveyard);
        largest.Should().BeGreaterThan(3);
        opposingLargest.Should().Be(3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProtectionIsCheckedForEachSpellInTheSameDecision(bool redFirst)
    {
        using var game = Table("Forest");
        game.Place(game.Alice, "Mountain");
        var ours = (Creature)game.Place(game.Alice, "Mirran Crusader");
        ours.ClearSummoningSickness();
        var theirs = (Creature)game.Place(game.Bob, "Hill Giant");
        theirs.Tap();
        var first = InHand(game, redFirst ? "Rush of Adrenaline" : "Giant Growth");
        var second = InHand(game, redFirst ? "Giant Growth" : "Rush of Adrenaline");
        var bear = InHand(game, "Awaken the Bear");
        var largest = 2;
        var opposingLargest = 3;
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ =>
        {
            largest = Math.Max(largest, ours.Power);
            opposingLargest = Math.Max(opposingLargest, theirs.Power);
        });

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        (redFirst ? first : second).Zone.Should().Be(ZoneType.Graveyard);
        (redFirst ? second : first).Zone.Should().Be(ZoneType.Hand);
        bear.Zone.Should().Be(ZoneType.Hand);
        largest.Should().Be(4);
        opposingLargest.Should().Be(3);
    }

    /// <summary>A defined destroy spell (#6427) harms what it targets: with only the bot's own permanents to take, it
    /// stays in hand.</summary>
    [Theory]
    [InlineData("Bilbo's Deadly Slice", "Swamp", "Hill Giant")]
    [InlineData("Desert Twister", "Forest", "Hill Giant")]
    [InlineData("Ice Storm", "Forest", "Island")]
    [InlineData("Lava Flow", "Mountain", "Island")]
    [InlineData("Sinkhole", "Swamp", "Island")]
    [InlineData("Verdigris", "Forest", "Lotus Petal")]
    [InlineData("Winter's Grasp", "Forest", "Island")]
    public async Task ADestroySpellWaitsForAPermanentOfTheOtherSide(string name, string land, string target)
    {
        using var game = Table(land);
        game.Place(game.Alice, land);
        game.Place(game.Alice, land);
        // A land spell has the bot's own lands to target already.
        var own = game.Place(game.Alice, target);
        var spell = InHand(game, name);

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);
        spell.Zone.Should().Be(ZoneType.Hand);

        var theirs = game.Place(game.Bob, target);
        await game.PlayOnAsync(game.Alice, turn: 4, lastTurn: 4);

        spell.Zone.Should().Be(ZoneType.Graveyard);
        theirs.Zone.Should().Be(ZoneType.Graveyard);
        own.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>Returning a threatened permanent saves it (CR 400.7, 608.2b): a bounce is not judged.</summary>
    [Fact]
    public async Task ABounceCanSaveTheBotsCreature()
    {
        using var game = Table("Island");
        var creature = game.Place(game.Alice, "Grizzly Bears");
        InHand(game, "Unsummon");
        for (var i = 0; i < 3; i++) game.Place(game.Bob, "Swamp");
        var removal = game.Place(game.Bob, "Murder", ZoneType.Hand);

        (await game.CastAsync(game.Bob, removal, creature)).Should().BeTrue();
        await game.ResolveAsync();

        creature.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>With only the bot's own permanents to take and nothing to save them from, a bounce, a tap, a shield for
    /// the other side's creature or a fog outside an attack waits.</summary>
    [Theory]
    [InlineData("Unsummon", "Island", "Hill Giant", false)]
    [InlineData("Repulse", "Island", "Hill Giant", false)]
    [InlineData("Boomerang", "Island", null, false)]
    [InlineData("Rescue", "Island", "Hill Giant", false)]
    [InlineData("Downpour", "Island", "Hill Giant", false)]
    [InlineData("Death Ward", "Plains", null, true)]
    [InlineData("Wrap in Vigor", "Forest", "Hill Giant", false)]
    [InlineData("Fog", "Forest", "Hill Giant", true)]
    public async Task ASpellWaitsForItsMoment(string name, string land, string? own, bool opposing)
    {
        using var game = Table(land);
        if (own is not null) game.Place(game.Alice, own);
        if (opposing) game.Place(game.Bob, "Grizzly Bears");
        var spell = InHand(game, name);

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        spell.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task ATapTakesTheOpposingCreature()
    {
        using var game = Table("Island");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var spell = InHand(game, "Downpour");
        var tapped = false;
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ => tapped |= theirs.IsTapped);

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        spell.Zone.Should().Be(ZoneType.Graveyard);
        tapped.Should().BeTrue();
    }

    [Theory]
    [InlineData("Death Ward", "Plains")]
    [InlineData("Wrap in Vigor", "Forest")]
    public async Task AShieldSavesTheBotsCreature(string name, string land)
    {
        using var game = Table(land);
        var creature = game.Place(game.Alice, "Grizzly Bears");
        var spell = InHand(game, name);
        for (var i = 0; i < 3; i++) game.Place(game.Bob, "Swamp");
        var removal = game.Place(game.Bob, "Murder", ZoneType.Hand);

        (await game.CastAsync(game.Bob, removal, creature)).Should().BeTrue();
        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Graveyard);
        creature.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task AFogStopsAnOpposingAttack()
    {
        using var game = Table("Forest");
        var attacker = (Creature)game.Place(game.Bob, "Hill Giant");
        var spell = InHand(game, "Fog");
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Alice)]));

        await game.PlayOnAsync(game.Bob, turn: 2, lastTurn: 2);

        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(20);
    }

    /// <summary>X cards drawn are never more than the library holds (CR 704.5b).</summary>
    [Theory]
    [InlineData("Braingeyser")]
    [InlineData("Stroke of Genius")]
    public async Task AnXDrawDoesNotDeckTheBot(string name)
    {
        using var game = Table("Island");
        for (var i = 0; i < 16; i++) game.Place(game.Alice, "Island");
        var spell = InHand(game, name);

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.HasLost.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAttackersPumpNeedsAnAttackerOnTheBotsSide(bool botAttacks)
    {
        using var game = Table("Mountain");
        var pump = InHand(game, "Trumpet Blast");
        var attacker = (Creature)game.Place(botAttacks ? game.Alice : game.Bob, "Raging Goblin");
        // A creature of the bot's that is not attacking is not in the group (CR 508.1k).
        if (!botAttacks) ((Permanent)game.Place(game.Alice, "Grizzly Bears")).Tap();
        if (!botAttacks)
            game.Script(game.Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Alice)]));

        await game.PlayOnAsync(botAttacks ? game.Alice : game.Bob, turn: 2, lastTurn: 2);

        pump.Zone.Should().Be(botAttacks ? ZoneType.Graveyard : ZoneType.Hand);
        (botAttacks ? game.Bob.LifeTotal : game.Alice.LifeTotal).Should().Be(botAttacks ? 197 : 19);
    }

    /// <summary>Which spells a cast trigger wants is code the bot can't ask ahead of the cast, so any
    /// listener of its own leaves an empty boost eligible, as before #6454.</summary>
    [Theory]
    [InlineData("Shrine of Burning Rage")]
    [InlineData(null)]
    public async Task AnEmptyBoostStaysInHandUnlessACastTriggerMightPayOff(string? payoff)
    {
        using var game = Table("Plains");
        var spell = InHand(game, "Glorious Charge");
        if (payoff is not null) game.Place(game.Alice, payoff);

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        spell.Zone.Should().Be(payoff is null ? ZoneType.Hand : ZoneType.Graveyard);
    }

    [Theory]
    [InlineData("Glorious Charge", false, true)]
    [InlineData("Glorious Charge", true, false)]
    [InlineData("Giant Growth", false, true)]
    [InlineData("Giant Growth", true, true)]
    public void AnEmblemsCastTriggerCanJustifyAnEmptyBoostButNotARequiredOpposingTarget(
        string name, bool emblem, bool held)
    {
        using var game = Table("Plains");
        game.Place(game.Bob, "Hill Giant");
        var spell = InHand(game, name);
        if (emblem)
        {
            var trigger = new TriggeredAbility(game.Place(game.Alice, "Wastes"), game.Alice, Triggers.OnSpellCast(),
                effects: [new Effect("emblem", () => { })]);
            game.Alice.AddEmblem(new Emblem(game.Alice, "test emblem", [trigger]));
        }

        EmptySpellRule.DoesNothing(game.Context(game.Alice), game.Alice, spell, free: false).Should().Be(held);
    }

    [Fact]
    public async Task TheBotCastsAStormSpellAndResolvesItsCopy()
    {
        using var game = Table("Mountain");
        game.Place(game.Bob, "Mountain");
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.Script(game.Bob).QueueTargets([game.Alice]);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.Upkeep, _ => new PriorityAction.CastSpell(bolt, []));
        var spell = InHand(game, "Empty the Warrens");

        await game.RunTurnAsync(game.Alice);

        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(17);
        game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Count(c => c.IsToken).Should().Be(4);
    }

    [Theory]
    [InlineData("Ancestors' Aid", "Mountain")]
    [InlineData("Wildsize", "Forest")]
    public async Task ASpellWithAnotherUsefulInstructionIsStillCast(string name, string land)
    {
        using var game = Table(land);
        game.Place(game.Bob, "Hill Giant");
        var spell = InHand(game, name);

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>An effect with an instruction the bot can't read, or with a cast trigger of its own
    /// (cascade, CR 702.85a), is not known to be useless.</summary>
    [Theory]
    [InlineData("Berserk", "Hill Giant")]
    [InlineData("Distortion Strike", "Hill Giant")]
    [InlineData("Violent Outburst", null)]
    // Bound with part of its text dropped, so what was bound is not all it does.
    [InlineData("Might of Old Krosa", "Hill Giant")]
    public void ASpellNotKnownToBeUselessRemainsEligible(string name, string? opposing)
    {
        using var game = Table("Forest");
        if (opposing is not null) game.Place(game.Bob, opposing);
        var spell = InHand(game, name);

        EmptySpellRule.DoesNothing(game.Context(game.Alice), game.Alice, spell, free: false).Should().BeFalse();
    }
}
