using System.Reflection;
using System.Runtime.CompilerServices;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Xunit;
using Xunit.Sdk;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

/// <summary>
/// The second-effect games one slice delivered. Each slice adds a file of its own under <c>Games/</c>, found by
/// reflection. Every key declared is required: the declaration is apart from its game, so a game that goes
/// (its method, tag or row) fails the guard.
/// </summary>
internal interface ISecondEffectGames
{
    IEnumerable<SecondEffectGame> Games { get; }
}

/// <summary>Marks a test method that plays a declared second-effect game.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class SecondEffectCaseAttribute : Attribute;

/// <summary>A key, the cited operation that reads it, and the test row that plays it beside the helpers.</summary>
internal sealed record SecondEffectGame(ReadKey Key, string Card, string Citation, string Slot, object Node,
    Type Class, string Method, object[] Row, IReadOnlyList<string> Helpers, [CallerFilePath] string Source = "")
{
    internal string Test => $"{Class.Name}.{Method}";

    internal string File => Path.GetFileName(Source);
}

internal sealed record CaseEvidence(ReadKey Key, LineSlot Line, object Node, string Test,
    IReadOnlyList<string> Helpers, int Seats, bool Runs, bool HasRow, bool Tagged = true, string File = "");

internal sealed record MissingRead(ReadKey Key, int Cards, LineSlot First);

internal sealed record SecondEffectCheck(IReadOnlyList<string> Errors, IReadOnlySet<ReadKey> Covered)
{
    internal MissingRead[] Missing(IReadOnlyList<ReadSlot> slots) =>
        slots.Where(slot => slot.Playable && slot.Exclusion is null && !Covered.Contains(slot.Key))
            .GroupBy(slot => slot.Key)
            .Select(group => new MissingRead(group.Key, group.Select(slot => slot.Line.Card).Distinct(StringComparer.Ordinal).Count(),
                group.First().Line))
            .OrderByDescending(gap => gap.Cards).ThenBy(gap => gap.Key.Reader, StringComparer.Ordinal)
            .ThenBy(gap => gap.Key.ToString(), StringComparer.Ordinal)
            .ToArray();

    internal IEnumerable<string> Report(IReadOnlyList<ReadSlot> slots, IReadOnlyList<MissingRead> missing)
    {
        var readers = missing.Select(gap => gap.Key.Reader).Distinct(StringComparer.Ordinal).Count();
        var playable = slots.Where(slot => slot.Playable).Select(slot => slot.Line.Card).Distinct(StringComparer.Ordinal).Count();
        yield return $"{slots.Count} read slots, {playable} playable cards, {Covered.Count} covered keys, "
            + $"{missing.Count} missing keys across {readers} readers/routes.";
        yield return "Ten largest derived gaps by playable cards";
        foreach (var gap in missing.Where(gap => gap.Key.Time != ReadTime.Unknown).Take(10))
            yield return $"- {gap.Cards} cards — {gap.Key.Reader} / {gap.Key}.";
        yield return "Uncovered slots by playable cards at the largest gap (top 4 readers)";
        foreach (var line in Rank(missing.Where(gap => gap.Key.Time == ReadTime.Unknown), 4)) yield return line;
        yield return "Classified exclusions (read slots)";
        foreach (var exclusion in slots.Where(slot => slot.Exclusion is not null).GroupBy(slot => slot.Exclusion)
                     .OrderBy(group => group.Key, StringComparer.Ordinal))
            yield return $"- {exclusion.Key}: {exclusion.Count()}.";
    }

    private static IEnumerable<string> Rank(IEnumerable<MissingRead> missing, int count)
    {
        foreach (var family in missing.GroupBy(gap => gap.Key.Reader).Take(count))
        {
            var top = family.First();
            yield return $"- {family.Key} — {top.Cards} cards at {top.Key} ({family.Count()} keys).";
        }
    }
}

internal static class SecondEffectEvidence
{
    private static readonly Lazy<MethodInfo[]> TaggedGames = new(() => SecondEffectReads.TestTypes
        .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        .Where(method => method.IsDefined(typeof(SecondEffectCaseAttribute)))
        .ToArray());

    internal static IReadOnlyList<SecondEffectGame> Declared { get; } =
    [
        .. SecondEffectReads.TestTypes
            .Where(type => type is { IsAbstract: false, IsInterface: false } && typeof(ISecondEffectGames).IsAssignableFrom(type))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .SelectMany(type => ((ISecondEffectGames)Activator.CreateInstance(type)!).Games),
    ];

    internal static IReadOnlyList<ReadKey> Required { get; } = [.. Declared.Select(game => game.Key).Distinct()];

    internal static IEnumerable<CaseEvidence> Discover(IEnumerable<SecondEffectGame> games)
    {
        foreach (var game in games)
        {
            var method = game.Class.GetMethod(game.Method)
                ?? throw new InvalidOperationException($"{game.Key.Reader} {game.Key}, declared in {game.File}: no public {game.Test}");
            var (real, _) = FamilyRegistry.IsRealGame(game.Test);
            var rows = method.GetCustomAttributes<DataAttribute>().Where(data => data.Skip is null)
                .SelectMany(data => data.GetData(method));
            var arity = method.GetParameters().Length;
            var hasRow = method.IsDefined(typeof(TheoryAttribute))
                ? rows.Count(row => row.Length == arity && row.SequenceEqual(game.Row)) == 1
                : arity == 0 && game.Row.Length == 0;
            yield return new(game.Key, new(game.Card, -1, 0, LineSection.None, game.Citation, game.Slot), game.Node,
                game.Test, game.Helpers, 2, real, hasRow, method.IsDefined(typeof(SecondEffectCaseAttribute)), game.File);
        }
    }

    // The other direction: a tagged game that no file declares would stop being required without anyone seeing.
    internal static IEnumerable<string> Undeclared(IReadOnlyList<SecondEffectGame> games) =>
        from method in TaggedGames.Value
        where !games.Any(game => game.Class == method.DeclaringType && game.Method == method.Name)
        select $"{method.DeclaringType!.Name}.{method.Name}: tagged [SecondEffectCase], but no ISecondEffectGames file declares it";

    internal static SecondEffectCheck Check(IReadOnlyList<ReadSlot> slots, IEnumerable<CaseEvidence> evidence,
        IReadOnlyList<ReadKey> required, Func<CaseEvidence, bool> isPlayable)
    {
        var errors = new List<string>();
        var known = slots.Where(slot => slot.Exclusion is null && slot.Key.Property != "uncovered")
            .ToLookup(slot => Occurrence(slot.Line));
        var covered = new HashSet<ReadKey>();
        var all = evidence.ToArray();
        foreach (var cases in all.GroupBy(row => row.Key))
        {
            var row = cases.First();
            var occurrence = Occurrence(row.Line);
            var reads = known[occurrence].Where(slot => slot.Key == row.Key).ToArray();
            var problem = cases.Skip(1).Any() ? "duplicate case"
                : !row.Tagged ? "its game has no [SecondEffectCase] tag"
                : !row.Runs ? "skipped or has no real game"
                : !row.HasRow ? "empty or ambiguous game row"
                : row.Helpers.Count == 0 ? "no helper"
                : reads.Length == 0 && known.Contains(occurrence) ? "wrong role, property or read time"
                : !reads.Any(slot => slot.Playable && Equals(slot.Node, row.Node)) ? "stale occurrence or operation"
                : !isPlayable(row) ? "case or helper fails strict admission"
                : null;
            if (problem is null) covered.Add(row.Key);
            else errors.Add($"{row.Key.Reader} {row.Key} at {row.Test}, declared in {row.File}: {problem}");
        }

        foreach (var key in required.Distinct().Where(key => !covered.Contains(key)))
        {
            var files = string.Join(", ", all.Where(row => row.Key == key).Select(row => row.File).Distinct());
            errors.Add($"{key.Reader} {key}: missing second-effect game"
                + (files.Length == 0 ? "" : $", declared in {files}"));
        }

        return new(errors, covered);
    }

    private static (string Card, string Citation, string Path) Occurrence(LineSlot line) =>
        (line.Card, line.Citation, line.Path);

    internal static bool IsPlayableArrangement(CaseEvidence row)
    {
        var repo = EmbeddedCardRepository.Shared;
        var names = row.Helpers.Prepend(row.Line.Card).Distinct(StringComparer.Ordinal).ToArray();
        return names.All(name => repo.GetByName(name) is { IsAnotherPrinting: false } card && card.Name == name
                && CardRecords.Judge(card, CardRecords.All.GetValueOrDefault(name)) is null)
            && CardPlayability.RefusedIn(names, repo, row.Seats).Count == 0;
    }
}
