using System.Collections.Frozen;
using System.Collections.Immutable;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>An event whose entire record type routes through the watched product (CR 603.2, 603.10).
/// The node family in the row's file reads and prints its head.</summary>
internal abstract class WatchedTriggerEventRow : TriggerEventRow
{
    internal abstract Type TriggerType { get; }
    internal abstract IEnumerable<TriggerDef> Examples { get; }
    internal virtual bool AllowsNonpermanentHost => false;

    // A fixed head such as "When you cycle this card" needs no host to print it back (CR 201.5).
    internal virtual string? PrintedReference(TriggerDef trigger) => null;

    // Name a constructor parameter only when SourceIn uses the writer's Self for it.
    internal virtual string? SourceReferenceParameter => null;

    // A constructor parameter that holds the printed words naming the host, such as "enchanted land".
    internal virtual string? HostReferenceParameter => null;

    internal abstract override string? SourceIn(TriggerDef trigger, DefinitionSourceWriter writer);
}

internal abstract class WatchedTriggerEventRow<TTrigger> : WatchedTriggerEventRow where TTrigger : TriggerDef
{
    internal sealed override Type TriggerType => typeof(TTrigger);
    internal sealed override bool Matches(TriggerDef trigger) => trigger is TTrigger;

    internal sealed override string? SourceIn(TriggerDef trigger, DefinitionSourceWriter writer) =>
        SourceIn((TTrigger)trigger, writer);

    protected abstract string? SourceIn(TTrigger trigger, DefinitionSourceWriter writer);
}

/// <summary>Validate discovered watched-only routes once. All other rows still use their existing match predicates.</summary>
internal sealed class WatchedEventRoutes(
    FrozenDictionary<Type, WatchedTriggerEventRow> local, ImmutableArray<TriggerEventRow> legacy,
    ImmutableArray<string> nonpermanentHeads)
{
    internal ImmutableArray<TriggerEventRow> Legacy => legacy;

    internal WatchedTriggerEventRow? For(TriggerDef trigger) => local.GetValueOrDefault(trigger.GetType());

    internal bool AllowsNonpermanentHost(ReadOnlySpan<char> body)
    {
        foreach (var prefix in nonpermanentHeads)
            if (body.StartsWith(prefix, StringComparison.Ordinal)) return true;
        return false;
    }

    internal static WatchedEventRoutes Build(ImmutableArray<TriggerEventRow> events, Grammar grammar)
    {
        var local = new Dictionary<Type, WatchedTriggerEventRow>();
        var nonpermanent = ImmutableArray.CreateBuilder<string>();
        foreach (var row in events.OfType<WatchedTriggerEventRow>())
        {
            if (!local.TryAdd(row.TriggerType, row))
                throw Ambiguous(local[row.TriggerType], row);

            var examples = row.Examples.ToArray();
            if (examples.Length == 0)
                throw new InvalidOperationException($"Event row '{row.Id}' has no example to print.");
            foreach (var trigger in examples)
            {
                if (trigger.GetType() != row.TriggerType)
                    throw new InvalidOperationException($"Event row '{row.Id}' supplied an example of type '{trigger.GetType().Name}'.");
                foreach (var other in events)
                    if (other != row && other.Matches(trigger)) throw Ambiguous(row, other);

                var head = CheckSpelling(row, trigger, grammar);
                if (row.AllowsNonpermanentHost) nonpermanent.Add(head + ", ");
            }
        }
        return new(local.ToFrozenDictionary(), [.. events.Where(row => row is not WatchedTriggerEventRow)],
            nonpermanent.ToImmutable());
    }

    private static string CheckSpelling(WatchedTriggerEventRow row, TriggerDef trigger, Grammar grammar)
    {
        var host = TriggeredLineFamily.Host(row.PrintedReference(trigger));
        var session = grammar.Start(host);
        try
        {
            var head = session.Render(NodeKind.Trigger, trigger);
            if (!string.IsNullOrWhiteSpace(head) && session.Read<TriggerDef>(NodeKind.Trigger, new Phrase(head)) == trigger
                && !string.IsNullOrWhiteSpace(row.SourceIn(trigger, new DefinitionSourceWriter(host.Name)))) return head;
        }
        catch (InvalidOperationException error)
        {
            throw new InvalidOperationException($"Event row '{row.Id}' cannot print '{row.TriggerType.Name}': {error.Message}", error);
        }

        throw new InvalidOperationException($"Event row '{row.Id}' cannot round-trip the head or write source for '{row.TriggerType.Name}'.");
    }

    private static InvalidOperationException Ambiguous(TriggerEventRow first, TriggerEventRow second) =>
        new($"Event rows '{first.Id}' and '{second.Id}' match one trigger.");
}
