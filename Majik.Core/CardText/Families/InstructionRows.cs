using System.Collections.Frozen;
using System.Collections.Immutable;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

[Flags]
internal enum InstructionHost : byte { Spell = 1, Trigger = 2, Activation = 4 }

/// <summary>An existing trigger row opted into other hosts. A suffix can route an instruction that begins with a card name.</summary>
internal sealed record InstructionExposure(Type RecordType, InstructionHost Hosts, ImmutableArray<string> Prefixes,
    string? Suffix = null, ImmutableArray<Type> OtherRecords = default)
{
    internal bool TakesCountedTurnChange { get; init; }

    internal IEnumerable<Type> RecordTypes => OtherRecords.IsDefault ? [RecordType] : [RecordType, .. OtherRecords];
}

/// <summary>The shared instruction rows, indexed once for text and record lookups.</summary>
internal static class InstructionRows
{
    internal static ImmutableArray<TriggerInstructionRow> All { get; } =
        TriggeredLinePartition.Discover<TriggerInstructionRow>();

    private static readonly ImmutableArray<TriggerInstructionRow> Rows =
        [.. All.Where(row => row.Exposure is not null)];

    private static readonly FrozenDictionary<Type, TriggerInstructionRow> Records =
        Rows.SelectMany(row => row.Exposure!.RecordTypes.Select(type => (Type: type, Row: row)))
            .ToFrozenDictionary(entry => entry.Type, entry => entry.Row);

    private static readonly FrozenDictionary<char, ImmutableArray<TriggerInstructionRow>> Prefixes = Rows
        .SelectMany(row => row.Exposure!.Prefixes.Select(prefix => (Key: char.ToUpperInvariant(prefix[0]), Row: row)))
        .GroupBy(entry => entry.Key, entry => entry.Row)
        .ToFrozenDictionary(group => group.Key, group => group.Distinct().ToImmutableArray());

    private static readonly ImmutableArray<TriggerInstructionRow> Suffixes =
        [.. Rows.Where(row => row.Exposure!.Suffix is not null)];

    internal static IEnumerable<string> Partitions(InstructionHost host) =>
        Rows.Where(row => HasHost(row, host)).Select(row => row.Id);

    internal static bool MayRead(ReadOnlySpan<char> text, InstructionHost host)
    {
        if (text.IsEmpty) return false;
        if (Prefixes.TryGetValue(char.ToUpperInvariant(text[0]), out var prefix))
            foreach (var row in prefix)
                if (HasHost(row, host) && Starts(row, text)) return true;
        foreach (var row in Suffixes)
        {
            if (!HasHost(row, host)) continue;
            var suffix = row.Exposure!.Suffix;
            // An activation's printed timing can follow the instruction. A spell paragraph with
            // another clause after this suffix has no shared one-instruction reading.
            if (host == InstructionHost.Activation ? text.Contains(suffix, StringComparison.Ordinal)
                : text.TrimEnd('.').EndsWith(suffix, StringComparison.Ordinal)) return true;
            if (row.Exposure.TakesCountedTurnChange && CountedTurnChangeFamily.Candidate(text)) return true;
        }
        return false;
    }

    internal static EffectDef? Read(Phrase words, IGrammar grammar, InstructionHost host, TriggerOffer offers)
    {
        if (!MayRead(words.Text, host)) return null;
        var text = words.Text.AsSpan();
        var prefix = Prefixes.GetValueOrDefault(char.ToUpperInvariant(text[0]), []);
        EffectDef? found = null;
        IReadOnlyList<TargetSpec>? foundTargets = null;
        var start = grammar.Targets.Count;
        foreach (var row in prefix)
            if (Starts(row, text) && TryRead(row)) return null;
        foreach (var row in Suffixes)
            if (!prefix.Contains(row) && (text.EndsWith(row.Exposure!.Suffix, StringComparison.Ordinal)
                || row.Exposure.TakesCountedTurnChange && CountedTurnChangeFamily.Candidate(text)) && TryRead(row))
                return null;
        if (foundTargets is not null)
            for (var i = start; i < foundTargets.Count; i++) grammar.DeclareTarget(foundTargets[i]);
        return found;

        bool TryRead(TriggerInstructionRow row)
        {
            if (!HasHost(row, host)) return false;
            var trial = Grammar.Engine.Start(words.Card);
            if (start != 0) trial.UseTargets(grammar.Targets);
            var effect = row.ReadExposed(words, trial);
            if (effect is null || !Accepts(row, effect, start == 0 ? trial.Targets : trial.Targets.Skip(start).ToArray(),
                    host, offers, start)) return false;
            if (found is not null) return true;
            found = effect;
            foundTargets = trial.Targets;
            return false;
        }
    }

    internal static TriggerInstructionRow? Of(EffectDef effect, IReadOnlyList<TargetSpec> targets, InstructionHost host,
        TriggerOffer offers) => Records.TryGetValue(effect.GetType(), out var row) && Accepts(row, effect, targets, host, offers)
            ? row : null;

    internal static string? Render(EffectDef effect, IRenderer renderer) =>
        Records.TryGetValue(effect.GetType(), out var row) ? row.Render(effect, renderer) : null;

    private static bool Accepts(TriggerInstructionRow row, EffectDef effect, IReadOnlyList<TargetSpec> targets,
        InstructionHost host, TriggerOffer offers, int targetStart = 0) =>
        HasHost(row, host) && row.Records(effect) && row.MatchesExposed(effect) && row.Takes(effect, targets)
        && row.AcceptsHost(host, targets) && (row.TargetSlot(effect) is not int slot || slot == targetStart)
        && (row.Needs(effect) & ~offers) == 0;

    private static bool HasHost(TriggerInstructionRow row, InstructionHost host) =>
        (row.Exposure!.Hosts & host) != 0;

    private static bool Starts(TriggerInstructionRow row, ReadOnlySpan<char> text)
    {
        foreach (var prefix in row.Exposure!.Prefixes)
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
