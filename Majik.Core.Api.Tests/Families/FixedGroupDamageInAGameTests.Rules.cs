using System.Reflection;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class FixedGroupDamageInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AColossusSacrificedForTheSweepRetainsItsLifelinkAndDeathtouch(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var colossus = (Permanent)game.Place(game.Alice, "Bloodfire Colossus");
        var giant = game.Place(game.Bob, DefinitionBuild.Build(CardDefinition.Creature("Fixture Giant", "", 4, 12).Build(), game.Bob));
        var flyer = game.Place(game.Bob, "Serra Angel");
        game.Services.Effects.Register(AbilityEffects.Grant(colossus, "Lifelink"));
        game.Services.Effects.Register(AbilityEffects.Grant(colossus, "Deathtouch"));
        var damage = game.Record<DamageDealtEvent>();
        game.AddMana(game.Alice, "R");

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(colossus.Abilities.OfType<ActivatedAbility>())));
        Assert.Equal(ZoneType.Graveyard, colossus.Zone);
        Assert.Empty(damage);
        await game.ResolveAsync();

        Assert.All(damage, hit => Assert.Same(colossus, hit.SourceCard));
        Assert.Equal(seats + 2, damage.Count);
        Assert.Equal(14 + 6 * (seats + 2), game.Alice.LifeTotal);
        Assert.All(game.Players.Skip(1), opponent => Assert.Equal(14, opponent.LifeTotal));
        Assert.Equal(ZoneType.Graveyard, giant.Zone);
        Assert.Equal(ZoneType.Graveyard, flyer.Zone);
    }

    /// <summary>CR 608.2h: the group is who is there when the ability resolves.</summary>
    [Fact]
    public async Task ACreatureThatArrivesAfterTheActivationIsHitAndOneThatLeftIsNot()
    {
        using var game = new TestGame();
        var colossus = game.Place(game.Alice, "Bloodfire Colossus");
        var gone = game.Place(game.Bob, "Darksteel Colossus");
        game.AddMana(game.Alice, "R");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(colossus.Abilities.OfType<ActivatedAbility>())));
        var late = (Permanent)game.Place(game.Bob, "Darksteel Colossus");
        game.Leave(gone, ZoneType.Exile);
        var damage = game.Record<DamageDealtEvent>();

        await game.ResolveAsync();

        Assert.Equal(6, late.MarkedDamage);
        Assert.Equal(3, damage.Count);
    }

    /// <summary>CR 201.5: "other" leaves out the source object, not another creature with its name.</summary>
    [Fact]
    public async Task OtherSparesTheSourceButNotItsTwin()
    {
        using var game = new TestGame();
        var twin = (Permanent)game.Place(game.Alice, "Chaos Maw");

        var maw = (Permanent)await game.EnterAsync(game.Alice, "Chaos Maw");
        await game.ResolveAsync();

        Assert.Equal((3, 0), (twin.MarkedDamage, maw.MarkedDamage));
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 2)]
    [InlineData(true, true, 2)]
    public async Task BothBotsSpendOnlyTheProfitablePoints(bool client, bool twoToughness, int expected)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var demon = (Permanent)game.Place(game.Alice, "Pestilence Demon");
        IPlayerAgent bot = client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 173))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        if (twoToughness)
        {
            game.Place(game.Alice, "Swamp");
            game.Place(game.Alice, "Swamp");
        }
        else game.AddMana(game.Alice, "BBBBB");
        await game.ResolveAsync();
        Assert.Equal(20, game.Alice.LifeTotal);

        var prey = game.Place(game.Bob, twoToughness ? "Grizzly Bears" : "Llanowar Elves");
        var hits = game.Record<DamageDealtEvent>();
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, prey.Zone);
        Assert.Equal(20 - expected, game.Alice.LifeTotal);
        Assert.Equal(expected, demon.MarkedDamage);
        Assert.Equal(expected, hits.Count(hit => hit.TargetPlayer == game.Bob));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsWeighTheNewCreatureAgainstWhatItsSweepCosts(bool client)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var giant = game.Place(game.Alice, "Magma Giant", ZoneType.Hand);
        game.Place(game.Alice, "Llanowar Elves");
        IPlayerAgent bot = client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 173))
            : new HeuristicBotAgent();
        game.AddMana(game.Alice, "RRRRRRR");

        var worthwhile = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(giant, worthwhile.Card);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Grizzly Bears");
        Assert.IsNotType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnIdleSweepGetsOnePriorityQuestionAndSpendsNothing(bool client)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.Place(game.Alice, "Pestilence Demon");
        game.AddMana(game.Alice, "BBBBB");
        IPlayerAgent bot = client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 173))
            : new HeuristicBotAgent();
        var seat = SeatProxies.Over<CountingPriority>(bot);
        var counted = (CountingPriority)(object)seat;
        counted.Inner = bot;
        game.SetAgent(game.Alice, seat);
        var hits = game.Record<DamageDealtEvent>();

        await game.ResolveAsync();

        Assert.Equal(1, counted.Questions);
        Assert.Equal(5, game.Alice.ManaPool.Total);
        Assert.Empty(hits);
    }

    /// <summary>Counts the priority questions; the bot inside answers every one, and every other question too.</summary>
    public class CountingPriority : DispatchProxy
    {
        internal IPlayerAgent Inner = null!;
        internal int Questions;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(IPlayerAgent.ChoosePriorityActionAsync)) Questions++;
            return method.Invoke(Inner, args);
        }
    }

    [Theory]
    [InlineData("Magma Giant", "Grizzly Bears", false)]
    [InlineData("Pestilence Demon", "Llanowar Elves", true)]
    [InlineData("Scattershot Archer", "Birds of Paradise", false)]
    public async Task ASeededFourSeatBotGameUsesTheSweepAndKeepsMoving(string name, string victim, bool client)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Mountain", 8)]);
        using var game = new TestGame(seat, seat, seat, seed: 363323707, dave: seat, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            var usesClient = i == 0 ? client : i % 2 == 0;
            game.SetAgent(player, usesClient
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: i, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
        }
        var spell = name == "Magma Giant";
        var source = (Permanent)game.Place(game.Alice, name, spell ? ZoneType.Hand : ZoneType.Battlefield);
        source.ClearSummoningSickness();
        game.Place(game.Bob, victim);
        if (spell) game.AddMana(game.Alice, "RRRRRRR");
        if (name == "Pestilence Demon") game.AddMana(game.Alice, "B");
        var hits = game.Record<DamageDealtEvent>();
        using var diagnostics = EngineDiagnostics.Collect();

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);
        Assert.Contains(hits, hit => hit.SourceCard == source && hit.TargetCard?.Name == victim);

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 16).WaitAsync(HangGuard.Bound);
        Assert.Empty(diagnostics.Faults);
    }

}
