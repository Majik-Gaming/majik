using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The other printed lines of the cards that require a declaration, beside the requirement itself.</summary>
public sealed class DeclarationRequirementCardLinesInAGameTests
{
    [Fact]
    public async Task ArynxNeedsEightPower()
    {
        using var game = Start();
        var arynx = Ready(game, game.Alice, "Lurking Arynx");
        var blocker = Ready(game, game.Bob, "Hill Giant");
        Ready(game, game.Alice, "Hill Giant");
        game.AddMana(game.Alice, "GGGGGG");
        Assert.False(await game.ActivateAsync(game.Alice, Ability(arynx), blocker));
        Ready(game, game.Alice, "Grizzly Bears");
        Assert.True(await game.ActivateAsync(game.Alice, Ability(arynx), blocker));
        await game.ResolveAsync();
        Assert.Equal(1, DeclarationWitness.Blocks(game, blocker, arynx));
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task BasiliskAsksWithEachLand(bool accept)
    {
        using var game = Start();
        var basilisk = Ready(game, game.Alice, "Turntimber Basilisk");
        var blocker = Ready(game, game.Bob, "Craw Wurm");
        game.Script(game.Alice).QueueTargets([blocker]);
        game.Script(game.Alice).QueueYesNo(accept);
        await game.EnterAsync(game.Alice, "Forest");
        await game.ResolveAsync();
        Assert.Equal(accept ? 1 : 0, DeclarationWitness.Blocks(game, blocker, basilisk));
        await game.EnterAsync(game.Bob, "Forest");
        await game.ResolveAsync();
        Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        if (!accept) return;
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(basilisk, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, basilisk)]));
        await game.RunTurnAsync(game.Alice, game.Context(game.Alice).TurnNumber);
        Assert.Equal(ZoneType.Graveyard, blocker.Zone);
    }

    [Fact]
    public async Task DecoyTapsWhatItDamagesThroughTheNextUntapStep()
    {
        using var game = Start();
        var decoy = Ready(game, game.Alice, "Matsu-Tribe Decoy");
        var blocker = Ready(game, game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "GGG");
        Assert.True(await game.ActivateAsync(game.Alice, Ability(decoy), blocker));
        await game.ResolveAsync();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(decoy, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, decoy)]));
        await game.RunTurnAsync(game.Alice, game.Context(game.Alice).TurnNumber);
        Assert.True(blocker.IsTapped);
        Assert.Equal(ZoneType.Battlefield, blocker.Zone);
        await game.RunTurnAsync(game.Bob, 2);
        Assert.True(blocker.IsTapped);
        await game.RunTurnAsync(game.Bob, 4);
        Assert.False(blocker.IsTapped);
    }

    [Fact]
    public async Task SetonsDesireReadsItsControllersGraveyard()
    {
        using var game = Start();
        var host = Ready(game, game.Alice, "Grizzly Bears");
        var first = Ready(game, game.Bob, "Hill Giant");
        var aura = game.Place(game.Alice, "Seton's Desire", ZoneType.Hand);
        game.AddMana(game.Alice, "GGG");
        Assert.True(await game.CastAsync(game.Alice, aura, host));
        await game.ResolveAsync();
        Assert.Equal((4, 4), (host.GetEffectivePower(), host.GetEffectiveToughness()));
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        for (var i = 0; i < 7; i++) game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        Assert.Equal(0, DeclarationWitness.Blocks(game, first, host));
        game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        Assert.Equal(1, DeclarationWitness.Blocks(game, first, host));
        game.Leave(aura, ZoneType.Exile);
        Assert.Equal(0, DeclarationWitness.Blocks(game, first, host));
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task NettlingCurseCostsTheCreaturesController(bool blocks)
    {
        using var game = Start();
        var host = Ready(game, game.Bob, "Hill Giant");
        var mine = Ready(game, game.Alice, "Grizzly Bears");
        var aura = game.Place(game.Alice, "Nettling Curse", ZoneType.Hand);
        game.AddMana(game.Alice, "BBBRR");
        Assert.True(await game.CastAsync(game.Alice, aura, host));
        await game.ResolveAsync();
        var life = game.Bob.LifeTotal;
        if (blocks)
        {
            game.Script(game.Alice).QueueAttackers(new CombatPlan([new(mine, game.Bob)]));
            game.Script(game.Bob).QueueBlockers(new BlockPlan([new(host, mine)]));
            await game.RunTurnAsync(game.Alice, game.Context(game.Alice).TurnNumber);
        }
        else
        {
            game.SetTurn(game.Bob);
            Assert.True(await game.ActivateAsync(game.Alice, Ability(aura)));
            await game.ResolveAsync();
            Assert.Equal(1, DeclarationWitness.Attacks(game, host, game.Alice));
            game.Script(game.Bob).QueueAttackers(new CombatPlan([new(host, game.Alice)]));
            await game.RunTurnAsync(game.Bob, game.Context(game.Bob).TurnNumber);
            Assert.Equal(17, game.Alice.LifeTotal);
        }
        Assert.Equal(life - 3, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task InstigatorDiscardsAndTaps()
    {
        using var game = Start();
        var instigator = Ready(game, game.Alice, "Instigator");
        game.AddMana(game.Alice, "BBB");
        Assert.False(await game.ActivateAsync(game.Alice, Ability(instigator), game.Bob));
        var card = game.Place(game.Alice, "Forest", ZoneType.Hand);
        Assert.True(await game.ActivateAsync(game.Alice, Ability(instigator), game.Bob));
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.True(instigator.IsTapped);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task MonstrousStepGrowsAloneOrCycles(bool cycles)
    {
        using var game = Start();
        var mine = Ready(game, game.Alice, "Grizzly Bears");
        var blocker = Ready(game, game.Bob, "Hill Giant");
        var step = game.Place(game.Alice, "Monstrous Step", ZoneType.Hand);
        game.AddMana(game.Alice, "GGGGG");
        if (cycles)
        {
            var hand = game.Alice.Zones.Hand.GetCards().Count();
            Assert.True(await game.ActivateAsync(game.Alice, Ability(step)));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, step.Zone);
            Assert.Equal(hand, game.Alice.Zones.Hand.GetCards().Count());
            return;
        }
        game.Script(game.Alice).QueueTargets([mine]);
        game.Script(game.Alice).QueueTargets([]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(step, [])));
        await game.ResolveAsync();
        Assert.Equal((9, 9), (mine.GetEffectivePower(), mine.GetEffectiveToughness()));
        Assert.Equal(0, DeclarationWitness.Blocks(game, blocker, mine));
    }

    [Fact]
    public async Task MaraleafRiderEatsAFood()
    {
        using var game = Start();
        var rider = Ready(game, game.Alice, "Maraleaf Rider");
        var blocker = Ready(game, game.Bob, "Hill Giant");
        Assert.False(await game.ActivateAsync(game.Alice, Ability(rider), blocker));
        var food = TokenFactory.CreateFood(game.Alice, game.Services.Zones);
        Assert.True(await game.ActivateAsync(game.Alice, Ability(rider), blocker));
        await game.ResolveAsync();
        Assert.DoesNotContain(food, game.Alice.Zones.Battlefield.GetCards());
        Assert.Equal(1, DeclarationWitness.Blocks(game, blocker, rider));
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task BoilingBloodDrawsAlsoForACreatureThatCantAttack(bool tapped)
    {
        using var game = Start();
        var theirs = Ready(game, game.Bob, "Hill Giant");
        if (tapped) theirs.Tap();
        game.SetTurn(game.Bob);
        var spell = game.Place(game.Alice, "Boiling Blood", ZoneType.Hand);
        game.AddMana(game.Alice, "RRR");
        var hand = game.Alice.Zones.Hand.GetCards().Count();
        Assert.True(await game.CastAsync(game.Alice, spell, theirs));
        await game.ResolveAsync();
        Assert.Equal(hand, game.Alice.Zones.Hand.GetCards().Count());
        Assert.Equal(tapped, AttackEachCombatInAGameTests.Request(game, game.Bob).Check(CombatPlan.None) is null);
    }

    [Fact]
    public async Task DevilsTrampleOverTheirBlockerAndLeaveAtTheEndStep()
    {
        using var game = Start();
        var devils = (Permanent)game.Place(game.Alice, "Impetuous Devils");
        var blocker = Ready(game, game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueTargets([blocker]);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(devils, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, devils)]));
        game.Script(game.Alice).QueueCombatDamage(3, 3);
        await game.RunTurnAsync(game.Alice, game.Context(game.Alice).TurnNumber);
        Assert.Equal(ZoneType.Graveyard, blocker.Zone);
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, devils.Zone);
    }

    [Fact]
    public async Task DeclareDominanceForcesEveryAbleCreature()
    {
        using var game = Start();
        var mine = Ready(game, game.Alice, "Grizzly Bears");
        var blockers = new[] { Ready(game, game.Bob, "Hill Giant"), Ready(game, game.Bob, "Grizzly Bears") };
        var spell = game.Place(game.Alice, "Declare Dominance", ZoneType.Hand);
        game.AddMana(game.Alice, "GGGGG");
        Assert.True(await game.CastAsync(game.Alice, spell, mine));
        await game.ResolveAsync();
        Assert.Equal((5, 5), (mine.GetEffectivePower(), mine.GetEffectiveToughness()));
        var request = new BlockRequest(game.Bob, [mine], blockers, game.Services.Effects, game.Services.AttackRestrictions);
        Assert.NotNull(request.Check(new BlockPlan([new(blockers[0], mine)])));
        Assert.Null(request.Check(new BlockPlan([.. blockers.Select(blocker => new BlockerDeclaration(blocker, mine))])));
    }

    [Fact]
    public async Task AForkKeepsTheRequirementAboutItsOwnObjects()
    {
        using var game = Start();
        var elephant = Ready(game, game.Alice, "Rampant Elephant");
        var blocker = Ready(game, game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "G");
        Assert.True(await game.ActivateAsync(game.Alice, Ability(elephant), blocker));
        await game.ResolveAsync();
        var fork = PutCountersCostInAGameTests.Fork(PutCountersCostInAGameTests.Fork(game.Game).Game);
        var (attacker, other) = (In(elephant), In(blocker));
        Assert.NotSame(elephant, attacker);
        Assert.Equal(1, Required());
        fork.Game.Services.Effects.ExpireEndOfTurn();
        Assert.Equal(0, Required());
        Assert.Equal(1, DeclarationWitness.Blocks(game, blocker, elephant));

        Permanent In(Permanent card) => fork.Game.Players.SelectMany(player => player.Zones.Battlefield.GetCards())
            .OfType<Permanent>().Single(found => found.InstanceId == card.InstanceId);
        int Required() => new BlockRequest(other.Controller!, [attacker], [other], fork.Game.Services.Effects,
            fork.Game.Services.AttackRestrictions).RequirementsToObey;
    }

    private static TestGame Start()
    {
        var game = Table.New(deck: ScenarioKit.Library, atLeast: 2);
        game.SetTurn(game.Alice);
        return game;
    }

    private static IActivatedAbility Ability(Card card) => Assert.Single(card.Abilities.OfType<IActivatedAbility>());

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var creature = (Permanent)game.Place(player, name);
        creature.ClearSummoningSickness();
        return creature;
    }
}
