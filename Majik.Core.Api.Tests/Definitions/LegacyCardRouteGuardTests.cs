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
    private const string NamedCode = "card name in engine code";
    private const string Saga = "named Saga binder";
    private const string Partial = "partial spell template";
    private const string ImplementedPartial = "implemented partial spell template";
    private const string DeckPartial = "built-in deck partial spell template";
    private const string KeptTemplate = "preferred partial spell template";
    private const string UnchargedCost = "template with uncharged cost";
    private const string Exceptions = "Majik.Core.Api.Tests/Definitions/old-card-route-exceptions.tsv";
    private const string TextBinding = "text binder";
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
            var baseline = Ratchet.Base;
            var before = baseline is null ? null : SourceRoutes(baseline);
            var current = CurrentRoutes(Ratchet.Working, problems);
            var exceptions = ValidExceptions(current, repository, problems);
            if (before is not null)
            {
                current.RemoveWhere(entry => entry.Route == NamedCode && !before.Contains(entry) && OtherCardsPrint(entry.Name));
                problems.AddRange(Rises(current, before, exceptions));
            }

            var registered = current.Where(e => e.Route is Factory or JsonOnly or Inline)
                .ToLookup(e => e.Name, StringComparer.Ordinal);
            // Use the pool's admission flags to select the normal deck cohort. Also take every
            // old registration with a complete proof so a discrepancy in admission is visible.
            var candidates = repository.Search(null, implementedOnly: false, limit: int.MaxValue)
                .Where(row => row.IsImplemented || HasCompleteProof(row, registered)).ToList();
            var playable = 0;
            var builtRoutes = new Dictionary<string, int>(StringComparer.Ordinal);
            var fromText = new List<string>();
            NamedDeckBuild.Visit(candidates, (row, canonical, built, _) =>
            {
                var admitted = CardPlayability.Of(built).IsPlayable;
                if (!admitted) return;
                playable++;
                var route = ConstructionAudit.Current!.RouteOf(built);
                builtRoutes[route] = builtRoutes.GetValueOrDefault(route) + 1;
                if (route == TextBinding) fromText.Add(canonical.Name);
                problems.AddRange(AdmissionProblems(row.Name, route, admitted, OwnNames(row).SelectMany(name => registered[name])));
            });
            if (before is not null)
                problems.AddRange(NewFromText(fromText, Ratchet.ChangesFromBase(Records).Select(change => change.Path), before, baseline!));

            counts = [before is null ? "- NOT compared with a merge base (MAJIK_RATCHET_BASE=none)" : "- Compared by name with the merge base",
                .. RouteNames.Select(route => $"- {route}: {current.Count(e => e.Route == route)}"),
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
        return OwnNames(row).Any(registered.Contains)
            && CardRecords.Judge(canonical, CardRecords.All.GetValueOrDefault(canonical.Name)) is null;
    }

    // CR 709.3, 712.8: a face or half can have a registration of its own. A face that shares its name with another card
    // answers for that card.
    private static IEnumerable<string> OwnNames(CardEntity row)
    {
        var canonical = row.CanonicalRow ?? row;
        return canonical.Faces.Select(face => face.Name)
            .Where(name => EmbeddedCardRepository.Shared.GetByName(name)?.Name == canonical.Name)
            .Append(row.Name).Append(canonical.Name).Distinct(StringComparer.Ordinal);
    }

    /// <summary>The playable cards built by the text binders that the merge base refused. Its engine doesn't run here, so its
    /// done records answer for it: without a complete record, or on the list of spells read in part, a card was refused.</summary>
    private static IEnumerable<string> NewFromText(
        IEnumerable<string> names, IEnumerable<string> changedRecords, HashSet<Entry> before, Ratchet.ITree baseline)
    {
        var changed = changedRecords.ToHashSet(StringComparer.Ordinal);
        foreach (var name in names.Distinct(StringComparer.Ordinal))
        {
            var record = $"{Records}/{CardRecords.FileName(name)}";
            if (before.Contains(new(Partial, name))
                || changed.Contains(record) && !(baseline.Read(record) is { } text && CardRecords.Parse(text).Lines.All(line => line.IsProved)))
                yield return $"{name} becomes playable through the shared text binding. {Repair}, and give it its generated definition.";
        }
    }

    private static IEnumerable<string> AdmissionProblems(string name, string route, bool admitted, IEnumerable<Entry> registrations)
    {
        if (!admitted) yield break;
        foreach (var entry in registrations.Distinct())
            yield return $"{name} is playable with an old {entry.Route} registration. Please give it its generated definition or hold it with a reason.";
        if (route is not ("definition" or TextBinding))
            yield return $"{name} is playable through {route}. Please give it its generated definition or hold it with a reason.";
    }

    private static IReadOnlyList<string> Rises(
        HashSet<Entry> current, HashSet<Entry> baseline, HashSet<Entry> exceptions)
    {
        static Dictionary<string, int> Counts(IEnumerable<Entry> entries) =>
            entries.ToDictionary(e => $"{e.Route}: {e.Name}", _ => 1, StringComparer.Ordinal);

        // No general-purpose growth allowance can exempt a route. The exception must name
        // the exact unread line, and the separate admission check applies even to exceptions.
        return [.. current.Except(exceptions).GroupBy(entry => entry.Route).OrderBy(group => group.Key, StringComparer.Ordinal)
            .SelectMany(group => Ratchet.Compare("old card routes", Counts(group), Counts(baseline), [], repair: RepairOf(group.Key)))];
    }

    private static string RepairOf(string route) => route switch
    {
        JsonOnly => $"A data file in {Cards} builds the card, because no factory does. Delete that file together with a removed factory. {Repair}.",
        NamedCode => $"The engine may not single out a card by its name. {Repair}. A file that only refuses or lists cards goes into "
            + $"{nameof(NamesWithoutARoute)} of this guard.",
        _ => $"{Repair}, or record the exact unread printed line and its open item in {Exceptions}.",
    };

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
        // Under another name: a reader can leave the names of an old route to it, and the exception would never end.
        var renamed = new RenamedCard(card!).Row;
        var numbers = printed.Select(line => line.Number).ToHashSet();
        if (PrintedLines.Of(renamed).Where(line => numbers.Contains(line.Number)).All(line => IsReadByDefinition(renamed, line)))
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

    private static HashSet<Entry> CurrentRoutes(Ratchet.ITree tree, List<string> problems)
    {
        var routes = new HashSet<Entry>();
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
        // This change is the next one's base, and a base is read from its source.
        var source = SourceRoutes(tree);
        problems.AddRange(routes.Except(source).Select(entry => $"{entry.Route}: {entry.Name} is compiled, and this guard doesn't find it in the "
            + "source, so the next change would have nothing to compare with. Write the name out, in the route's own file or folder."));
        routes.UnionWith(source);
        return routes;
    }

    private static void AddNames(HashSet<Entry> routes, string route, IEnumerable<string> names) =>
        routes.UnionWith(names.Select(name => new Entry(route, name)));

    private static readonly string[] RouteNames =
    [
        Factory, CompiledDefinition, Json, JsonOnly, Inline, Saga, NamedCode,
        Partial, ImplementedPartial, DeckPartial, KeptTemplate, UnchargedCost,
    ];
}
