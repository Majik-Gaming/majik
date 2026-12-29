using System.Reflection;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Api.Tests.DoneRecords;

internal interface IConstructedLineComparison
{
    int Order => 100;
    void Compare(ConstructedLineBuild build, ConstructedLineReport report);
    void Finish(ConstructedLineReport report) { }
}

internal sealed class ConstructedLineComparison(IConstructedLineComparison check)
{
    internal string Name { get; } = check.GetType().FullName!;
    internal int ClaimedLines { get; set; }

    internal static ConstructedLineComparison[] Discover()
    {
        var types = typeof(IConstructedLineComparison).Assembly.GetTypes();
        // A comparison that loses the interface still compiles, and would leave the guard in silence.
        var lost = types.Where(type => type != typeof(ConstructedLineComparison)
            && !typeof(IConstructedLineComparison).IsAssignableFrom(type)
            && type.GetMethod(nameof(IConstructedLineComparison.Compare),
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                [typeof(ConstructedLineBuild), typeof(ConstructedLineReport)]) is not null)
            .Select(type => type.FullName).ToArray();
        Assert.True(lost.Length == 0,
            $"{string.Join(", ", lost)} must implement {nameof(IConstructedLineComparison)}, or no guard runs it");
        return types
            .Where(type => type != typeof(IConstructedLineComparison) && typeof(IConstructedLineComparison).IsAssignableFrom(type))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .Select(type =>
            {
                Assert.True(type.IsClass && !type.IsAbstract && !type.ContainsGenericParameters
                    && type.GetConstructor(Type.EmptyTypes) is not null,
                    $"{type.FullName} must be a concrete comparison with a public parameterless constructor");
                return new ConstructedLineComparison((IConstructedLineComparison)Activator.CreateInstance(type)!);
            })
            .OrderBy(comparison => comparison.Order).ThenBy(comparison => comparison.Name, StringComparer.Ordinal).ToArray();
    }

    private int Order => check.Order;

    internal void Compare(ConstructedLineBuild build, ConstructedLineReport report) => check.Compare(build, report);

    internal void Finish(ConstructedLineReport report, bool wholePool)
    {
        if (wholePool) Assert.True(ClaimedLines > 0, $"{Name} compared no printed lines");
        check.Finish(report);
    }
}

internal sealed class ConstructedLineBuild(CardEntity row, CardEntity canonical, Card card, Player seat, string route,
    CardRecord? embeddedRecord, CardRecord? changedRecord, List<string> problems)
{
    private Dictionary<int, ConstructedLineComparison>? _claims;
    private ConstructedLineComparison _comparison = null!;

    internal CardEntity Row { get; } = row;
    internal CardEntity Canonical { get; } = canonical;
    internal Card Card { get; } = card;
    internal Player Seat { get; } = seat;
    internal string Route { get; } = route;
    internal CardRecord? EmbeddedRecord { get; } = embeddedRecord;
    // The freshly derived record, when it differs from the embedded record.
    internal CardRecord? ChangedRecord { get; } = changedRecord;
    internal CardRecord? PrimaryRecord => ChangedRecord ?? EmbeddedRecord;
    internal HashSet<IAbility> Consumed { get; } = new(ReferenceEqualityComparer.Instance);
    internal List<ReplayLine> Replay { get; } = [];
    internal HashSet<int> UncheckedFaces { get; } = [];

    internal void Run(ConstructedLineComparison comparison, ConstructedLineReport report)
    {
        _comparison = comparison;
        comparison.Compare(this, report);
    }

    /// <summary>Whether a comparison has already claimed <paramref name="line"/> (one claim for each line).</summary>
    internal bool IsClaimed(int line) => _claims is not null && _claims.ContainsKey(line);

    /// <summary>A comparison that cannot compare <paramref name="line"/> says so here. A later comparison may still
    /// claim the line: only what stays unclaimed is counted, when the build is done (<see cref="Flush"/>).</summary>
    internal void NotCompared(int line, string kind) => (_notCompared ??= []).Add((line, kind));

    internal bool IsNotCompared(int line) => _notCompared?.Exists(entry => entry.Line == line) == true;

    internal void Flush(ConstructedLineReport report)
    {
        if (_notCompared is null) return;
        foreach (var (line, kind) in _notCompared)
            if (!IsClaimed(line)) report.CountNotCompared(kind);
        _notCompared = null;
    }

    private List<(int Line, string Kind)>? _notCompared;

    internal void Claim(int line)
    {
        _claims ??= [];
        if (_claims.TryGetValue(line, out var previous))
        {
            if (previous != _comparison)
                problems.Add($"{Row.Name} ({Route}) line {line}: both {previous.Name} and {_comparison.Name} claim this line");
            return;
        }
        _claims.Add(line, _comparison);
        _comparison.ClaimedLines++;
    }
}

internal sealed class ConstructedLineReport
{
    internal List<string> Problems { get; } = [];
    internal SortedDictionary<string, int> Compared { get; } = new(StringComparer.Ordinal);
    internal SortedDictionary<string, int> NotCompared { get; } = new(StringComparer.Ordinal);
    internal List<string> Summaries { get; } = [];
    internal int CheckedActivations { get; set; }

    internal void CountCompared(string kind, int count = 1) => Compared[kind] = Compared.GetValueOrDefault(kind) + count;
    internal void CountNotCompared(string kind, int count = 1) => NotCompared[kind] = NotCompared.GetValueOrDefault(kind) + count;
}
