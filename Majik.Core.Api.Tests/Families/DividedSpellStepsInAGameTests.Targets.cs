using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DividedSpellStepsInAGameTests
{
    internal static bool ReadsDivision(string line) =>
        line.Contains(" damage divided as you choose among any number of targets.", StringComparison.Ordinal);

    internal static async Task PlayWholeSpell(string name, int seats)
    {
        using var game = Table(seats);
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var island = (Permanent)game.Place(game.Bob, "Island");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var order = new List<string>();

        game.Services.EventBus.Subscribe<DamageDealtEvent>(hit => order.Add($"damage {hit.Amount}"));
        game.Services.EventBus.Subscribe<PermanentTappedEvent>(tap => order.Add($"tap {tap.Permanent.Name}"));
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ArrivedCard is Permanent { IsToken: true } && move.ToZone == ZoneType.Battlefield) order.Add("token");
            if (move.Card == bear && move.ToZone == ZoneType.Graveyard) order.Add("dies");
        });
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ => order.Add("draw"));

        // CR 115.3: the bear is in both groups. CR 704.3: it can still be tapped after taking lethal damage.
        await Cast(game, spell, [bear, game.Bob], [bear, island], [3, 1]);
        await game.ResolveAsync();

        Assert.Equal(new[] { "damage 3", "damage 1", "tap Grizzly Bears", "tap Island", "token", "draw", "draw", "dies" }, order);
        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.True(island.IsTapped);
        AssertElementals(game, count: 1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ItsHandAbilityDiscardsItBeforeCreatingTreasure(int seats)
    {
        using var game = Table(seats);
        await ScenarioKit.PutReplacement(game, game.Alice, "Anointed Procession");
        var spell = game.Place(game.Alice, Opus, ZoneType.Hand);
        var ability = Assert.Single(spell.Abilities.OfType<ActivatedAbility>(), ability => ability.ActivatedFrom == ZoneType.Hand);
        game.AddMana(game.Alice, "UR");
        var discards = game.Record<DiscardedEvent>();
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.True(Assert.Single(discards).WasCost);
        Assert.Empty(game.Alice.Zones.Battlefield.CardsView.Where(card => card is Permanent { IsToken: true }));

        await game.ResolveAsync();

        Assert.Equal(2, game.Alice.Zones.Battlefield.CardsView.Count(card => card.Name == "Treasure Token"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDamageGroupCanBeEmptyButTheTapGroupNeedsTwoPermanents(int seats)
    {
        using var game = Table(seats);
        var spell = BuiltOpus(game);
        var first = (Permanent)game.Place(game.Bob, "Island");
        first.Tap();
        game.AddMana(game.Alice, Mana);
        Assert.False(await game.CastAsync(game.Alice, spell));
        Assert.Equal(ZoneType.Hand, spell.Zone);

        var second = (Permanent)game.Place(game.Bob, "Forest");
        second.Tap();
        game.Script(game.Alice).QueueDamageDivision((_, _) => throw new InvalidOperationException("No recipients"));
        game.Script(game.Alice).QueueTargets([]);
        game.Script(game.Alice).QueueTargets([first, second]);
        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.Null(Assert.IsType<StackSpell>(game.Services.Stack.Top).ChosenDamageDivision);
        var draws = game.Record<CardDrawnEvent>();
        await game.ResolveAsync();
        Assert.Equal(2, draws.Count);
        AssertElementals(game, count: 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UntargetedStepsNeedAtLeastOneSurvivingTargetAnywhere(bool damageSurvives)
    {
        using var game = Table(4);
        var first = game.Place(game.Bob, "Island");
        var second = game.Place(game.Carol, "Forest");
        var spell = BuiltOpus(game);
        await Cast(game, spell, damageSurvives ? [game.Bob] : [], [first, second], damageSurvives ? [4] : []);
        ScenarioKit.Leave(game, first, ZoneType.Exile);
        ScenarioKit.Leave(game, second, ZoneType.Exile);

        var draws = game.Record<CardDrawnEvent>();
        await game.ResolveAsync();

        Assert.Equal(damageSurvives ? 16 : 20, game.Bob.LifeTotal);
        Assert.Equal(damageSurvives ? 2 : 0, draws.Count);
        AssertElementals(game, count: damageSurvives ? 1 : 0);
    }

    [Fact]
    public async Task AShortLibraryLosesOnlyAfterTokenCreationAndTheFirstDraw()
    {
        var opponent = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(new TestSeat(Deck: ["Plains"]), opponent, opponent, dave: opponent);
        game.SetTurn(game.Alice);
        await ScenarioKit.PutReplacement(game, game.Alice, "Anointed Procession");
        var first = game.Place(game.Bob, "Island");
        var second = game.Place(game.Carol, "Forest");
        var order = new List<string>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && move.ArrivedCard is Permanent { IsToken: true }) order.Add("token");
        });
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ => order.Add("draw"));
        game.Services.EventBus.Subscribe<PlayerLostEvent>(_ => order.Add("loss"));

        await Cast(game, BuiltOpus(game), [], [first, second], []);
        await game.ResolveAsync();

        Assert.Equal(new[] { "token", "token", "draw", "loss" }, order);
        Assert.True(game.Alice.HasLost);
    }

    [Fact]
    [SecondEffectCase]
    public async Task PreventionChangesOnlyTheAffectedShare()
    {
        using var game = Table(4);
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var island = (Permanent)game.Place(game.Carol, "Island");
        var shield = new PreventNextNDamageToCreatureShield(wall, 1);
        game.Services.Replacements.Register(shield);
        await Cast(game, BuiltOpus(game), [wall, game.Bob], [wall, island], [3, 1]);
        var draws = game.Record<CardDrawnEvent>();
        await game.ResolveAsync();

        Assert.Equal(0, shield.RemainingPool);
        Assert.Equal(2, wall.MarkedDamage);
        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.True(wall.IsTapped);
        Assert.True(island.IsTapped);
        Assert.Equal(2, draws.Count);
        AssertElementals(game, count: 1);
    }

    [Fact]
    [SecondEffectCase]
    public async Task ACopyChangesEachGroupSeparatelyAndAForkKeepsTheShares()
    {
        using var game = Table(4);
        var spell = BuiltOpus(game);
        var first = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var second = (Permanent)game.Place(game.Bob, "Island");
        var replacement = (Permanent)game.Place(game.Carol, "Colossal Dreadmaw");
        var newTap = (Permanent)game.Place(game.Players[3], "Forest");
        await Cast(game, spell, [first, game.Bob], [first, second], [3, 1]);
        var original = Assert.IsType<StackSpell>(game.Services.Stack.Top);
        await ScenarioKit.Cast(game, game.Bob, "Twincast", "UU", original);
        game.Script(game.Bob).QueueTargets([replacement]);
        game.Script(game.Bob).QueueTargets([]);
        game.Script(game.Bob).QueueTargets([newTap]);
        game.Script(game.Bob).QueueTargets([]);

        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Bob));
        var copy = Assert.IsType<StackSpell>(game.Services.Stack.Top);
        Assert.Equal(new[] { ((object)replacement, 3), (game.Bob, 1) },
            copy.ChosenDamageDivision!.Select(share => (share.Target, share.Amount)));
        Assert.Equal(new object[] { replacement, game.Bob, newTap, second }, copy.ChosenTargets);
        Assert.Equal(new object[] { first, game.Bob, first, second }, original.ChosenTargets);

        var fork = SandboxGame.From(game.Players, new GameRandom(183), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, CardData.EmbeddedCardRepository.Shared);
        Assert.Empty(fork.State.StackCopyIssues);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(18, fork.Game.PlayersAsSetUp[1].LifeTotal);
        Assert.Equal(3, Assert.IsAssignableFrom<Permanent>(fork.State.CardMap[replacement.InstanceId]).MarkedDamage);
        Assert.True(Assert.IsAssignableFrom<Permanent>(fork.State.CardMap[newTap.InstanceId]).IsTapped);
        Assert.False(newTap.IsTapped);

        await ScenarioKit.Cast(game, game.Alice, "Counterspell", "UU", original);
        await game.ResolveAsync();
        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.Equal(3, replacement.MarkedDamage);
        Assert.Equal(0, first.MarkedDamage);
        Assert.True(newTap.IsTapped);
        Assert.Single(game.Bob.Zones.Battlefield.CardsView.Where(card => card.Name == "Elemental Token"));
    }
}
