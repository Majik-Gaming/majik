using System.Collections.Frozen;
using System.Collections.Immutable;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal delegate bool InstructionCandidate(ReadOnlySpan<char> text);

[Flags]
internal enum InstructionHost : byte { Spell = 1, Trigger = 2, Activation = 4, TriggerMode = 8 }

/// <summary>An existing trigger row opted into other hosts. A suffix can route an instruction that begins with a card name.</summary>
internal sealed record InstructionExposure(Type RecordType, InstructionHost Hosts, ImmutableArray<string> Prefixes,
    string? Suffix = null, ImmutableArray<Type> OtherRecords = default, string? RequiredText = null)
{
    internal InstructionCandidate? CountedCandidate { get; init; }

    internal IEnumerable<Type> RecordTypes => OtherRecords.IsDefault ? [RecordType] : [RecordType, .. OtherRecords];
    internal ImmutableArray<string> AdditionalSuffixes { get; init; } = [];
    internal ImmutableArray<string> NumberedSuffixes { get; init; } = [];
}

/// <summary>The shared instruction rows, indexed once for text and record lookups.</summary>
internal static class InstructionRows
{
    internal static ImmutableArray<TriggerInstructionRow> All { get; } =
        TriggeredLinePartition.Discover<TriggerInstructionRow>();

    private static readonly ImmutableArray<TriggerInstructionRow> Rows =
        [.. All.Where(row => row.Exposure is not null)];

    private static readonly FrozenDictionary<Type, ImmutableArray<TriggerInstructionRow>> Records =
        Rows.SelectMany(row => row.Exposure!.RecordTypes.Select(type => (Type: type, Row: row)))
            .GroupBy(entry => entry.Type, entry => entry.Row)
            .ToFrozenDictionary(group => group.Key, group => group.ToImmutableArray());

    private static readonly FrozenDictionary<char, ImmutableArray<TriggerInstructionRow>> Prefixes = Rows
        .SelectMany(row => row.Exposure!.Prefixes.Select(prefix => (Key: char.ToUpperInvariant(prefix[0]), Row: row)))
        .GroupBy(entry => entry.Key, entry => entry.Row)
        .ToFrozenDictionary(group => group.Key, group => group.Distinct().ToImmutableArray());

    private static readonly ImmutableArray<TriggerInstructionRow> Suffixes =
        [.. Rows.Where(row => row.Exposure is { } words && (words.Suffix is not null
            || !words.AdditionalSuffixes.IsEmpty || !words.NumberedSuffixes.IsEmpty || words.CountedCandidate is not null))];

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
            // An activation's timing can follow the instruction's period.
            var end = host == InstructionHost.Activation ? text.IndexOf(". Activate ", StringComparison.Ordinal) : -1;
            var instruction = end >= 0 ? text[..end] : text.TrimEnd('.');
            if (Ends(row.Exposure!, instruction)) return true;
            if (host == InstructionHost.Activation && row.Exposure!.Suffix is { } suffix
                && text.Contains(suffix, StringComparison.Ordinal)) return true;
            if (row.Exposure!.CountedCandidate?.Invoke(instruction) == true) return true;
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
            if ((!prefix.Contains(row) || !Starts(row, text)) && (Ends(row.Exposure!, text)
                || row.Exposure!.CountedCandidate?.Invoke(text) == true) && TryRead(row))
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
        TriggerOffer offers)
    {
        if (!Records.TryGetValue(effect.GetType(), out var rows)) return null;
        TriggerInstructionRow? found = null;
        foreach (var row in rows)
        {
            if (!Accepts(row, effect, targets, host, offers)) continue;
            if (found is not null) return null;
            found = row;
        }
        return found;
    }

    internal static string? Render(EffectDef effect, IRenderer renderer)
    {
        if (!Records.TryGetValue(effect.GetType(), out var rows)) return null;
        foreach (var row in rows)
            if (row.Render(effect, renderer) is { } printed) return printed;
        return null;
    }

    private static bool Accepts(TriggerInstructionRow row, EffectDef effect, IReadOnlyList<TargetSpec> targets,
        InstructionHost host, TriggerOffer offers, int targetStart = 0) =>
        HasHost(row, host) && row.Records(effect) && row.MatchesExposed(effect) && row.Takes(effect, targets)
        && row.AcceptsHost(effect, host, targets) && (row.TargetSlot(effect) is not int slot || slot == targetStart)
        && (row.Needs(effect, host) & ~offers) == 0;

    private static bool HasHost(TriggerInstructionRow row, InstructionHost host) =>
        (row.Exposure!.Hosts & host) != 0;

    internal static bool Starts(ReadOnlySpan<char> text, string? prefix) =>
        prefix is not null && text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

    internal static bool Ends(ReadOnlySpan<char> text, string? suffix, string? numberedSuffix) =>
        suffix is not null && text.EndsWith(suffix, StringComparison.Ordinal)
        || numberedSuffix is not null && BeforeNumber(text).EndsWith(numberedSuffix, StringComparison.Ordinal);

    private static bool Ends(InstructionExposure exposure, ReadOnlySpan<char> text)
    {
        if (Ends(text, exposure.Suffix, null)) return true;
        foreach (var suffix in exposure.AdditionalSuffixes)
            if (Ends(text, suffix, null)) return true;
        if (exposure.NumberedSuffixes.IsEmpty) return false;
        var subject = BeforeNumber(text);
        foreach (var suffix in exposure.NumberedSuffixes)
            if (subject.EndsWith(suffix, StringComparison.Ordinal)) return true;
        return false;
    }

    private static ReadOnlySpan<char> BeforeNumber(ReadOnlySpan<char> text)
    {
        var end = text.Length;
        while (end > 0 && char.IsAsciiDigit(text[end - 1])) end--;
        return end < text.Length && end > 0 && text[end - 1] == ' ' ? text[..(end - 1)] : text;
    }

    private static bool Starts(TriggerInstructionRow row, ReadOnlySpan<char> text)
    {
        foreach (var prefix in row.Exposure!.Prefixes)
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return row.Exposure.RequiredText is not { } required || text.Contains(required, StringComparison.Ordinal);
        return false;
    }
}
