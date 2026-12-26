using System.Collections;
using Majik.Core.CardData;

namespace Majik.TestSupport;

/// <summary>
/// The cards a filtered run of the per-card guards plays: those
/// <c>tools/card-guards.sh</c> found in a diff. The script names a file, one
/// card name a line, in <see cref="Variable"/>. Unset, every method returns its
/// input, which is what CI runs: the filter refuses to run there.
/// </summary>
public sealed class CardFilter
{
    public const string Variable = "MAJIK_GUARD_CARDS";
    private const string ReleaseChecks = "MAJIK_RELEASE_COHORT_CHECKS";
    public const string NoMatchingCard = "release-cohort: no matching card";

    public static bool IsReleaseCheck => Environment.GetEnvironmentVariable(ReleaseChecks) == "1";

    public static CardFilter ForReleaseChecks()
    {
        if (!IsReleaseCheck) return Unfiltered;
        var filter = Current;
        return filter.IsActive ? filter : throw Refused($"{ReleaseChecks} requires the cohort's card list");
    }

    /// <summary>The suffix of the file <c>tools/card-guards.sh</c> writes beside its list.</summary>
    public const string ScriptMark = ".card-guards";

    private static readonly Lazy<CardFilter> FromEnvironment = new(() => Read(
        System.Environment.GetEnvironmentVariables().Cast<DictionaryEntry>()
            .ToDictionary(e => (string)e.Key, e => (string?)e.Value ?? "", StringComparer.OrdinalIgnoreCase)));

    private static readonly AsyncLocal<bool> Widened = new();

    private readonly IReadOnlySet<string>? _listed;

    private CardFilter() => Names = [];

    public CardFilter(IEnumerable<string> names)
    {
        Names = names.Distinct(StringComparer.Ordinal).ToList();
        _listed = Names.ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The filter of a run with no list.</summary>
    public static CardFilter Unfiltered { get; } = new();

    /// <summary>The filter of this process, read once; none inside <see cref="EveryCard"/>.</summary>
    public static CardFilter Current => Widened.Value ? Unfiltered : FromEnvironment.Value;

    /// <summary>The cohort runner's selection for a writer that preserves the other cards' rows.
    /// Ordinary guard filters still refuse a writer switch.</summary>
    public static CardFilter ForReleaseInventory()
    {
        var path = Environment.GetEnvironmentVariable("MAJIK_RELEASE_COHORT_CARDS");
        return path is null ? Current : Read(new Dictionary<string, string>
        {
            [Variable] = path,
            ["GITHUB_ACTIONS"] = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") ?? "",
        });
    }

    /// <summary>Until disposed, <see cref="Current"/> lists every card on this flow. For a guard that reads other
    /// tests' theory rows to judge the whole pool (their games, their tables): filtered rows would fail it.</summary>
    public static IDisposable EveryCard()
    {
        var before = Widened.Value;
        Widened.Value = true;
        return new Restore(before);
    }

    private sealed class Restore(bool before) : IDisposable
    {
        public void Dispose() => Widened.Value = before;
    }

    public bool IsActive => _listed is not null;

    public IReadOnlyList<string> Names { get; }

    /// <summary>Whether a run looks at this card: always, without a list.</summary>
    public bool Lists(string card) => _listed?.Contains(card) ?? true;

    /// <summary>The items of a listed card, in their order.</summary>
    public IReadOnlyList<T> Of<T>(IEnumerable<T> items, Func<T, string> cardOf) =>
        items.Where(item => Lists(cardOf(item))).ToList();

    /// <summary><see cref="Of"/>, or the first item when none is of a listed card: a theory with no row
    /// fails and a sweep of none proves nothing, so a family no changed card uses plays one card.</summary>
    public IReadOnlyList<T> OfOrFirst<T>(IEnumerable<T> items, Func<T, string> cardOf)
    {
        var all = items.ToList();
        var listed = Of(all, cardOf);
        return listed.Count > 0 || all.Count == 0 ? listed : [all[0]];
    }

    /// <summary>The filter the variables ask for. It throws, rather than run nothing or the wrong thing.</summary>
    public static CardFilter Read(IReadOnlyDictionary<string, string> environment)
    {
        if (!environment.TryGetValue(Variable, out var path)) return Unfiltered;

        if (environment.TryGetValue("GITHUB_ACTIONS", out var ci) && ci.Equals("true", StringComparison.OrdinalIgnoreCase))
            throw Refused("GITHUB_ACTIONS is true: CI runs every card");
        var writer = environment.Keys.FirstOrDefault(name => environment[name].Length > 0
            && (name.StartsWith("MAJIK_UPDATE_", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("MAJIK_REGEN_", StringComparison.OrdinalIgnoreCase)));
        if (writer is not null)
            throw Refused($"{writer} is set: a table written from a filtered run would lose the other cards' rows");
        if (!File.Exists(path))
            throw Refused($"there is no file {path}");
        // The script marks its own list. A variable set by hand, or left in a shell, fails instead of narrowing a run.
        if (!File.Exists(path + ScriptMark))
            throw Refused($"{path} is not a list of tools/card-guards.sh: unset the variable");

        var names = File.ReadAllLines(path).Where(line => !string.IsNullOrWhiteSpace(line)).ToList();
        if (names.Count == 0)
            throw Refused($"{path} has no card name");
        // Exact names only: the repository also answers to a face, an alias or another casing.
        var unknown = names.Where(name => EmbeddedCardRepository.Shared.GetByName(name)?.Name != name).ToList();
        if (unknown.Count > 0)
            throw Refused($"not in the card pool: {string.Join("; ", unknown)}");
        return new CardFilter(names);
    }

    private static InvalidOperationException Refused(string why) => new($"{Variable}: {why}");
}
