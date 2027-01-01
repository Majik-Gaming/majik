using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>Lent abilities that name opponents, at a table of three (CR 802.2, 603.3d).</summary>
public sealed class QuotedForATurnThreeSeatTests
{
    private static TestGame Table() => new(new(), new(), new());

    [Fact]
    [ThreeSeatProof("Commander Mustard", 3, OpponentWordings.DefendingPlayer)]
    public async Task EachLentAttackTriggerHurtsThePlayerItsCreatureAttacks()
    {
        using var game = Table();
        var mustard = Ready(game, "Commander Mustard");
        var first = Ready(game, "Elite Vanguard");
        var second = Ready(game, "Elite Vanguard");
        game.AddMana(game.Alice, "{2}{R}{W}");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(mustard.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Carol)]));
        await game.PlayOnAsync(game.Alice, 1, 1);

        // 1 from the trigger and 2 in combat, to the player each one attacks.
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Equal(17, game.Carol.LifeTotal);
    }

    [Fact]
    [ThreeSeatProof("Lorehold Apprentice", 1, OpponentWordings.EachOpponent)]
    public async Task TheLentSpiritTapHurtsBothOpponents()
    {
        using var game = Table();
        var apprentice = Ready(game, "Lorehold Apprentice");
        var spirit = Ready(game, "Wandering Ones");
        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.AddMana(game.Alice, "{R}");
        Assert.True(await game.CastAsync(game.Alice, shock, apprentice));
        await game.ResolveAsync();

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(spirit.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        Assert.Equal((20, 19, 19), (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Carol.LifeTotal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ThreeSeatProof("Showstopper", 1, OpponentWordings.AnOpponent)]
    public async Task TheLentDeathTriggerMayTargetEitherOpponentsCreature(bool third)
    {
        using var game = Table();
        var bears = Ready(game, "Grizzly Bears");
        var bobs = (Permanent)game.Place(game.Bob, "Hill Giant");
        var carols = (Permanent)game.Place(game.Carol, "Hill Giant");
        var spell = game.Place(game.Alice, "Showstopper", ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{B}{R}");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        var (aimed, other) = third ? (carols, bobs) : (bobs, carols);
        game.Script(game.Alice).QueueTargets([aimed]);
        game.Leave(bears, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal((2, 0), (aimed.MarkedDamage, other.MarkedDamage));
    }

    // CR 603.3d: "that player" is the one this hit damaged, whoever else has an artifact.
    [Fact]
    public async Task DreadmawsIreDestroysAnArtifactOfThePlayerItHit()
    {
        using var game = Table();
        var bears = Ready(game, "Grizzly Bears");
        var bobs = game.Place(game.Bob, "Sol Ring");
        var carols = game.Place(game.Carol, "Sol Ring");
        var ire = game.Place(game.Alice, "Dreadmaw's Ire", ZoneType.Hand);
        game.Place(game.Alice, "Mountain");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(bears, game.Carol)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ => new PriorityAction.CastSpell(ire, []));
        game.Script(game.Alice).QueueTargets([bears]);
        game.Script(game.Alice).QueueTargets([carols]);

        await game.PlayOnAsync(game.Alice, 1, 1);

        Assert.Equal((20, 16), (game.Bob.LifeTotal, game.Carol.LifeTotal));
        Assert.Equal((ZoneType.Battlefield, ZoneType.Graveyard), (bobs.Zone, carols.Zone));
        Assert.Empty(bears.Abilities.OfType<TriggeredAbility>());
        Assert.False(bears.HasEffectiveKeyword("Trample"));
    }

    private static Permanent Ready(TestGame game, string name)
    {
        var permanent = (Permanent)game.Place(game.Alice, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }
}
