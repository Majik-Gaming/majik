using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CoinFlipEffectGame : TriggeredEffectGame
{
    private const string Damage = "flip a coin. If you lose the flip, ~ deals 3 damage to you";
    private const string Bounce = "flip a coin. If you lose the flip, return ~ to its owner's hand";
    private const string Sacrifice = "flip a coin. If you lose the flip, sacrifice ~";

    private const string AttackBoost = "flip a coin. If you win the flip, ~ gets +1/+1 and gains flying until end of turn";

    private readonly ConditionalWeakTable<TestGame, FlipWatch> _watch = new();
    private sealed record FlipWatch(IReadOnlyList<CoinFlippedEvent> Flips, Func<Permanent?> Source, bool ObserveStats)
    {
        internal List<(int Power, int Toughness, bool Flying)> Stats { get; } = [];
    }

    internal override string Id => "flip-coins";
    internal override (string Trigger, string Effect) Example => ("At the beginning of your upkeep", Damage);

    internal static Task? SpecialFixture(TestGame game, TriggeredAbilityDef expected, TriggeredAbilityDef? played,
        bool sourceLeaves, bool replaced)
    {
        if (expected.Effect is not EffectDef.FlipCoins flip) return null;
        if (expected.When is TriggerDef.YourStep { Step: StepStateType.Upkeep }
            && flip.Clauses is
                [{ Outcome: CoinOutcome.Loss, Effect: EffectDef.DealDamage
                    { Players: DamagedPlayers.You, Amount: QuantityDef.Fixed { Value: var amount } } }])
            return PlayUpkeepDamage(game, played, amount, sourceLeaves);
        if (expected.When is TriggerDef.HitsCreatureSelf)
        {
            var fixture = CardDefinition.Creature("Fixture Source", "", 1, 6);
            if (played is not null) fixture.WithAbility(played);
            var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(fixture.Build(), game.Alice));
            return CoinFlipsInAGameTests.AttackIntoBlockerAndFlip(game, source, "Grizzly Bears", CoinFace.Heads, sourceLeaves);
        }
        if (expected.When is TriggerDef.SpellCast)
        {
            var fixture = CardDefinition.Enchantment("Fixture Source", "");
            if (played is not null) fixture.WithAbility(played);
            var source = game.Place(game.Alice, DefinitionBuild.Build(fixture.Build(), game.Alice));
            return CoinFlipsInAGameTests.CounterOnLose(game, source, CoinFace.Heads, sourceLeaves);
        }
        if (expected.When is TriggerDef.DamageReceivedSelf && SacrificesOnLoss(expected))
        {
            var fixture = CardDefinition.Creature("Fixture Source", "", 1, 6);
            if (played is not null) fixture.WithAbility(played);
            var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(fixture.Build(), game.Alice));
            return PlaySacrificeOnDamage(game, source, sourceLeaves);
        }
        if (DeathDamage(expected) is { } damage)
        {
            var fixture = CardDefinition.Creature("Fixture Source", "", 1, 6);
            if (played is not null) fixture.WithAbility(played);
            var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(fixture.Build(), game.Alice));
            return PlayDeath(game, source, damage, sourceLeaves, replaced);
        }
        return null;
    }

    private static async Task PlayUpkeepDamage(TestGame game, TriggeredAbilityDef? played, int amount, bool sourceLeaves)
    {
        await Resolve(game, won: false);
        using var winningGame = new TestGame();
        await Resolve(winningGame, won: true);

        async Task Resolve(TestGame table, bool won)
        {
            var you = table.Alice;
            var fixture = CardDefinition.Artifact("Fixture Source", "");
            if (played is not null) fixture.WithAbility(played);
            var source = (Permanent)table.Place(you, DefinitionBuild.Build(fixture.Build(), you));
            const int seed = 705;
            using (table.Game.EnterScope()) GameRandomRegistry.Set(you, new GameRandom(seed));
            var heads = new GameRandom(seed).FlipCoin();
            var call = won == heads ? CoinFace.Heads : CoinFace.Tails;
            table.Script(you).QueueMode((int)call);
            var flips = table.Record<CoinFlippedEvent>();
            var life = table.Players.Select(seat => seat.LifeTotal).ToArray();

            table.SetTurn(table.Bob);
            await table.BeginStepAsync(StepStateType.Upkeep);
            Assert.Empty(flips);
            Assert.Equal(life, table.Players.Select(seat => seat.LifeTotal));

            if (sourceLeaves)
                table.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
                {
                    table.Leave(source, ZoneType.Exile);
                    return PriorityAction.Pass;
                });
            table.SetTurn(you);
            await table.BeginStepAsync(StepStateType.Upkeep);

            var result = Assert.Single(flips);
            Assert.Same(you, result.Flipper);
            Assert.Equal(call, result.Call);
            Assert.Equal(won, result.Won);
            Assert.Equal(life.Select((total, i) => total - (!won && table.Players[i] == you ? amount : 0)),
                table.Players.Select(seat => seat.LifeTotal)); // CR 120.3a
        }
    }

    internal static bool SacrificesOnLoss(TriggeredAbilityDef frame) => frame.Effect is EffectDef.FlipCoins
        { Clauses: [{ Outcome: CoinOutcome.Loss, Effect: EffectDef.SacrificeSource }] };

    internal static int? DeathDamage(TriggeredAbilityDef frame) => frame is
        { When: TriggerDef.DiesSelf, Effect: EffectDef.FlipCoins
            { Clauses: [{ Outcome: CoinOutcome.Loss, Effect: EffectDef.DealDamage
                { Recipient: Affected.Each, Players: DamagedPlayers.Each, Amount: QuantityDef.Fixed(var damage) } }] } }
        ? damage : null;

    internal static async Task PlaySacrificeOnDamage(TestGame game, Permanent source, bool sourceLeaves = false)
    {
        var you = source.Controller!;
        QueueLoss(game, you);
        var flips = game.Record<CoinFlippedEvent>();
        var other = (Permanent)game.Place(game.Players.First(player => player != you), "Grizzly Bears");
        DamageFunnel.Deal(source, 1, other, events: game.Services.EventBus);
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.False(Assert.Single(flips).Won);
        Assert.Equal(sourceLeaves ? ZoneType.Exile : ZoneType.Graveyard, source.Zone);
        Assert.Equal(ZoneType.Battlefield, other.Zone);
    }

    internal static async Task PlayDeath(TestGame game, Permanent source, int damage,
        bool sourceLeaves = false, bool replaced = false)
    {
        var you = source.Controller!;
        if (replaced) await ScenarioKit.PutReplacement(game, you, "Rest in Peace");
        var victims = game.Players.Select(seat => game.Place(seat, "Grizzly Bears")).ToArray();
        var life = game.Players.Select(seat => seat.LifeTotal).ToArray();
        QueueLoss(game, you);
        var flips = game.Record<CoinFlippedEvent>();

        DiesDrawProof.Kill(game, source);
        Assert.Equal(replaced ? ZoneType.Exile : ZoneType.Graveyard, source.Zone);
        if (sourceLeaves && !replaced)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(source, ZoneType.Graveyard, ZoneType.Exile);
        }
        await game.ResolveAsync();

        var fired = !replaced;
        if (fired) Assert.False(Assert.Single(flips).Won);
        else Assert.Empty(flips);
        Assert.Equal(life.Select(total => total - (fired ? damage : 0)), game.Players.Select(seat => seat.LifeTotal));
        Assert.All(victims, victim => Assert.Equal(fired && damage >= 2 ? ZoneType.Graveyard : ZoneType.Battlefield, victim.Zone));
    }

    private static void QueueLoss(TestGame game, Player flipper)
    {
        const int seed = 705;
        using (game.Game.EnterScope()) GameRandomRegistry.Set(flipper, new GameRandom(seed));
        var call = new GameRandom(seed).FlipCoin() ? CoinFace.Tails : CoinFace.Heads;
        game.Script(flipper).QueueMode((int)call);
    }

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        var words = effect.TrimEnd('.').Replace("this artifact", "~", StringComparison.Ordinal)
            .Replace("this enchantment", "~", StringComparison.Ordinal).Replace("this creature", "~", StringComparison.Ordinal);
        return (trigger, words) is ("At the beginning of your upkeep", Damage or Sacrifice or Bounce)
                or ("When ~ enters", Bounce) or ("Whenever ~ attacks", AttackBoost)
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = words }
            : null;
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        // The line game can fire more than once, including with a trigger doubler.
        for (var i = 0; i < 8; i++) game.Script(you).QueueMode((int)CoinFace.Heads);
        _watch.Add(game, new(game.Record<CoinFlippedEvent>(), source, words.OwnWords == AttackBoost));
    }

    internal override void Observe(TestGame game)
    {
        if (_watch.TryGetValue(game, out var watch) && watch.ObserveStats
            && watch.Source() is { IsPresentOnBattlefield: true } source)
            watch.Stats.Add(Stats(source));
    }

    private static (int Power, int Toughness, bool Flying) Stats(Permanent source) =>
        (source.GetEffectivePower(), source.GetEffectiveToughness(), CombatAbilities.HasFlying(source));

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var watch = _watch.GetValue(game, _ => throw new InvalidOperationException("The flip game was not arranged."));
        Assert.Equal(firings, watch.Flips.Count);
        Assert.All(watch.Flips, flip =>
        {
            Assert.Same(you, flip.Flipper);
            Assert.NotNull(flip.Call);
            Assert.Equal(flip.Call == flip.Face, flip.Won);
        });
        var losses = watch.Flips.Count(flip => flip.Won == false);
        if (watch.ObserveStats && watch.Source() is { IsPresentOnBattlefield: true } attacker)
        {
            Assert.True(watch.Stats.Count >= 2);
            var initial = watch.Stats[0];
            var wins = firings - losses;
            Assert.Equal((initial.Power + wins, initial.Toughness + wins, initial.Flying || wins > 0), watch.Stats[^1]);
            Assert.Equal(initial, Stats(attacker)); // CR 514.2: the boost and flying expired at cleanup.
        }
        for (var i = 0; i < game.Players.Count; i++)
        {
            var returned = words.OwnWords == Bounce && losses > 0
                && watch.Source() is { Zone: not ZoneType.Exile, IsToken: false } card && card.Owner == game.Players[i] ? 1 : 0;
            Assert.Equal(was[i].Hand.Count + returned, now[i].Hand.Count);
            var damage = game.Players[i] == you && words.OwnWords == Damage ? 3 * losses : 0;
            Assert.Equal(was[i].Life - damage, now[i].Life);
        }
        if (losses > 0 && watch.Source() is { Zone: not ZoneType.Exile } source)
        {
            if (words.OwnWords == Sacrifice) Assert.Equal(ZoneType.Graveyard, source.Zone);
            if (words.OwnWords == Bounce) Assert.Equal(ZoneType.Hand, source.Zone);
        }
    }
}
