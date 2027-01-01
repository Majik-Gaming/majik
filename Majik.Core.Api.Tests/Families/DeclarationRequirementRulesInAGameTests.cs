using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What a resolved requirement to attack or block holds for, how long, and what it never overrides
/// (CR 400.7, 508.1d, 509.1c, 514.2, 608.2b, 611.2c).</summary>
public sealed class DeclarationRequirementRulesInAGameTests
{
    [Theory, InlineData(2), InlineData(4)]
    public async Task ThisTurnHoldsInEveryCombatOfTheTurnAndThisCombatInOne(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var elephant = Ready(game, game.Alice, "Rampant Elephant");
        var blocker = Ready(game, game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "G");
        Assert.True(await game.ActivateAsync(game.Alice, Ability(elephant), blocker));
        await game.ResolveAsync();
        game.Services.Effects.Register(RuleEffects.RequireDeclaration(
            new Majik.Core.Layers.RuleChange.RequireBlock(Majik.Core.Layers.BlockSide.Blocker, elephant.Ref),
            Majik.Core.Layers.DurationDef.UntilEndOfCombat, blocker));
        Assert.Equal(2, DeclarationWitness.Blocks(game, blocker, elephant));
        game.Services.Effects.ExpireEndOfCombat();
        Assert.Equal(1, DeclarationWitness.Blocks(game, blocker, elephant));
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(0, DeclarationWitness.Blocks(game, blocker, elephant));
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task ARequiredPairEndsWithEitherObject(bool attackerLeaves)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 2);
        var elephant = Ready(game, game.Alice, "Rampant Elephant");
        var blocker = Ready(game, game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "G");
        Assert.True(await game.ActivateAsync(game.Alice, Ability(elephant), blocker));
        await game.ResolveAsync();
        Assert.Equal(1, DeclarationWitness.Blocks(game, blocker, elephant));
        var left = attackerLeaves ? elephant : blocker;
        var player = left.Controller!;
        game.Leave(left, ZoneType.Exile);
        game.MoveOntoBattlefield(player, left);
        left.ClearSummoningSickness();
        Assert.Equal(0, DeclarationWitness.Blocks(game, blocker, elephant));
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task AnAbilityWhoseSourceLeftRequiresNothingOfTheNewObject(bool returns)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 2);
        var elephant = Ready(game, game.Alice, "Rampant Elephant");
        var blocker = Ready(game, game.Bob, "Grizzly Bears");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "G");
        Assert.True(await game.ActivateAsync(game.Alice, Ability(elephant), blocker));
        game.Leave(elephant, ZoneType.Exile);
        if (returns) game.MoveOntoBattlefield(game.Alice, elephant);
        await game.ResolveAsync();
        var other = Ready(game, game.Alice, "Hill Giant");
        Assert.Equal(0, DeclarationWitness.Blocks(game, blocker, other));
        if (returns) Assert.Equal(0, DeclarationWitness.Blocks(game, blocker, elephant));
    }

    // CR 608.2b: an illegal target isn't affected, but the legal one still has to block it, as with Feral Contest.
    [Theory, InlineData(false), InlineData(true)]
    public async Task HuntDownHoldsForTheLegalTargetAlone(bool attackerIllegal)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 2);
        var attacker = Ready(game, game.Alice, "Grizzly Bears");
        var blocker = Ready(game, game.Bob, "Hill Giant");
        var spell = game.Place(game.Alice, "Hunt Down", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "G");
        game.Script(game.Alice).QueueTargets([blocker]);
        game.Script(game.Alice).QueueTargets([attacker]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [])));
        game.Services.Effects.Register(AbilityEffects.Gains(attackerIllegal ? attacker : blocker, GrantedAbility.Protection("green")));
        await game.ResolveAsync();
        Assert.Equal(attackerIllegal ? 1 : 0, DeclarationWitness.Blocks(game, blocker, attacker));
    }

    // CR 113.7a: the ability is independent of its source.
    [Theory]
    [InlineData("Alluring Siren", 2), InlineData("Alluring Siren", 4), InlineData("Goblin Diplomats", 2), InlineData("Goblin Diplomats", 4)]
    public async Task AnAbilityWhoseSourceLeftStillMakesCreaturesAttack(string name, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var source = Ready(game, game.Alice, name);
        var attacker = Ready(game, game.Bob, "Grizzly Bears");
        game.SetTurn(game.Bob);
        object[] targets = name == "Alluring Siren" ? [attacker] : [];
        Assert.True(await game.ActivateAsync(game.Alice, Ability(source), targets));
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(1, DeclarationWitness.Attacks(game, attacker, game.Alice));
    }

    [Fact]
    public async Task AGroupRequirementOutlivesTheSeatThatMadeIt()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var bident = game.Place(game.Alice, "Bident of Thassa");
        var early = Ready(game, game.Bob, "Grizzly Bears");
        game.SetTurn(game.Bob);
        game.AddMana(game.Alice, "UU");
        Assert.True(await game.ActivateAsync(game.Alice, Ability(bident)));
        await game.ResolveAsync();
        var carol = game.Players[2];
        Assert.Equal(1, DeclarationWitness.Attacks(game, early, carol));
        game.Alice.LifeTotal = 0;
        game.CheckStateBasedActions();
        Assert.True(game.Alice.HasLost);
        var late = Ready(game, game.Bob, "Hill Giant");
        Assert.Equal(1, DeclarationWitness.Attacks(game, early, carol));
        Assert.Equal(1, DeclarationWitness.Attacks(game, late, carol));
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task InstigatorFollowsControlOfEachCreature(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var instigator = Ready(game, game.Alice, "Instigator");
        var theirs = Ready(game, game.Bob, "Grizzly Bears");
        var mine = Ready(game, game.Alice, "Hill Giant");
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.SetTurn(game.Bob);
        game.AddMana(game.Alice, "BBB");
        Assert.True(await game.ActivateAsync(game.Alice, Ability(instigator), game.Bob));
        await game.ResolveAsync();
        Assert.Equal(0, game.Alice.Zones.Hand.Count);
        Assert.Equal(1, DeclarationWitness.Attacks(game, theirs, game.Alice));
        mine.ChangeController(game.Bob);
        mine.ClearSummoningSickness();
        Assert.Equal(1, DeclarationWitness.Attacks(game, mine, game.Alice));
        theirs.ChangeController(game.Alice);
        Assert.Equal(0, DeclarationWitness.Attacks(game, theirs, game.Bob));
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task RestrictionsAndCostsComeBeforeARequiredBlock(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var attacker = Ready(game, game.Alice, "Grizzly Bears");
        var blocker = Ready(game, game.Bob, "Grizzly Bears");
        var helper = Ready(game, game.Bob, "Hill Giant");
        await Cast(game, "Taunting Challenge", "CGG", attacker);
        game.Services.Effects.Register(AbilityEffects.Gains(attacker, GrantedAbility.Keyword("Menace")));
        Assert.Null(Blocks(blocker).Check(BlockPlan.None));
        var both = Blocks(blocker, helper);
        Assert.Equal(2, both.RequirementsToObey);
        var missing = both.Check(BlockPlan.None);
        Assert.Contains("Grizzly Bears blocks Grizzly Bears", missing);
        Assert.Contains("Hill Giant blocks Grizzly Bears", missing);
        Assert.Null(both.Check(both.Default));

        // CR 509.1c: nobody has to pay to block. With one of the two taxed, menace frees the other as well.
        game.Services.AttackRestrictions.Register(new BlockCost((block, _) => block == helper ? 1 : 0));
        Assert.Null(Blocks(blocker, helper).Check(BlockPlan.None));

        BlockRequest Blocks(params Permanent[] eligible) => new(game.Bob, [attacker], eligible,
            game.Services.Effects, game.Services.AttackRestrictions);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task AttackRequirementsMeetRestrictionsAndCosts(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var fiends = Ready(game, game.Alice, "Heckling Fiends");
        var lone = Ready(game, game.Bob, "Mogg Flunkies");
        game.SetTurn(game.Bob);
        game.AddMana(game.Alice, "RRR");
        Assert.True(await game.ActivateAsync(game.Alice, Ability(fiends), lone));
        await game.ResolveAsync();
        Assert.Null(Request().Check(CombatPlan.None));
        var companion = Ready(game, game.Bob, "Grizzly Bears");
        Assert.NotNull(Request().Check(CombatPlan.None));
        Assert.Null(Request().Check(new CombatPlan([new(lone, game.Alice), new(companion, game.Alice)])));
        foreach (var defender in game.Players.Where(player => player != game.Bob)) game.Place(defender, "Ghostly Prison");
        Assert.Null(Request().Check(CombatPlan.None));

        AttackRequest Request() => AttackEachCombatInAGameTests.Request(game, game.Bob);
    }

    [Fact]
    public async Task TwoActivationsOnOneCreatureWeighTwiceWhenItMeetsAnotherRequirement()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var carol = game.Players[2];
        var aliceSiren = Ready(game, game.Alice, "Alluring Siren");
        var carolSirens = new[] { Ready(game, carol, "Alluring Siren"), Ready(game, carol, "Alluring Siren") };
        var attacker = Ready(game, game.Bob, "Grizzly Bears");
        game.SetTurn(game.Bob);
        Assert.True(await game.ActivateAsync(game.Alice, Ability(aliceSiren), attacker));
        await game.ResolveAsync();
        foreach (var siren in carolSirens)
        {
            Assert.True(await game.ActivateAsync(carol, Ability(siren), attacker));
            await game.ResolveAsync();
        }
        var offer = AttackEachCombatInAGameTests.Request(game, game.Bob);
        Assert.Equal(2, offer.RequirementsToObey);
        Assert.NotNull(offer.Check(new CombatPlan([new(attacker, game.Alice)])));
        Assert.Null(offer.Check(new CombatPlan([new(attacker, carol)])));
    }

    private static async Task Cast(TestGame game, string name, string mana, Permanent target)
    {
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, spell, target));
        await game.ResolveAsync();
    }

    private static IActivatedAbility Ability(ICard card) => Assert.Single(card.Abilities.OfType<IActivatedAbility>());

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var creature = (Permanent)game.Place(player, name);
        creature.ClearSummoningSickness();
        return creature;
    }
}
