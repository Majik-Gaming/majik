using System.Collections.Frozen;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DepartureCases(
    IReadOnlyDictionary<string, (NamedDeparture Entry, string Origin)> named,
    IReadOnlyList<DepartureCase.LineRule> rules)
{
    private static readonly Lazy<DepartureCases> Found = new(() => Resolve(
        DefinitionCases.Instantiate<DepartureCase>(typeof(DepartureCase).Assembly.GetTypes().Where(type =>
            type is { IsClass: true, IsAbstract: false } && typeof(DepartureCase).IsAssignableFrom(type)
            && DefinitionCases.Outermost(type) != typeof(DepartureCaseTests)))));

    internal static DepartureCases All => Found.Value;

    internal static DepartureCases Resolve(IEnumerable<DepartureCase> cases)
    {
        var entries = new List<(NamedDeparture Entry, string Origin)>();
        var rules = new List<DepartureCase.LineRule>();
        foreach (var found in cases.OrderBy(Origin, StringComparer.Ordinal))
        {
            switch (found)
            {
                case DepartureCase.Named names:
                    entries.AddRange(names.Faces().Select(entry => (entry, Origin(found))));
                    break;
                case DepartureCase.LineRule rule:
                    rules.Add(rule);
                    break;
                default:
                    throw new InvalidOperationException($"{Origin(found)}: derive from DepartureCase.Named or DepartureCase.LineRule");
            }
        }

        var groups = entries.GroupBy(item => item.Entry.Face, StringComparer.Ordinal).ToArray();
        foreach (var group in groups.OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            var claims = group.ToArray();
            if (claims.Length > 1)
                throw new InvalidOperationException($"{group.Key}: named twice by {string.Join(" and ", claims.Select(item => item.Origin))}");
        }

        return new DepartureCases(groups.ToFrozenDictionary(group => group.Key, group => group.Single(), StringComparer.Ordinal), rules);
    }

    internal DepartureExpectation For(string face, string? oracle)
    {
        named.TryGetValue(face, out var declaration);
        var firings = default(DepartureFirings);
        List<string>? origins = null;
        string? selfDeparture = null;
        foreach (var line in (oracle ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            string? claimedBy = null;
            foreach (var rule in rules)
            {
                if (rule.Match(face, line) is not { } contribution) continue;
                var origin = Origin(rule);
                if (claimedBy is not null)
                    throw new InvalidOperationException($"{face}: line '{line}' claimed by {claimedBy} and {origin}");
                if (declaration.Origin is { } namedBy)
                    throw new InvalidOperationException($"{face}: named by {namedBy} and line '{line}' claimed by {origin}");
                claimedBy = origin;
                (origins ??= []).Add(origin);
                firings += contribution;
            }

            if (declaration.Origin is not null || claimedBy is not null) continue;
            if (DepartureText.IsUnconditionalSelfLeave(face, line))
            {
                // CR 603.6c, 603.10a: an unconditional self-leave fires once for every destination.
                (origins ??= []).Add(nameof(DepartureText.IsUnconditionalSelfLeave));
                firings += new DepartureFirings(1, 1, 1);
            }
            else if (selfDeparture is null && DepartureText.IsSelfDeparture(face, line)) selfDeparture = line;
        }

        if (declaration.Origin is { } by)
            return new(declaration.Entry.Firings, by, declaration.Entry.GraveyardTiming, declaration.Entry.Unproved,
                declaration.Entry.GraveyardCard);
        if (origins is not null)
            return new(firings, string.Join(", ", origins.Distinct(StringComparer.Ordinal)));
        if (selfDeparture is not null)
            throw new InvalidOperationException($"{face}: no departure case for printed self-departure '{selfDeparture}'");
        return default;
    }

    private static string Origin(DepartureCase found) =>
        found.GetType().FullName!;
}
