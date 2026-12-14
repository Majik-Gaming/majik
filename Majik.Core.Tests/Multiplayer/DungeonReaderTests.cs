using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.Multiplayer.DungeonTestKit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>CR 309.7. What card abilities ask about completed dungeons, in real games of three
/// seats.</summary>
public sealed class DungeonReaderTests
{
    [Fact]
    public async Task CompletedDungeonsAreReadByAnyByNameAndByDifferentNames()
    {
        using var table = Table();
        var alice = table.Alice;
        Read(any: false, halls: false, crypt: false, different: 0);

        await CompleteCryptAsync(table, alice);
        Read(any: true, halls: false, crypt: true, different: 1);

        // The same dungeon again adds no different name.
        await CompleteCryptAsync(table, alice);
        Read(any: true, halls: false, crypt: true, different: 1);

        // A second name: the Undercity-quality dungeon.
        await VentureAsync(table, alice, VentureQuality.Undercity, times: 2);
        Read(any: true, halls: false, crypt: true, different: 2);
        Assert.True(DungeonConditions.Completed(alice, Deep));
        Assert.False(DungeonConditions.CompletedAny(table.Bob));

        void Read(bool any, bool halls, bool crypt, int different)
        {
            Assert.Equal(any, DungeonConditions.CompletedAny(alice));
            Assert.Equal(halls, DungeonConditions.Completed(alice, Halls));
            Assert.Equal(crypt, DungeonConditions.Completed(alice, Crypt));
            Assert.Equal(different, DungeonConditions.DifferentlyNamedCompleted(alice));
        }
    }

    /// <summary>CR 309.7 — "whenever you complete a dungeon" triggers once for each completion, by the
    /// state-based action or by venturing past the bottommost room (CR 701.49c), and only for its
    /// controller's.</summary>
    [Fact]
    public async Task CompletingADungeonTriggersOnceForItsOwner()
    {
        using var table = Table();
        var alices = 0;
        var carols = 0;
        OnCompletion(table, table.Alice, () => alices++);
        OnCompletion(table, table.Carol, () => carols++);

        await CompleteCryptAsync(table, table.Alice);
        Assert.Equal((1, 0), (alices, carols));

        // Three ventures in one resolution: the third completes the Crypt on the way past its bottom.
        table.Alice.Venture.SetOutsideTheGame([CryptDungeon()]);
        PushVenture(table, table.Alice, times: 3);
        await table.ResolveAsync();
        Assert.Equal((2, 0), (alices, carols));

        await CompleteCryptAsync(table, table.Bob);
        Assert.Equal((2, 0), (alices, carols));
    }

    /// <summary>CR 800.4a — a dungeon that leaves with its owner is not completed.</summary>
    [Fact]
    public async Task ADepartingPlayersDungeonCompletesNothing()
    {
        using var table = Table();
        var completed = table.Record<Majik.Core.Events.DungeonCompletedEvent>();
        var alices = 0;
        OnCompletion(table, table.Alice, () => alices++);
        await VentureAsync(table, table.Bob);
        Assert.NotNull(table.Bob.Venture.Current);

        table.Game.Leave(table.Bob, LeaveReason.Conceded);
        await table.ResolveAsync();

        Assert.Empty(completed);
        Assert.Equal(0, alices);
        Assert.False(DungeonConditions.CompletedAny(table.Bob));
    }

    /// <summary>"Gets +3/+0 as long as you've completed a dungeon": on as soon as the dungeon is
    /// completed, and its controller's, whoever that is (CR 109.5).</summary>
    [Fact]
    public async Task AStaticReaderFollowsTheCompletionAndTheController()
    {
        using var table = Table();
        var gargoyle = table.Place(table.Alice, new Creature("Gargoyle", "{2}{W}", 2, 2));
        table.Services.Effects.Register(new CompletedBonus(gargoyle));
        Assert.Equal(2, gargoyle.Power);

        // The Undercity-quality dungeon: no room of it targets the Gargoyle.
        await VentureAsync(table, table.Alice, VentureQuality.Undercity, times: 2);
        Assert.Equal([Deep], table.Alice.Venture.Completed);
        Assert.Equal(5, gargoyle.Power);

        gargoyle.ChangeController(table.Bob);
        Assert.Equal(2, gargoyle.Power);
        gargoyle.ChangeController(table.Alice);
        Assert.Equal(5, gargoyle.Power);
    }

    /// <summary>A copy of the game keeps the completed list and triggers on its own completions
    /// only.</summary>
    [Fact]
    public async Task ACopyOfTheGameKeepsWhatWasCompleted()
    {
        using var table = Table();
        await CompleteCryptAsync(table, table.Alice);

        var fork = Majik.Core.Simulation.SandboxGame.From(table.Players, new Majik.Core.Random.GameRandom(1),
            _ => new Majik.Core.Players.Agents.ScriptedAgent { PlainAnswers = true });

        var alice = fork.State.PlayerFor(table.Alice);
        Assert.True(DungeonConditions.Completed(alice, Crypt));
        Assert.Equal(1, DungeonConditions.DifferentlyNamedCompleted(alice));
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    // The Crypt has no branch, and with no creature to target its bottom room's ability is removed
    // (CR 603.3d), so the check completes it at once (CR 704.5t).
    private static TestGame Table() => ThreeSeats(CryptDungeon(), DeepDungeon());

    private static async Task CompleteCryptAsync(TestGame table, Player player)
    {
        var before = player.Venture.Completed.Count;
        await VentureAsync(table, player, times: 2);
        Assert.Equal(before + 1, player.Venture.Completed.Count);
    }

    private static void OnCompletion(TestGame table, Player controller, Action act) =>
        table.Services.Triggers.RegisterTriggeredAbility(new TriggeredAbility(
            table.Place(controller, new Enchantment($"{controller.Name}'s Crawler", "{2}")), controller,
            new DungeonCompletedCondition(), effects: [new Effect("Completed", act)]));

    private sealed class CompletedBonus(Permanent source) : StaticAbilityEffect
    {
        public override Layer Layer => Layer.PT_Modify;
        public override Permanent Source => source;
        public override bool AppliesTo(Creature creature) =>
            ReferenceEquals(creature, source) && creature.Controller is { } player
            && DungeonConditions.CompletedAny(player);
        public override void Apply(CreatureCharacteristics chars) => chars.Power += 3;
    }
}
