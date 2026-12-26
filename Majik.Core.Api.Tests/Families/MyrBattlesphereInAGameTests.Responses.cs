using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class MyrBattlesphereInAGameTests
{
    /// <summary>A Battlesphere blinked in response is a new object (CR 400.7): it is a Myr its controller may tap, it gets
    /// no bonus, and the damage is dealt by the one that attacked, as it last existed (CR 608.2h).</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ABlinkedBattlesphereMayPayButGetsNoBonus(int seats)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, Name);
        ((Permanent)game.Place(game.Alice, "Basilisk Collar")).AttachTo(source);
        var blink = game.Place(game.Alice, "Cloudshift", ZoneType.Hand);
        var foe = game.Players[^1];
        var hits = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(game.Alice, "W");
            game.Script(game.Alice).QueueTargets([source]);
            return new PriorityAction.CastSpell(blink, []);
        });
        var offered = 0;
        game.Script(game.Alice).QueueChoice(options =>
        {
            offered = options.Count;
            return [source, options.First(option => option != (object)source)];
        });
        var power = -1;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            power = source.GetEffectivePower();
            return PriorityAction.Pass;
        });

        await Attack(game, source, foe);

        Assert.Equal(5, offered);
        Assert.True(source.IsTapped);
        Assert.Equal(4, power);
        var hit = Assert.Single(hits);
        Assert.Equal((DamageType.Ability, 2), (hit.DamageType, hit.Amount));
        Assert.Same(foe, hit.TargetPlayer);
        Assert.Equal((18, 22), (foe.LifeTotal, game.Alice.LifeTotal));
    }

    /// <summary>Taken in response, it left combat (CR 506.4) and is attacking nobody. The ability's controller still taps
    /// their own Myr (CR 109.5, 603.3a) and the bonus goes to the creature.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStolenBattlesphereGetsTheBonusFromTheFirstControllersMyr(int seats)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, Name);
        var mine = (Permanent)game.Place(game.Alice, "Gold Myr");
        var theirs = (Permanent)game.Place(game.Bob, "Silver Myr");
        var hits = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            source.ChangeController(game.Bob);
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueueChoice(options => [Assert.Single(options)]);
        var power = -1;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            power = source.GetEffectivePower();
            return PriorityAction.Pass;
        });

        await Attack(game, source, game.Players[^1]);

        Assert.Equal((true, false), (mine.IsTapped, theirs.IsTapped));
        Assert.Equal(5, power);
        Assert.Empty(hits);
    }

    /// <summary>Two of them attack: the second trigger offers only what the first left untapped, and each counts its own X
    /// (CR 107.3i, 608.2h).</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASecondTriggerIsPaidFromWhatTheFirstLeft(int seats)
    {
        using var game = Table(seats);
        var one = (Permanent)game.Place(game.Alice, Name);
        var two = (Permanent)game.Place(game.Alice, Name);
        var myr = new[] { "Gold Myr", "Silver Myr", "Iron Myr" }.Select(name => (Permanent)game.Place(game.Alice, name)).ToArray();
        var foe = game.Players[^1];
        var hits = game.Record<DamageDealtEvent>();
        var combat = game.Record<CombatDamageDealtEvent>();
        game.Script(game.Alice).QueueChoice(options => { Assert.Equal(3, options.Count); return [myr[0], myr[1]]; });
        game.Script(game.Alice).QueueChoice(options => { Assert.Same(myr[2], Assert.Single(options)); return [myr[2]]; });
        game.SetTurn(game.Alice, turn: 5);
        one.ClearSummoningSickness();
        two.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(one, foe), new(two, foe)]));

        await game.PlayOnAsync(game.Alice, 5, 5);

        Assert.All(myr, paid => Assert.True(paid.IsTapped));
        Assert.Equal([1, 2], hits.Where(hit => hit.DamageType == DamageType.Ability).Select(hit => hit.Amount).Order());
        Assert.Equal([5, 6], combat.Select(hit => hit.Amount).Order());
        Assert.Equal(20 - 3 - 11, foe.LifeTotal);
    }

    /// <summary>With no attack left the ability can neither damage nor help in combat: the bot taps nothing for it. The same
    /// Myr are tapped while the creature is attacking.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task TheBotTapsNothingForAnAttackThatIsOver(int seats, bool removed)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, Name);
        var myr = new[] { "Gold Myr", "Silver Myr" }.Select(name => (Permanent)game.Place(game.Alice, name)).ToArray();
        var foe = game.Players[^1];
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers, turn: 5);
        source.ClearSummoningSickness();
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Alice, (source, foe));
        game.SetAgent(game.Alice, new Majik.Bot.BotPlayerAgent(game.Alice, new Majik.Bot.BotConfig("Burn", Strategy: "heuristic")));
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        if (removed) source.RemoveFromCombat();

        await game.ResolveAsync();

        Assert.All(myr, creature => Assert.Equal(!removed, creature.IsTapped));
        Assert.Equal(removed ? 20 : 18, foe.LifeTotal);
    }

    /// <summary>Only the instruction that pays for it knows the chosen X, so no other frame can bind the cost and lose it
    /// (an activation announces its X, CR 107.3a).</summary>
    [Fact]
    public void AChosenXTapIsNoOtherFramesCost()
    {
        using var game = Table(2);
        var source = game.Place(game.Alice, Name);

        Assert.Throws<NotSupportedException>(() => CostDef.TapPermanents.ChosenX("Myr").Bind(new CostContext(source, game.Alice)));
    }
}
