using System.Globalization;
using System.Reflection;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardData.SpellTemplates;
using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>Keep the hand-written construction routes shrinking by name and keep them out of playable decks.</summary>
[Trait("Category", "Guard")]
public sealed partial class LegacyCardRouteGuardTests(ITestOutputHelper output)
{
    private const string Factory = "factory";
    private const string CompiledDefinition = "hand-authored definition";
    private const string Json = "legacy JSON";
    private const string JsonOnly = "JSON-only factory";
    private const string Inline = "inline factory";
    private const string NamedBinder = "card name in binder";
    private const string NamedTemplate = "card name in spell template";
    private const string Saga = "named Saga binder";
    private const string Partial = "partial spell template";
    private const string ImplementedPartial = "implemented partial spell template";
    private const string DeckPartial = "built-in deck partial spell template";
    private const string KeptTemplate = "preferred partial spell template";
    private const string UnchargedCost = "template with uncharged cost";
    private const string Exceptions = "Majik.Core.Api.Tests/Definitions/old-card-route-exceptions.tsv";
    private const string Repair = "For this card, add or extend a line family";

    private readonly record struct Entry(string Route, string Name);
    private sealed record ExceptionRow(Entry Entry, string Text, string Item);

    [Fact]
    public async Task OldRoutesOnlyLoseNamesAndNeverAdmitPlayableCards()
    {
        var problems = new List<string>();
        string[] counts = [];
        var bytes = await AllocationMeasurement.ObserveProcessBytesAsync(() =>
        {
            var repository = EmbeddedCardRepository.Shared;
            var current = CurrentRoutes(Ratchet.Working);
            var exceptions = ValidExceptions(current, repository, problems);
            if (Ratchet.Base is { } baseline)
                problems.AddRange(Rises(current, SourceRoutes(baseline), exceptions));

            var registered = current.Where(e => e.Route is Factory or JsonOnly or Inline or NamedBinder or NamedTemplate)
                .ToLookup(e => e.Name, StringComparer.Ordinal);
            // Use the pool's admission flags to select the normal deck cohort. Also take every
            // old registration with a complete proof so a discrepancy in admission is visible.
            var candidates = repository.Search(null, implementedOnly: false, limit: int.MaxValue)
                .Where(row => row.IsImplemented || HasCompleteProof(row, registered)).ToList();
            var playable = 0;
            var builtRoutes = new Dictionary<string, int>(StringComparer.Ordinal);
            NamedDeckBuild.Visit(candidates, (row, canonical, built, _) =>
            {
                var admitted = CardPlayability.Of(built).IsPlayable;
                if (!admitted) return;
                playable++;
                var route = ConstructionAudit.Current!.RouteOf(built);
                builtRoutes[route] = builtRoutes.GetValueOrDefault(route) + 1;
                problems.AddRange(AdmissionProblems(row.Name, route, admitted,
                    registered[row.Name].Concat(row == canonical ? [] : registered[canonical.Name])));
            });

            counts = [.. RouteNames.Select(route => $"- {route}: {current.Count(e => e.Route == route)}"),
                $"- Playable pool rows built in a deck: {playable}",
                .. builtRoutes.OrderBy(o => o.Key, StringComparer.Ordinal)
                    .Select(o => $"- Playable via {o.Key}: {o.Value}")];
            Assert.True(playable > 0, "the audit must build the playable pool");
            return Task.CompletedTask;
        });

        var report = "### Older card routes\n" + string.Join('\n', counts) + "\n";
        output.WriteLine(report);
        output.WriteLine($"Observed process allocation: {bytes.ToString(CultureInfo.InvariantCulture)} bytes");
        if (Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") is { Length: > 0 } summary)
            File.AppendAllText(summary, report + "\n");
        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    private static bool HasCompleteProof(CardEntity row, ILookup<string, Entry> registered)
    {
        var canonical = row.CanonicalRow ?? row;
        return (registered.Contains(row.Name) || registered.Contains(canonical.Name))
            && CardRecords.Judge(canonical, CardRecords.All.GetValueOrDefault(canonical.Name)) is null;
    }

    private static IEnumerable<string> AdmissionProblems(string name, string route, bool admitted, IEnumerable<Entry> registrations)
    {
        if (!admitted) yield break;
        foreach (var entry in registrations.Distinct())
            yield return $"{name} is playable with an old {entry.Route} registration. Please give it its generated definition or hold it with a reason.";
        if (route is not ("definition" or "text binder"))
            yield return $"{name} is playable through {route}. Please give it its generated definition or hold it with a reason.";
    }

    private static IReadOnlyList<string> Rises(
        HashSet<Entry> current, HashSet<Entry> baseline, HashSet<Entry> exceptions)
    {
        static Dictionary<string, int> Counts(IEnumerable<Entry> entries) =>
            entries.ToDictionary(e => $"{e.Route}: {e.Name}", _ => 1, StringComparer.Ordinal);

        // No general-purpose growth allowance can exempt a route. The exception must name
        // the exact unread line, and the separate admission check applies even to exceptions.
        return Ratchet.Compare("old card routes", Counts(current.Except(exceptions)), Counts(baseline), [],
            repair: $"{Repair}, or record the exact unread printed line and its open item in {Exceptions}.");
    }

    private static HashSet<Entry> ValidExceptions(HashSet<Entry> current, ICardRepository repository, List<string> problems)
    {
        var valid = new HashSet<Entry>();
        var listed = new HashSet<Entry>();
        foreach (var fields in Ratchet.Rows(Ratchet.Working.Read(Exceptions)))
        {
            if (fields is not [var route, var name, var text, var item] || !RouteNames.Contains(route)
                || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(text) || !ProjectItem(item))
            {
                problems.Add($"{Exceptions} requires an old route, card name, exact printed line and open Majik item: {string.Join(" | ", fields)}");
                continue;
            }
            var entry = new Entry(route, name);
            if (!listed.Add(entry) || !current.Contains(entry))
                problems.Add($"{route}: {name} has a duplicate exception or no longer uses this route. Remove the row from {Exceptions}.");
            else if (ExceptionProblem(new(entry, text, item), repository.GetByName(name)) is { } problem)
                problems.Add(problem);
            else
                valid.Add(entry);
        }
        return valid;
    }

    private static bool ProjectItem(string item)
    {
        const string prefix = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=";
        return item.StartsWith(prefix, StringComparison.Ordinal)
            && long.TryParse(item.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0;
    }

    private static string? ExceptionProblem(ExceptionRow exception, CardEntity? card)
    {
        var (entry, text, item) = exception;
        var printed = card?.Name == entry.Name
            ? PrintedLines.Of(card).Where(line => line.Number != 0 && line.Text == text).ToArray() : [];
        if (printed.Length == 0)
            return $"{entry.Name} never printed '{text}' as a rules line. Correct the wording or remove the exception ({item}).";
        if (printed.All(line => IsReadByDefinition(card!, line)))
            return $"{entry.Name}: '{text}' is now read by a definition family. Remove the exception and migrate the card ({item}).";
        return null;
    }

    private static bool IsReadByDefinition(CardEntity card, PrintedLine line)
    {
        // These layouts have section readers as well as (or in place of) whole-line families.
        if (card.Layout == "class") return ClassSectionSource.Lines(card, []).Count > 0;
        if (card.Layout == "leveler")
            return LevelerSections.Lines(card, [], DefinitionGenerator.ReadPermanentLine)
                .Any(read => read.Line == line.Number);

        return DefinitionGenerator.Readers.Any(reader =>
            reader.Read(card, line) is { } reading
            && DefinitionGenerator.DefineReading(card, line, reader, reading) is var def
            && (def.Abilities.Count > 0 || def.Spell is not null));
    }

    private static HashSet<Entry> CurrentRoutes(Ratchet.ITree tree)
    {
        var routes = ReadRoutes(tree, compiled: true);
        routes.UnionWith(GeneratedCardInventory.HandWrittenTypes
            .SelectMany(type => type.GetCustomAttributes<CardNameAttribute>(inherit: false)
                .Select(attribute => new Entry(type.Namespace == "Majik.Core.CardData.Defined"
                    ? CompiledDefinition : Factory, attribute.Name))));
        AddNames(routes, JsonOnly, NamedCardFactory.GeneratedJsonCardNames);
        AddNames(routes, Saga, SagaBinder.LegacyBodyNames);
        AddNames(routes, Partial, PartialTemplateBinds.UnimplementedNames);
        AddNames(routes, ImplementedPartial, PartialTemplateBinds.ImplementedCards.Keys);
        AddNames(routes, DeckPartial, PartialTemplateBinds.BuiltInDeckCards.Keys);
        AddNames(routes, KeptTemplate, PartialTemplateBinds.KeepingTheirTemplate);
        AddNames(routes, UnchargedCost, UnchargedAdditionalCosts.Cards.Keys);
        return routes;
    }

    private static void AddNames(HashSet<Entry> routes, string route, IEnumerable<string> names) =>
        routes.UnionWith(names.Select(name => new Entry(route, name)));

    private static readonly string[] RouteNames =
    [
        Factory, CompiledDefinition, Json, JsonOnly, Inline, Saga, NamedBinder, NamedTemplate,
        Partial, ImplementedPartial, DeckPartial, KeptTemplate, UnchargedCost,
    ];
}
