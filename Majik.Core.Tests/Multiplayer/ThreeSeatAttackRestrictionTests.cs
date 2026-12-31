using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players.Agents;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>
/// CR 508.1c, 508.5, 802.2a — "can't attack unless / if defending player ..." at three seats: one opponent meets the
/// condition and the other does not, and the answer is the attacked player's alone. The enabler is at the third seat, which
/// a read of "the opponent" would miss.
/// </summary>
public class ThreeSeatAttackRestrictionTests
{
    private const OpponentWordings Defending = OpponentWordings.DefendingPlayer;

    [Fact]
    [ThreeSeatProof("Armored Galleon", 1, Defending)]
    [ThreeSeatProof("Deep-Sea Serpent", 1, Defending)]
    [ThreeSeatProof("Ethereal Whiskergill", 2, Defending)]
    [ThreeSeatProof("Hammerhead Shark", 1, Defending)]
    [ThreeSeatProof("Red Cliffs Armada", 1, Defending)]
    [ThreeSeatProof("Sea Monster", 1, Defending)]
    [ThreeSeatProof("Serpent of the Endless Sea", 2, Defending)]
    [ThreeSeatProof("Slipstream Eel", 1, Defending)]
    [ThreeSeatProof("Steam Frigate", 1, Defending)]
    [ThreeSeatProof("Vodalian Serpent", 2, Defending)]
    [ThreeSeatProof("Wu Warship", 1, Defending)]
    [ThreeSeatProof("Zhou Yu, Chief Commander", 1, Defending)]
    public void AnIslandAtTheThirdSeat_LetsTheCreatureAttackThatPlayerOnly()
    {
        foreach (var card in new[]
        {
            "Armored Galleon", "Deep-Sea Serpent", "Ethereal Whiskergill", "Hammerhead Shark", "Red Cliffs Armada",
            "Sea Monster", "Slipstream Eel", "Steam Frigate", "Vodalian Serpent", "Wu Warship", "Zhou Yu, Chief Commander",
        })
            OnlyTheThirdSeat(card, "Island");
    }

    [Fact]
    [ThreeSeatProof("Bog Serpent", 1, Defending)]
    [ThreeSeatProof("Dandân", 1, Defending)]
    [ThreeSeatProof("Gorilla Pack", 1, Defending)]
    [ThreeSeatProof("Island Fish Jasconius", 3, Defending)]
    [ThreeSeatProof("Manta Ray", 1, Defending)]
    [ThreeSeatProof("Pirate Ship", 1, Defending)]
    [ThreeSeatProof("Ronom Serpent", 1, Defending)]
    [ThreeSeatProof("Sea Serpent", 1, Defending)]
    [ThreeSeatProof("Vodalian Knights", 2, Defending)]
    public async Task AThirdSeatsLandPermitsTheAttackWhileYourLandKeepsTheCreature()
    {
        foreach (var (name, land) in new (string, string)[]
        {
            ("Bog Serpent", "Swamp"), ("Dandân", "Island"), ("Gorilla Pack", "Forest"),
            ("Island Fish Jasconius", "Island"), ("Manta Ray", "Island"), ("Pirate Ship", "Island"),
            ("Ronom Serpent", "Snow-Covered Island"), ("Sea Serpent", "Island"), ("Vodalian Knights", "Island"),
        })
        {
            using var game = new TestGame(alice: new(Deck: ["Mountain", "Mountain"]), carol: new());
            Put(game, game.Alice, land);
            Put(game, game.Carol, land);
            var creature = Put(game, game.Alice, name);
            creature.ClearSummoningSickness();
            MayAttack(game, creature, game.Bob).Should().BeFalse();
            game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(creature, game.Carol)]));
            var attacks = game.Record<Majik.Core.Domain.DomainEvents.CreatureAttacksEvent>();
            await game.RunTurnAsync(game.Alice);
            attacks.Should().ContainSingle(attack => attack.Attacker == creature);
            game.Carol.LifeTotal.Should().BeLessThan(20);
            game.Bob.LifeTotal.Should().Be(20);
        }
    }

    [Fact]
    [ThreeSeatProof("Merchant Ship", 1, Defending)]
    public void MerchantShipAttacksTheThirdSeatsIsland()
    {
        using var game = new TestGame(carol: new());
        Put(game, game.Alice, "Island");
        Put(game, game.Carol, "Island");
        var ship = Put(game, game.Alice, "Merchant Ship");
        ship.ClearSummoningSickness();

        MayAttack(game, ship, game.Carol).Should().BeTrue();
        MayAttack(game, ship, game.Bob).Should().BeFalse();
    }

    [Fact]
    [ThreeSeatProof("Chained Throatseeker", 2, Defending)]
    public void APoisonedThirdSeat_IsTheOnlyOneAttacked()
    {
        var game = new TestGame(carol: new());
        var creature = Put(game, game.Alice, "Chained Throatseeker");
        using (game.Game.EnterScope()) game.Carol.AddPoisonCounters(1, byEffect: false);

        MayAttack(game, creature, game.Carol).Should().BeTrue();
        MayAttack(game, creature, game.Bob).Should().BeFalse();
    }

    [Fact]
    [ThreeSeatProof("Vantress Gargoyle", 2, Defending)]
    public void SevenCardsInTheThirdSeatsGraveyard_OpenTheAttackOnThatPlayerOnly()
    {
        using var game = new TestGame(carol: new());
        var creature = Put(game, game.Alice, "Vantress Gargoyle");
        for (var i = 0; i < 7; i++)
        {
            game.Place(game.Alice, "Forest", ZoneType.Graveyard);
            game.Place(game.Carol, "Forest", ZoneType.Graveyard);
            if (i < 6) game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        }

        MayAttack(game, creature, game.Carol).Should().BeTrue();
        MayAttack(game, creature, game.Bob).Should().BeFalse();
    }

    [Fact]
    [ThreeSeatProof("Godhunter Octopus", 1, Defending)]
    [ThreeSeatProof("Lurking Green Dragon", 2, Defending)]
    [ThreeSeatProof("Whimwader", 1, Defending)]
    public void TheThirdSeatsPermanent_LetsTheCreatureAttackThatPlayerOnly()
    {
        OnlyTheThirdSeat("Godhunter Octopus", "Glorious Anthem");
        OnlyTheThirdSeat("Lurking Green Dragon", "Suntail Hawk");
        OnlyTheThirdSeat("Whimwader", "Merfolk of the Pearl Trident");
    }

    [Fact]
    [ThreeSeatProof("Branded Brawlers", 1, Defending)]
    [ThreeSeatProof("Veteran Brawlers", 1, Defending)]
    [ThreeSeatProof("Goblin Mutant", 2, Defending)]
    [ThreeSeatProof("Orgg", 2, Defending)]
    [ThreeSeatProof("Mogg Jailer", 1, Defending)]
    public void TheThirdSeatsUntappedPermanent_StopsTheAttackOnThatPlayerOnly()
    {
        EveryoneButTheThirdSeat("Branded Brawlers", "Island");
        EveryoneButTheThirdSeat("Veteran Brawlers", "Island");
        EveryoneButTheThirdSeat("Goblin Mutant", "Hill Giant");
        EveryoneButTheThirdSeat("Orgg", "Hill Giant");
        EveryoneButTheThirdSeat("Mogg Jailer", "Grizzly Bears");
    }

    [Fact]
    [ThreeSeatProof("Crown-Hunter Hireling", 2, Defending)]
    public async Task TheHirelingCanAttackOnlyTheOpponentWhoTookTheCrown()
    {
        using var game = new TestGame(carol: new(Deck: ["Mountain", "Mountain"]));
        var hireling = (Permanent)await game.EnterAsync(game.Alice, "Crown-Hunter Hireling");
        await game.ResolveAsync();
        game.Game.Monarch.Should().BeSameAs(game.Alice);
        hireling.ClearSummoningSickness();

        // CR 726.2: the other player becomes the monarch by hitting its holder.
        var challenger = Put(game, game.Carol, "Hill Giant");
        challenger.ClearSummoningSickness();
        game.Script(game.Carol).QueueAttackers(new CombatPlan([new AttackerDeclaration(challenger, game.Alice)]));
        await game.RunTurnAsync(game.Carol);
        game.Game.Monarch.Should().BeSameAs(game.Carol);
        MayAttack(game, hireling, game.Carol).Should().BeTrue();
        MayAttack(game, hireling, game.Bob).Should().BeFalse();
    }

    private static void OnlyTheThirdSeat(string card, string enabler)
    {
        var game = new TestGame(carol: new());
        var creature = Put(game, game.Alice, card);
        Put(game, game.Carol, enabler);

        MayAttack(game, creature, game.Carol).Should().BeTrue($"{card} may attack the player with {enabler}");
        MayAttack(game, creature, game.Bob).Should().BeFalse($"{card} may not attack the player without {enabler}");
    }

    private static void EveryoneButTheThirdSeat(string card, string stopper)
    {
        var game = new TestGame(carol: new());
        var creature = Put(game, game.Alice, card);
        Put(game, game.Carol, stopper);

        MayAttack(game, creature, game.Bob).Should().BeTrue($"{card} may attack the player without {stopper}");
        MayAttack(game, creature, game.Carol).Should().BeFalse($"{card} may not attack the player with {stopper}");
    }

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static bool MayAttack(TestGame game, Permanent creature, Player defender)
    {
        var effects = game.Services.Effects;
        var eligible = CombatDeclarationRules.EligibleAttackers(creature.Controller!, game.Players, effects);
        eligible.Should().Contain(creature, "one opponent may be attacked");
        var request = new AttackRequest(creature.Controller!, eligible, game.Players, effects, game.Services.AttackRestrictions);
        return request.Check(new CombatPlan([new AttackerDeclaration(creature, defender)])) is null;
    }
}
