using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Majik-Gaming/majik#6269 (PR 1 of #6191) — the combat restrictions that depend on a state of the creature or on what its
/// controller controls ("can't attack or block unless C", "can't block unless / if C", "can't be blocked as long as / if C"),
/// in real games. Every question is asked of the offer and of the declaration judge, which must give the same answer.
/// </summary>
[Trait("Category", "Guard")]
public sealed class ConditionalCombatRestrictionInAGameTests
{
    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    /// <summary>CR 508.1a, 508.1c: the offer of attackers and the judge of a declaration, which must agree.</summary>
    internal static bool CanAttack(TestGame game, Permanent creature)
    {
        var attacker = creature.Controller!;
        var effects = game.Services.Effects;
        var eligible = CombatDeclarationRules.EligibleAttackers(attacker, effects);
        var offered = eligible.Contains(creature);
        var defender = game.Players.First(p => !ReferenceEquals(p, attacker));
        var request = new AttackRequest(attacker, eligible, game.Players, effects, game.Services.AttackRestrictions);
        var judged = request.Check(new CombatPlan([new AttackerDeclaration(creature, defender)])) is null;
        Assert.Equal(offered, judged);
        return offered;
    }

    /// <summary>CR 509.1a, 509.1b: the offer of blocks and the judge of a declaration, which must agree.</summary>
    internal static bool CanBlock(TestGame game, Permanent blocker, Permanent attacker)
    {
        var effects = game.Services.Effects;
        var defender = blocker.Controller!;
        var eligible = CombatDeclarationRules.EligibleBlockers(defender, effects);
        var offered = CombatDeclarationRules.LegalBlocks([attacker], eligible, effects)
            .TryGetValue(blocker, out var attackers) && attackers.Contains(attacker);
        var request = new BlockRequest(defender, [attacker], eligible, effects, game.Services.AttackRestrictions);
        var judged = request.Check(new BlockPlan([new BlockerDeclaration(blocker, attacker)])) is null;
        Assert.Equal(offered, judged);
        return offered;
    }

    private static Permanent Attach(TestGame game, Player player, string attachment, Permanent host)
    {
        var attached = Put(game, player, attachment);
        using var scope = game.Game.EnterScope();
        attached.AttachTo(host);
        return attached;
    }

    // CR 508.1c, 509.1b: "can't attack or block unless C", with C false and then true. The enabler is put beside the
    // creature; with an enabler the opponent controls the answer stays false (CR 109.5).
    [Theory]
    [InlineData("Blind-Spot Giant", "Hill Giant")]
    [InlineData("Tiger-Dillo", "Craw Wurm")]
    [InlineData("Rhonas the Indomitable", "Craw Wurm")]
    [InlineData("Training Drone", "Bonesplitter")]
    public void ACreatureThatCannotAttackOrBlockUnlessItsConditionHolds(string name, string enabler)
    {
        using var game = new TestGame();
        var creature = Put(game, game.Alice, name);
        var foe = Put(game, game.Bob, "Grizzly Bears");
        Assert.False(CanAttack(game, creature), "attack with the condition false");
        Assert.False(CanBlock(game, creature, foe), "block with the condition false");
        if (name != "Training Drone")
        {
            Put(game, game.Bob, enabler);
            Assert.False(CanAttack(game, creature), "an opponent's enabler does not count");
        }
        if (name == "Training Drone") Attach(game, game.Alice, enabler, creature);
        else Put(game, game.Alice, enabler);
        Assert.True(CanAttack(game, creature), "attack with the condition true");
        Assert.True(CanBlock(game, creature, foe), "block with the condition true");
    }

    [Theory]
    [InlineData("Vigean Hydropon")]
    [InlineData("Grakk the Pacifist")]
    public void ACreatureThatCannotAttackOrBlockAtAll(string name)
    {
        using var game = new TestGame();
        var creature = Put(game, game.Alice, name);
        creature.Counters.Add(Counters.CounterType.PlusOnePlusOne, 5);
        var foe = Put(game, game.Bob, "Grizzly Bears");
        Assert.False(CanAttack(game, creature));
        Assert.False(CanBlock(game, creature, foe));
    }

    [Theory]
    [InlineData("Felhide Brawler", "Hurloon Minotaur")]
    [InlineData("Howlpack Wolf", "Young Wolf")]
    [InlineData("Marauding Boneslasher", "Walking Corpse")]
    [InlineData("Mindless Null", "Vampire Nighthawk")]
    [InlineData("Olog-hai Crusher", "Raging Goblin")]
    public void ACreatureThatCannotBlockUnlessYouControlTheOther(string name, string enabler)
    {
        using var game = new TestGame();
        var creature = Put(game, game.Bob, name);
        var foe = Put(game, game.Alice, "Grizzly Bears");
        Assert.False(CanBlock(game, creature, foe));
        Put(game, game.Alice, enabler);
        Assert.False(CanBlock(game, creature, foe), "an opponent's enabler does not count");
        Put(game, game.Bob, enabler);
        Assert.True(CanBlock(game, creature, foe));
    }

    [Theory]
    [InlineData("Branded Brawlers")]
    [InlineData("Veteran Brawlers")]
    public void ACreatureThatCannotBlockWhileYouControlAnUntappedLand(string name)
    {
        using var game = new TestGame();
        var creature = Put(game, game.Bob, name);
        var foe = Put(game, game.Alice, "Grizzly Bears");
        Assert.True(CanBlock(game, creature, foe));
        var land = Put(game, game.Bob, "Forest");
        Assert.False(CanBlock(game, creature, foe));
        using (game.Game.EnterScope()) land.Tap();
        Assert.True(CanBlock(game, creature, foe), "a tapped land does not count");
    }

    [Theory]
    [InlineData("Metathran Elite", "Holy Strength")]
    [InlineData("Geordi La Forge, Innovator", "Borg Scout Sphere")]
    [InlineData("Swimmer in Nightmares", "Ashiok, Nightmare Weaver")]
    public void ACreatureThatCannotBeBlockedOnceItsEnablerIsThere(string name, string enabler)
    {
        using var game = new TestGame();
        var creature = Put(game, game.Alice, name);
        var blocker = Put(game, game.Bob, "Craw Wurm");
        Assert.True(CanBlock(game, blocker, creature));
        if (name == "Metathran Elite") Attach(game, game.Alice, enabler, creature);
        else Put(game, game.Alice, enabler);
        Assert.False(CanBlock(game, blocker, creature));
    }

    // CR 506.5: "attacking alone" is a state of the attacker as blockers are declared.
    [Theory]
    [InlineData("Dream Prowler")]
    [InlineData("Yuan-Ti Malison")]
    public void ACreatureThatCannotBeBlockedWhileItAttacksAlone(string name)
    {
        using var game = new TestGame();
        var creature = Put(game, game.Alice, name);
        var other = Put(game, game.Alice, "Grizzly Bears");
        var blocker = Put(game, game.Bob, "Craw Wurm");
        LiveAttack.Declare(game.Alice, game.Bob, creature);
        Assert.False(CanBlock(game, blocker, creature));
        LiveAttack.Declare(game.Alice, game.Bob, other);
        Assert.True(CanBlock(game, blocker, creature), "no longer alone");
    }

    [Fact]
    public void JeskaiInfiltratorCannotBeBlockedWhileYouControlNoOtherCreatures()
    {
        using var game = new TestGame();
        var infiltrator = Put(game, game.Alice, "Jeskai Infiltrator");
        var blocker = Put(game, game.Bob, "Craw Wurm");
        Assert.False(CanBlock(game, blocker, infiltrator));
        var other = Put(game, game.Alice, "Grizzly Bears");
        Assert.True(CanBlock(game, blocker, infiltrator));
        game.Leave(other, Zones.ZoneType.Graveyard);
        Assert.False(CanBlock(game, blocker, infiltrator));
    }

    // CR 613.4: the power after the layers.
    [Fact]
    public void StatureCannotBeBlockedWhileHerPowerIsOneOrLess()
    {
        using var game = new TestGame();
        var stature = Put(game, game.Alice, "Stature, Size Shifter");
        var blocker = Put(game, game.Bob, "Craw Wurm");
        Assert.False(CanBlock(game, blocker, stature));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(stature, 1, 1));
        Assert.True(CanBlock(game, blocker, stature));
    }

    [Fact]
    public void TechnodromeCannotAttackOrBlockUnlessItsPowerIsSixOrGreater()
    {
        using var game = new TestGame();
        var technodrome = Put(game, game.Alice, "Technodrome");
        var foe = Put(game, game.Bob, "Grizzly Bears");
        Assert.False(CanAttack(game, technodrome));
        Assert.False(CanBlock(game, technodrome, foe));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(technodrome, 3, 3));
        Assert.True(CanAttack(game, technodrome));
        Assert.True(CanBlock(game, technodrome, foe));
    }

    [Fact]
    public void SlumberingDragonNeedsFiveCounters()
    {
        using var game = new TestGame();
        var dragon = Put(game, game.Alice, "Slumbering Dragon");
        var foe = Put(game, game.Bob, "Serra Angel");
        dragon.Counters.Add(Counters.CounterType.PlusOnePlusOne, 4);
        Assert.False(CanAttack(game, dragon));
        Assert.False(CanBlock(game, dragon, foe));
        dragon.Counters.Add(Counters.CounterType.PlusOnePlusOne, 1);
        Assert.True(CanAttack(game, dragon));
        Assert.True(CanBlock(game, dragon, foe));
    }
}
