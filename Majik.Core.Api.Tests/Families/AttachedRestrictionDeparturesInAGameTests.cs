using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What happens to a restriction imposed by an Aura when something else changes (#6247): a requirement, a rule about one
/// defender, a second Aura, the middle of combat, the host's characteristics, and a player who leaves.</summary>
public sealed class AttachedRestrictionDeparturesInAGameTests
{
    private static Permanent Put(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name);
        card.ClearSummoningSickness();
        return card;
    }

    private static Permanent Attach(TestGame game, Player player, string name, Permanent host)
    {
        var aura = (Permanent)game.Place(player, name, ZoneType.Hand);
        game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, player, auraEntry: AuraEntry.AttachedTo(host));
        Assert.Same(host, aura.AttachedTo);
        return aura;
    }

    private static AttackRequest Attackers(Player attacker)
    {
        var game = attacker.Game!;
        var effects = game.Services.Effects;
        return new(attacker, CombatDeclarationRules.EligibleAttackers(attacker, game.Players, effects), game.Players,
            effects, game.Services.AttackRestrictions);
    }

    private static CombatPlan Attack(Permanent creature, object defender) => new([new(creature, defender)]);

    // CR 101.2, 508.1c-d: the restriction wins over the requirement for as long as the Aura is there.
    [Fact]
    public void AMustAttackHostStaysHomeUntilTheAuraMoves()
    {
        using var game = new TestGame(carol: new());
        var juggernaut = Put(game, game.Alice, "Juggernaut");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var aura = Attach(game, game.Bob, "Luminous Bonds", juggernaut);

        var stopped = Attackers(game.Alice);
        Assert.Equal([bears], stopped.Eligible);
        Assert.Equal(0, stopped.RequirementsToObey);
        Assert.Null(stopped.Check(CombatPlan.None));
        Assert.Contains("508.1", stopped.Check(Attack(juggernaut, game.Carol)));
        Assert.Empty(stopped.Repair(Attack(juggernaut, game.Carol)).Attackers);

        aura.AttachTo(bears);
        var freed = Attackers(game.Alice);
        Assert.Equal([juggernaut], freed.Eligible);
        Assert.Equal(1, freed.RequirementsToObey);
        Assert.Contains("508.1d", freed.Check(CombatPlan.None));
        Assert.Equal(juggernaut, Assert.Single(freed.Repair(CombatPlan.None).Attackers).Attacker);
    }

    // CR 508.1c, 802.3a, 303.4: the rule about one defender takes the same host selector and follows the same link.
    [Fact]
    public void ARuleAboutOneDefenderFollowsTheHostToo()
    {
        using var game = new TestGame(carol: new());
        var first = Put(game, game.Alice, "Juggernaut");
        var second = Put(game, game.Alice, "Grizzly Bears");
        var aura = game.Place(game.Bob, new Enchantment("Fixture", "{U}", subtypes: [CardSubtype.Aura]));
        RuleEffects.StaticForbidsAttack(Selector.AttachedToMatching(ObjectFilter.Is(CardType.Creature)), AttackedKinds.Any,
                !ObjectFilter.For(PlayerRef.DefendingPlayer, ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Island))))
            .Materialize(new FrameBuildContext(aura, 0, game.Services.Effects));
        game.Place(game.Carol, "Island");
        aura.AttachTo(first);

        var request = Attackers(game.Alice);
        Assert.Equal([game.Carol], request.DefendersFor(first));
        Assert.Equal([game.Bob, game.Carol], request.DefendersFor(second));
        Assert.Contains("508.1c", request.Check(Attack(first, game.Bob)));
        Assert.Equal(game.Carol, Assert.Single(request.Repair(CombatPlan.None).Attackers).DefendingPlayerOrPlaneswalker);

        // "Can't attack or block" on the same creature leaves it no defender at all.
        var bonds = Attach(game, game.Bob, "Luminous Bonds", first);
        Assert.Equal([second], Attackers(game.Alice).Eligible);
        Assert.Equal(0, Attackers(game.Alice).RequirementsToObey);
        ScenarioKit.Leave(game, bonds);

        aura.AttachTo(second);
        request = Attackers(game.Alice);
        Assert.Equal([game.Bob, game.Carol], request.DefendersFor(first));
        Assert.Equal([game.Carol], request.DefendersFor(second));
    }

    // CR 506.4, 508.1c: the restriction is asked as attackers are declared. An Aura that arrives later removes nothing from combat.
    [Fact]
    public async Task AnAuraMovedOntoAnAttackerLeavesItAttacking()
    {
        using var game = new TestGame(new(Deck: ["Forest", "Forest"]), new(Deck: ["Forest", "Forest"]));
        var attacker = Put(game, game.Alice, "Hill Giant");
        var other = Put(game, game.Alice, "Grizzly Bears");
        var aura = Attach(game, game.Bob, "Luminous Bonds", other);
        game.Services.EventBus.Subscribe<CreatureAttacksEvent>(_ => aura.AttachTo(attacker));
        game.Script(game.Alice).QueueAttackers(Attack(attacker, game.Bob));
        await game.RunTurnAsync(game.Alice);
        Assert.Same(attacker, aura.AttachedTo);
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Equal([other], Attackers(game.Alice).Eligible);
    }

    // CR 509.1a-b, 704.5m: blockers are read as the step begins, after the Aura left in the declare attackers step.
    [Theory]
    [InlineData("Luminous Bonds")]
    [InlineData("Invisibility")]
    public async Task AnAuraDestroyedAfterAttackersAreDeclaredNoLongerStopsTheBlock(string name)
    {
        using var game = new TestGame(new(Deck: ["Forest", "Forest"]), new(Deck: ["Forest", "Forest"]));
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        var blocker = Put(game, game.Bob, "Hill Giant");
        var aura = Attach(game, game.Alice, name, name == "Luminous Bonds" ? blocker : attacker);
        Assert.False(BlockLegality.CanBlock(blocker, attacker, out _));
        game.Services.EventBus.Subscribe<CreatureAttacksEvent>(_ => ScenarioKit.Leave(game, aura));
        game.Script(game.Alice).QueueAttackers(Attack(attacker, game.Bob));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, attacker)]));
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, attacker.Zone);
    }

    // CR 509.1b: two exceptions on one creature intersect. Only a Wall that is also white or an artifact passes both.
    [Fact]
    public void TwoExceptionsOnOneHostBothApplyAndAreReadAfterTheLayers()
    {
        using var game = new TestGame();
        var attacker = Put(game, game.Alice, "Hill Giant");
        var whiteWall = Put(game, game.Bob, "Wall of Omens");
        var redWall = Put(game, game.Bob, "Wall of Fire");
        var memnite = Put(game, game.Bob, "Memnite");
        var seeker = Attach(game, game.Alice, "Seeker", attacker);
        Assert.True(BlockLegality.CanBlock(whiteWall, attacker, out _));
        Assert.True(BlockLegality.CanBlock(memnite, attacker, out _));
        Assert.False(BlockLegality.CanBlock(redWall, attacker, out _));

        Attach(game, game.Alice, "Invisibility", attacker);
        Assert.True(BlockLegality.CanBlock(whiteWall, attacker, out _));
        Assert.False(BlockLegality.CanBlock(memnite, attacker, out _));
        Assert.False(BlockLegality.CanBlock(redWall, attacker, out _));

        // CR 613.1e: the blocker's colour now, not its printed one.
        var blue = ColorEffects.BecomesColors(whiteWall, [ManaColor.Blue]);
        game.Services.Effects.Register(blue);
        Assert.False(BlockLegality.CanBlock(whiteWall, attacker, out _));
        ScenarioKit.Leave(game, seeker);
        Assert.True(BlockLegality.CanBlock(whiteWall, attacker, out _));
        Assert.True(BlockLegality.CanBlock(redWall, attacker, out _));
    }

    // CR 303.4c, 702.16c, 704.5m: a host that stops being a creature or gains protection loses the Aura.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AHostTheAuraCanNoLongerEnchantLosesItAndTheRestriction(bool protection)
    {
        using var game = new TestGame();
        var effects = game.Services.Effects;
        var host = Put(game, game.Bob, "Memnite");
        var aura = Attach(game, game.Alice, "Luminous Bonds", host);
        Assert.False(game.CheckStateBasedActions());
        Assert.False(BlockLegality.CanAttack(host, out _));
        effects.Register(protection
            ? AbilityEffects.Gains(host, GrantedAbility.Protection("white"), untilEndOfTurn: false)
            : TypeEffects.NotACreature(host));
        Assert.True(game.CheckStateBasedActions());
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        Assert.Null(aura.AttachedTo);
        Assert.False(effects.HasRestriction(host, CombatRestriction.CannotAttack));
    }

    // CR 303.4a, 601.2c, 702.11b: the Aura spell targets, so an opponent's hexproof creature is no legal target; an Aura
    // put onto the battlefield without being cast does not target and may enchant it (CR 303.4f).
    [Fact]
    [ExpectsContainedFault]
    public async Task HexproofStopsTheCastButNotAnAuraPutOntoTheBattlefield()
    {
        using var game = new TestGame();
        var host = Put(game, game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.Grant(host, "Hexproof"));
        var aura = (Permanent)game.Place(game.Alice, "Pious Interdiction", ZoneType.Hand);
        game.Alice.AddManaToPool(ManaCost.Parse("3W"));
        Assert.False(await game.CastAsync(game.Alice, aura, host));
        Assert.Equal(ZoneType.Hand, aura.Zone);

        game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Alice, auraEntry: AuraEntry.AttachedTo(host));
        await game.ResolveAsync();
        Assert.Same(host, aura.AttachedTo);
        Assert.Equal(22, game.Alice.LifeTotal); // CR 603.6a: it entered, cast or not
        Assert.False(BlockLegality.CanAttack(host, out _));
    }

    // CR 800.4a: the Aura leaves with its owner and the creature may attack and block again.
    [Fact]
    public async Task TheAurasOwnerLeavesTheGame()
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest"]);
        using var game = new TestGame(deck, deck, deck);
        var host = Put(game, game.Alice, "Hill Giant");
        Attach(game, game.Carol, "Luminous Bonds", host);
        Assert.Empty(Attackers(game.Alice).Eligible);
        _ = game.Game.ConcedeWhenNextChecked(game.Carol);
        game.Script(game.Alice).QueueAttackers(Attack(host, game.Bob));
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);
        Assert.True(game.Carol.HasLost);
        Assert.Equal(17, game.Bob.LifeTotal);
    }

    // CR 508.1c, 509.1b, 802.4: at a table of four the Aura is cast through the prompts and reaches its host only.
    [Fact]
    public async Task AtFourSeatsOnlyTheHostIsStopped()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Luminous Bonds"], Battlefield: ["Plains", "Plains", "Plains", "Hill Giant"]),
            new Seat(Battlefield: ["Grizzly Bears"]), new Seat(Battlefield: ["Runeclaw Bear"]), new Seat(Battlefield: ["Memnite"]));
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, "Luminous Bonds");
        var attacker = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Hill Giant");
        Permanent[] creatures = [.. facade.Seats.Skip(1).Select(seat =>
            seat.Zones.Battlefield.GetCards().OfType<Permanent>().Single(card => card.IsEffectivelyCreature()))];
        var host = creatures[1];
        table.PreferTargets.Add(host.InstanceId);
        await table.RunAsync(table.InMain(() => LiveTable.Cast(aura)), maxTurns: 1);
        Assert.Empty(table.Problems);
        Assert.Same(host, aura.AttachedTo);
        foreach (var creature in creatures)
        {
            creature.ClearSummoningSickness();
            Assert.Equal(creature != host, BlockLegality.CanAttack(creature, out _));
            Assert.Equal(creature != host, BlockLegality.CanBlock(creature, attacker, out _));
        }
    }
}
