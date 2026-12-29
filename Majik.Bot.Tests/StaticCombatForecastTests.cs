using Majik.Bot.Combat;
using Majik.Bot.Evaluation;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

public sealed class StaticCombatForecastTests
{
    [Fact]
    public void ASourceKilledByFirstStrikeStopsReducingRegularDamage()
    {
        using var game = new TestGame();
        var first = game.Place(game.Alice, new Creature("First Striker", "", 5, 2));
        first.AddAbility(new KeywordAbility("First strike"));
        var corsair = (Permanent)game.Place(game.Alice, "Kitesail Corsair");
        var haunter = (Permanent)game.Place(game.Bob, "Haunter of Nightveil");
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        using var scope = game.Game.EnterScope();

        Permanent[] attackers = [first, corsair];
        var pump = AttackerPumpForecast.For(game.Alice)!;
        var sizes = pump.Project(attackers, out var combat);
        Assert.Equal(1, sizes[corsair].Damage);
        var blockers = new BlockPlan([new(haunter, first)]);
        var forecast = BlockCombatEval.ProjectDamage(blockers, attackers, boosted: sizes, combat: combat!.WithBlocks(blockers));

        Assert.Equal(2, forecast.Through);
        Assert.True(haunter.IsPresentOnBattlefield);
        Assert.Equal(1, corsair.GetEffectivePower());
    }

    /// <summary>CR 506.5, 510.4, 611.3b. A first striker kills the bearer of a bonus, or doesn't. The forecast tells
    /// what the regular damage step of the real combat then does.</summary>
    [Theory]
    [InlineData("Deathtouch", 1, 5, 6, 6, true)]
    [InlineData("Deathtouch", 1, 5, 6, 6, false)]
    [InlineData("Indestructible", 2, 2, 3, 3, true)]
    [InlineData("Indestructible", 2, 2, 3, 3, false)]
    [InlineData("Trample", 5, 5, 1, 1, true)]
    [InlineData("Trample", 5, 5, 1, 1, false)]
    [InlineData("Double strike", 3, 3, 4, 4, true)]
    [InlineData("Double strike", 3, 3, 4, 4, false)]
    [InlineData(null, 2, 2, 3, 3, true)]
    [InlineData(null, 2, 2, 3, 3, false)]
    public async Task TheForecastMatchesTheCombatWhenTheBearerLeavesBetweenTheSteps(
        string? keyword, int power, int toughness, int blockerPower, int blockerToughness, bool bearerDies)
    {
        using var game = new TestGame();
        var bearer = Bearer(game, 1, 1, Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.Attacking & ObjectFilter.Other),
            keyword is null ? new LayerPart.PtModify(PtFormula.Of(0, 3)) : new LayerPart.Abilities(AbilityChange.AddKeywords(keyword)));
        var other = game.Place(game.Alice, new Creature("Soldier", "", power, toughness));
        await Compare(game, [bearer, other], other, blockerPower, blockerToughness, bearerDies ? bearer : null);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheLastAttackerLeftIsAttackingAlone(bool companionDies)
    {
        using var game = new TestGame();
        var companion = game.Place(game.Alice, new Creature("Companion", "", 1, 1));
        var loner = Bearer(game, 2, 2, Selector.SourceMatching(new ObjectFilter.IsAttackingAlone()), new LayerPart.PtModify(PtFormula.Of(3, 3)));
        await Compare(game, [companion, loner], loner, 4, 4, companionDies ? companion : null);
    }

    /// <summary>CR 120.3f, 510.1c, 510.4. First-strike lifelink gains all the damage dealt, not only what kills the
    /// blocker, before a bonus reads its controller's life for the regular step.</summary>
    [Theory]
    [InlineData(24)]
    [InlineData(25)]
    [InlineData(29)]
    public async Task LifelinkBeyondLethalDamageCountsBeforeTheRegularStep(int life)
    {
        using var game = new TestGame();
        game.Alice.LifeTotal = life;
        var linker = game.Place(game.Alice, new Creature("Linker", "", 5, 5));
        linker.AddAbility(new KeywordAbility("First strike"));
        linker.AddAbility(new KeywordAbility("Lifelink"));
        var ascendant = (Permanent)game.Place(game.Alice, "Serra Ascendant");
        await Compare(game, [linker, ascendant], linker, 1, 1, null);
        Assert.Equal(life + 5 + (life + 5 >= 30 ? 6 : 1), game.Alice.LifeTotal);
    }

    /// <summary>CR 120.3c, 120.3f. Lifelink works on damage to a planeswalker, which is no damage to life.</summary>
    [Fact]
    public void FirstStrikeLifelinkAgainstAPlaneswalkerCountsBeforeTheRegularStep()
    {
        using var game = new TestGame();
        game.Alice.LifeTotal = 25;
        var linker = game.Place(game.Alice, new Creature("Linker", "", 5, 5));
        linker.AddAbility(new KeywordAbility("First strike"));
        linker.AddAbility(new KeywordAbility("Lifelink"));
        var ascendant = (Permanent)game.Place(game.Alice, "Serra Ascendant");
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        using var scope = game.Game.EnterScope();
        Permanent[] attackers = [linker, ascendant];
        var sizes = AttackerPumpForecast.For(game.Alice)!.Project(attackers, out var combat);

        var forecast = BlockCombatEval.ProjectDamage(BlockPlan.None, attackers, lifeAttackers: new HashSet<Permanent> { ascendant },
            boosted: sizes, combat: combat);

        Assert.Equal(6, forecast.Through);
    }

    /// <summary>CR 506.4c. An attack on a planeswalker is no threat to life, whatever else the board holds.</summary>
    [Fact]
    public void AnAttackOnAPlaneswalkerDoesNotRaiseTheWorthOfLife()
    {
        BlockPlan Pick(int walkerPower)
        {
            using var game = new TestGame();
            game.Place(game.Alice, "Orcish Oriflamme");
            var atPlayer = game.Place(game.Alice, new Creature("At Player", "", 1, 5));
            var atWalker = game.Place(game.Alice, new Creature("At Walker", "", walkerPower, 5));
            var chump = game.Place(game.Bob, new Creature("Chump", "", 1, 1));
            game.SetTurn(game.Alice, StepStateType.DeclareBlockers);
            using var scope = game.Game.EnterScope();
            BlockPlan[] plans = [BlockPlan.None, new BlockPlan([new(chump, atPlayer)])];
            return BlockCombatEval.PickBest(plans, [atPlayer, atWalker], defenderLife: 20, ArchetypeWeights.Burn,
                lifeAttackers: new HashSet<Permanent> { atPlayer });
        }

        Assert.Empty(Pick(walkerPower: 1).Blockers);
        Assert.Empty(Pick(walkerPower: 60).Blockers);
    }

    private static async Task Compare(TestGame game, Permanent[] attackers, Permanent blocked, int power, int toughness, Permanent? dies)
    {
        var guard = game.Place(game.Bob, new Creature("Guard", "", power, toughness));
        var striker = game.Place(game.Bob, new Creature("First Striker", "", 9, 9));
        striker.AddAbility(new KeywordAbility("First strike"));
        foreach (var attacker in attackers) attacker.ClearSummoningSickness();
        foreach (var player in game.Players) game.Place(player, "Forest", ZoneType.Library);
        var blocks = new List<BlockerDeclaration> { new(guard, blocked) };
        if (dies is not null) blocks.Add(new(striker, dies));
        var plan = new BlockPlan(blocks);

        (int Through, double AttackersLost, double BlockersLost) forecast;
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        using (game.Game.EnterScope())
        {
            var sizes = AttackerPumpForecast.For(game.Alice)!.Project(attackers, out var combat);
            forecast = BlockCombatEval.ProjectDamage(plan, attackers, boosted: sizes, combat: combat!.WithBlocks(plan));
        }
        var worth = attackers.Append(guard).Append(striker).ToDictionary(c => c, c => PermanentWorth.CombatLoss(c, 1));

        var life = game.Bob.LifeTotal;
        game.Script(game.Alice).QueueAttackers(new CombatPlan([.. attackers.Select(a => new AttackerDeclaration(a, game.Bob))]));
        game.Script(game.Bob).QueueBlockers(plan);
        // As the forecast does, look while the attackers still attack: a creature the bonus kept alive dies as combat ends.
        HashSet<Permanent>? left = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.EndOfCombat, _ =>
        {
            left = worth.Keys.Where(c => c.IsPresentOnBattlefield).ToHashSet();
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);

        Assert.NotNull(left);

        Assert.Equal(dies is null, attackers.Where(a => a != blocked).All(left.Contains));
        Assert.Equal(life - game.Bob.LifeTotal, forecast.Through);
        Assert.Equal(attackers.Where(a => !left.Contains(a)).Sum(a => worth[a]), forecast.AttackersLost, 6);
        Assert.Equal(new Permanent[] { guard, striker }.Where(b => !left.Contains(b)).Sum(b => worth[b]), forecast.BlockersLost, 6);
    }

    private static Permanent Bearer(TestGame game, int power, int toughness, Selector affects, LayerPart part) =>
        (Permanent)game.Place(game.Alice, (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Fixture Bearer", "{1}{R}", power, toughness)
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(affects, part))), game.Alice));
}
