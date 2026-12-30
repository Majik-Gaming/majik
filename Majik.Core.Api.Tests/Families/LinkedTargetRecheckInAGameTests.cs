using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 608.2b, 608.2h: which of two linked targets is still dealt damage after one or both of them changed.</summary>
public sealed class LinkedTargetRecheckInAGameTests
{
    [Theory]
    [InlineData("nothing", 1, 1)]
    [InlineData("the walker changes sides", 1, 0)]
    [InlineData("the creature changes sides", 1, 0)]
    [InlineData("both change sides", 1, 1)]
    [InlineData("the walker gains hexproof", 0, 1)]
    [InlineData("the walker blinks", 0, 1)]
    [InlineData("the walker returns under another player", 0, 1)]
    [InlineData("the walker leaves and the creature changes sides", 0, 0)]
    [InlineData("the walker phases out", 0, 1)]
    [InlineData("the walker phases out and the creature changes sides", 0, 0)]
    [InlineData("the walker phases out and in", 1, 1)]
    [InlineData("the walker phases out and in on another side", 1, 0)]
    public async Task EachLinkedTargetIsJudgedAsTheSpellResolves(string change, int walkerLoss, int creatureDamage)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var walker = (Permanent)await game.EnterAsync(game.Bob, "Karn Liberated");
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var loyalty = walker.GetEffectiveLoyalty();
        await CastAsync(game, walker, wall);

        if (change.StartsWith("the walker phases out", StringComparison.Ordinal))
            using (game.Game.EnterScope()) walker.SetPhasedStatus(new(game.Bob.Id));
        if (change.Contains(" and in", StringComparison.Ordinal))
            using (game.Game.EnterScope()) walker.SetPhasedStatus(null);
        if (change is "the walker changes sides" or "both change sides" || change.EndsWith("on another side", StringComparison.Ordinal))
            Give(game, walker, game.Carol);
        if (change.Contains("creature changes sides", StringComparison.Ordinal) || change == "both change sides")
            Give(game, wall, game.Carol);
        if (change == "the walker gains hexproof") walker.AddAbility(new KeywordAbility("Hexproof", walker, game.Bob));
        if (change.Contains("leaves", StringComparison.Ordinal) || change.Contains("blinks", StringComparison.Ordinal)
            || change.Contains("returns", StringComparison.Ordinal)) game.Leave(walker, ZoneType.Exile);
        if (change == "the walker blinks") await game.EnterAsync(game.Bob, walker);
        if (change == "the walker returns under another player") await game.EnterAsync(game.Carol, walker);
        await game.ResolveAsync();

        if (walker.IsPresentOnBattlefield) Assert.Equal(loyalty - walkerLoss, walker.GetEffectiveLoyalty());
        Assert.Equal(creatureDamage, wall.MarkedDamage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopiedGameKeepsTheControllerOfAWalkerThatIsGone(bool phasesOut)
    {
        using var game = new TestGame(carol: new());
        var walker = (Permanent)await game.EnterAsync(game.Bob, "Karn Liberated");
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        game.Enter(game.Alice, "Mountain");
        await CastAsync(game, walker, wall);
        if (phasesOut) using (game.Game.EnterScope()) walker.SetPhasedStatus(new(game.Bob.Id));
        else game.Leave(walker, ZoneType.Exile);

        var fork = PutCountersCostInAGameTests.Fork(PutCountersCostInAGameTests.Fork(game.Game).Game);
        Assert.True(fork.State.IsComplete);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(3, ((Permanent)fork.State.CardMap[wall.InstanceId]).MarkedDamage);
        Assert.Equal(0, wall.MarkedDamage);
        await game.ResolveAsync();
        Assert.Equal(3, wall.MarkedDamage);
    }

    // An ability judges the same relation on its own way through the recheck (CR 603.3d, 608.2b).
    [Theory]
    [InlineData("nothing", 1, 1)]
    [InlineData("the walker changes sides", 1, 0)]
    [InlineData("the creature changes sides", 1, 0)]
    [InlineData("the walker leaves", 0, 1)]
    public async Task AnAbilitysLinkedTargetIsJudgedAsItResolves(string change, int walkerLoss, int creatureDamage)
    {
        using var game = new TestGame(carol: new());
        var walker = (Permanent)await game.EnterAsync(game.Bob, "Karn Liberated");
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var loyalty = walker.GetEffectiveLoyalty();
        var one = QuantityDef.Of(1);
        var source = CardDefinition.Creature("Fixture Striker", "", 1, 1).WithAbility(new TriggeredAbilityDef(
            new TriggerDef.EntersSelf("this creature"),
            new EffectDef.DealDamageTogether(new(new Affected.Target(0), one), new(new Affected.Target(1), one)),
            Seq.Of(TargetSpec.PlayerOrPlaneswalker(), TargetSpec.Creature().ControlledByPickOf(0)))).Build();
        game.Script(game.Alice).QueueTargets([walker]);
        game.Script(game.Alice).QueueTargets([wall]);
        await game.EnterAsync(game.Alice, (Card)DefinitionBuild.Build(source, game.Alice));
        using (game.Game.EnterScope())
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);

        if (change == "the walker changes sides") Give(game, walker, game.Carol);
        if (change == "the creature changes sides") Give(game, wall, game.Carol);
        if (change == "the walker leaves") game.Leave(walker, ZoneType.Exile);
        await game.ResolveAsync();

        if (walker.IsPresentOnBattlefield) Assert.Equal(loyalty - walkerLoss, walker.GetEffectiveLoyalty());
        Assert.Equal(creatureDamage, wall.MarkedDamage);
    }

    private static async Task CastAsync(TestGame game, params object[] targets)
    {
        var spell = game.Place(game.Alice, "Searing Blaze", ZoneType.Hand);
        game.AddMana(game.Alice, "RR");
        Assert.True(await game.CastAsync(game.Alice, spell, targets));
    }

    private static void Give(TestGame game, Permanent permanent, Player player)
    {
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(permanent, player));
    }
}
