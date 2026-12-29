using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TriggeringCastPaymentInAGameTests
{
    private static readonly QuantityDef Paid = new QuantityDef.TriggeringCastManaSpent();

    /// <summary>An instruction of each kind that can hold a number, and what the three paid change: Alice's life, Bob's life,
    /// the source's power, and the cards of Alice's battlefield, hand and graveyard (the spell itself aside).</summary>
    private static (EffectDef Effect, int[] Changes) InstructionOf(string kind) => kind switch
    {
        "gain" => (new EffectDef.GainLife(Paid), [3, 0, 0, 0, 0, 0]),
        "lose" => (new EffectDef.LoseLife(LifeLosers.EachOpponent, Paid), [0, -3, 0, 0, 0, 0]),
        "damage" => (new EffectDef.DealDamage(DamagedPlayers.Opponents, Paid), [0, -3, 0, 0, 0, 0]),
        "damage twice" => (new EffectDef.DealDamage(DamagedPlayers.Opponents, new QuantityDef.Scaled(Paid, 2)), [0, -6, 0, 0, 0, 0]),
        "pump" => (Pump(Paid), [0, 0, 3, 0, 0, 0]),
        "shrink" => (Pump(new QuantityDef.Negated(Paid)), [0, 0, -3, 0, 0, 0]),
        "counters" => (new EffectDef.PutCountedCounters(new Affected.ThisObject(), CounterType.PlusOnePlusOne, Paid), [0, 0, 3, 0, 0, 0]),
        "where X, gain" => (new EffectDef.WhereX(Paid, new EffectDef.GainLife(QuantityDef.AnnouncedX)), [3, 0, 0, 0, 0, 0]),
        "where X, pump" => (new EffectDef.WhereX(Paid, Pump(QuantityDef.AnnouncedX)), [0, 0, 3, 0, 0, 0]),
        "creature tokens" => (new EffectDef.CreateCreatureTokens(Paid, 1, 1, ManaColor.Red, Seq.Of(CardSubtype.Goblin), default),
            [0, 0, 0, 3, 0, 0]),
        "Treasures" => (new EffectDef.CreatePredefinedTokens(Paid, PredefinedToken.Treasure), [0, 0, 0, 3, 0, 0]),
        "each player draws" => (new EffectDef.PlayersDraw(new Drawers.Each(DamagedPlayers.Each), Paid), [0, 0, 0, 0, 3, 0]),
        "mill" => (new EffectDef.Mill(new Drawers.You(), Paid), [0, 0, 0, 0, 0, 3]),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "No such instruction."),
    };

    public static TheoryData<string> Instructions =>
    [
        "gain", "lose", "damage", "damage twice", "pump", "shrink", "counters", "where X, gain", "where X, pump",
        "creature tokens", "Treasures", "each player draws", "mill",
    ];

    private static EffectDef.ModifyPt Pump(QuantityDef power) =>
        new(new Affected.ThisObject(), power, new QuantityDef.Fixed(0), DurationDef.UntilEndOfTurn);

    [Theory]
    [MemberData(nameof(Instructions))]
    public void AnInstructionThatReadsThePaymentIsRefusedWithoutACast(string kind) => Assert.Throws<ArgumentException>(() =>
        new TriggeredAbilityDef(new TriggerDef.EntersSelf("this creature"), InstructionOf(kind).Effect));

    [Theory]
    [MemberData(nameof(Instructions))]
    public async Task EachInstructionUsesTheThreePaidForASpellOfFive(string kind)
    {
        using var game = CastWithTargetsInAGameTests.Table(2);
        game.SetTurn(game.Alice);
        var (effect, changes) = InstructionOf(kind);
        var watcher = (Creature)PlaceWatcher(game, WatcherFrame(effect));
        game.Place(game.Alice, "Goblin Electromancer");
        game.Place(game.Alice, "Goblin Electromancer");
        var spell = await CastFixture(game, "{4}{R}", "2R");
        var before = State();

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, spell.Card.Zone);
        var after = State();
        after[^1]--;
        Assert.Equal(changes, after.Zip(before, static (now, then) => now - then));

        int[] State() =>
        [
            game.Alice.LifeTotal, game.Bob.LifeTotal, watcher.GetPower(), game.Alice.Zones.Battlefield.Count,
            game.Alice.Zones.Hand.Count, game.Alice.Zones.Graveyard.Count,
        ];
    }

    private static TriggeredAbilityDef AnyCast(TriggerPlayer who) => new(new TriggerDef.SpellCast(who, null), new EffectDef.GainLife(Paid));

    private static int?[] Waiting(TestGame game) => [.. game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed)
        .OfType<TriggeredAbility>().Select(f => f.TriggeringCastManaSpent)];

    [Fact]
    public async Task DelveCountsOnlyMana()
    {
        using var game = CastWithTargetsInAGameTests.Table(2);
        game.SetTurn(game.Alice);
        PlaceWatcher(game, AnyCast(TriggerPlayer.You));
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Shock", ZoneType.Graveyard);
        var angler = game.Place(game.Alice, "Gurmag Angler", ZoneType.Hand);
        game.AddMana(game.Alice, "B");
        game.Script(game.Alice).QueueChoice(options => options);
        Assert.True(await game.CastAsync(game.Alice, angler));
        Assert.Equal(new int?[] { 1 }, Waiting(game));
        await game.ResolveAsync();
        Assert.Equal(21, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task ImproviseCountsOnlyMana()
    {
        using var game = CastWithTargetsInAGameTests.Table(2);
        game.SetTurn(game.Alice);
        PlaceWatcher(game, AnyCast(TriggerPlayer.You));
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Ornithopter");
        var card = game.Place(game.Alice, "Reverse Engineer", ZoneType.Hand);
        game.AddMana(game.Alice, "UU");
        game.Script(game.Alice).QueueChoice(options => options);
        Assert.True(await game.CastAsync(game.Alice, card));
        Assert.Equal(new int?[] { 2 }, Waiting(game));
    }

    [Fact]
    public async Task ACastPaidAgainAfterACancelCountsTheSecondPayment()
    {
        using var game = CastWithTargetsInAGameTests.Table(2);
        game.SetTurn(game.Alice);
        var source = (Permanent)PlaceWatcher(game, AnyCast(TriggerPlayer.You));
        var convoke = CardDefinition.Instant("Fixture Convoke", "{2}{B}").WithKeyword("Convoke")
            .Spell(static _ => { }, new EffectDef.Draw(QuantityDef.Of(0))).Build();
        var card = game.Place(game.Alice, DefinitionBuild.Build(convoke, game.Alice), ZoneType.Hand);
        var swamps = Enumerable.Range(0, 3).Select(_ => (ICard)game.Place(game.Alice, "Swamp")).ToArray();
        game.Script(game.Alice).QueueMana(PaymentAnswer.Cancelled);
        await Assert.ThrowsAsync<CastCancelledException>(() => game.CastAsync(game.Alice, card));
        Assert.Empty(Waiting(game));
        game.Script(game.Alice).QueueManaFrom(swamps);
        Assert.True(await game.CastAsync(game.Alice, card));
        // The source convokes for one of the three, so one of the mana made is not spent.
        Assert.True(source.IsTapped);
        Assert.All(swamps, swamp => Assert.True(((Permanent)swamp).IsTapped));
        Assert.Equal(1, game.Alice.ManaPool.Total);
        Assert.Equal(new int?[] { 2 }, Waiting(game));
    }

    [Fact]
    public async Task TwoPricesWaitForThreeSourcesInTheGameAndInAForkOfAFork()
    {
        using var game = CastWithTargetsInAGameTests.Table(4);
        game.SetTurn(game.Alice);
        PlaceWatcher(game, AnyCast(TriggerPlayer.APlayer));
        PlaceWatcher(game, AnyCast(TriggerPlayer.APlayer));
        game.Place(game.Bob, DefinitionBuild.Build(WatcherDefinition(AnyCast(TriggerPlayer.AnOpponent)), game.Bob));
        await CastFixture(game, "{4}{R}", "4R");
        await CastFixture(game, "{R}", "R");
        var first = SandboxGame.From(game.Players, new GameRandom(19), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.True(first.State.IsComplete);
        var second = SandboxGame.From(first.Game.Players, new GameRandom(19), _ => new ScriptedAgent { PlainAnswers = true },
            first.Game.Services.Stack, first.Game.Services.TurnState, first.Game.Services.Cards);
        Assert.True(second.State.IsComplete);
        Assert.Equal(new int?[] { 1, 1, 1, 5, 5, 5 }, Waiting(game).Order());
        using (second.UncheckedDriver.Open()) await second.UncheckedDriver.PriorityRoundAsync();
        await game.ResolveAsync();
        int[] resolved = [32, 26, 20, 20];
        Assert.Equal(resolved, game.Players.Select(player => player.LifeTotal));
        Assert.Equal(resolved, second.Game.Players.Select(player => player.LifeTotal));
        Assert.All(first.Game.Players, player => Assert.Equal(20, player.LifeTotal));
    }
}
