using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Project item 362469204: one fixture object plays the rows of an event or an instruction one after another, more
/// than 100,000 of them, so what it remembers of a game (<see cref="PerGame{T}"/>) must not hold the game. 28 fields did, and
/// with the rows of #7467 the trigger product's CI job ran out of memory and of time.</summary>
[Trait("Category", "Guard")]
public sealed class FinishedGamesAreLetGoGuardTests
{
    // A held fixture keeps every game. Something else, a thread's last context, may still hold the last one or two.
    private const int GamesEach = 4;

    [Fact]
    public async Task NoEventAndNoInstructionHoldsTheGamesItPlayed()
    {
        var candidates = TriggerProductGame.Candidates().ToArray();
        // Every wording and every head: another one can take another field of the same fixture.
        var pairs = candidates.GroupBy(pair => (pair.Instruction.Id, pair.Words)).Select(APlayedPair)
            .Concat(candidates.GroupBy(pair => (pair.Event.Id, pair.Head)).Select(APlayedPair))
            .OfType<(TriggerEventGame Event, TriggerInstructionGame Instruction, string Head, string Words)>()
            .Distinct().ToArray();
        Assert.NotEmpty(pairs);

        var played = new List<(string Pair, WeakReference[] Games)>();
        foreach (var pair in pairs)
        {
            var games = new WeakReference[GamesEach];
            for (var i = 0; i < games.Length; i++) games[i] = await Play(pair);
            played.Add(($"{pair.Event.Id}/{pair.Instruction.Id}: {pair.Head}, {pair.Words}", games));
        }
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);

        var held = played.Where(row => row.Games.All(game => game.IsAlive)).Select(row => row.Pair).ToArray();
        Assert.True(held.Length == 0, "A fixture of these pairs still holds the games it has played. Remember what belongs to a "
            + $"game in a PerGame<T>, not in a dictionary or a field:{Environment.NewLine}{string.Join(Environment.NewLine, held)}");
    }

    // The fixtures of a card's whole line (TriggeredEffects) have no product to play here, so their fields are read.
    [Fact]
    public void NoFixtureKeepsACollectionOfGames()
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.DeclaredOnly;
        var fields = typeof(FinishedGamesAreLetGoGuardTests).Assembly.GetTypes()
            .Where(type => type.GetCustomAttribute<CompilerGeneratedAttribute>() is null)
            .SelectMany(type => type.GetFields(all))
            .Where(field => HoldsGames(field.FieldType))
            .Select(field => $"{field.DeclaringType!.Name}.{field.Name}").ToArray();

        Assert.True(fields.Length == 0, $"These fields hold every game they have seen; make each a PerGame<T>: {string.Join(", ", fields)}");
        Assert.True(HoldsGames(typeof(Dictionary<TestGame, int>)) && HoldsGames(typeof(HashSet<TestGame>)));
        Assert.False(HoldsGames(typeof(ConditionalWeakTable<TestGame, object>)) || HoldsGames(typeof(Func<TestGame, int>)));
    }

    private static bool HoldsGames(Type kind) => kind.IsGenericType && typeof(IEnumerable).IsAssignableFrom(kind)
        && kind.GetGenericTypeDefinition() != typeof(ConditionalWeakTable<,>)
        && kind.GetGenericArguments().Contains(typeof(TestGame));

    private static (TriggerEventGame, TriggerInstructionGame, string, string)? APlayedPair<TKey>(
        IGrouping<TKey, (TriggerEventGame Event, TriggerInstructionGame Instruction, string Head, string Words)> pairs)
    {
        foreach (var pair in pairs)
            if (TriggerProductGame.Allowed(pair.Head, pair.Words)) return pair;
        return null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> Play(
        (TriggerEventGame Event, TriggerInstructionGame Instruction, string Head, string Words) pair)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library));
        await TriggerProductGame.Play(game, game.Alice, game.Alice, pair.Event, pair.Head, pair.Instruction, pair.Words);
        return new WeakReference(game);
    }
}
