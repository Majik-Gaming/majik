using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// The writer of one ability, or of the spell ability, of a generated definition (#6076, #5990). It names no family and no ability shape: it asks the
/// <see cref="IAbilitySourceWriter"/> of every whole-line family, the ones discovery found (<see cref="DefinitionGenerator"/>
/// reads them once), and takes the one that writes the ability. Two families that write the same ability are an error,
/// and so is an ability no family writes, so a family never takes another's shape unseen and a shape never goes
/// unwritten. Neither is a card the generator refuses: both are a fault of the engine, found by the guard over the
/// pool (<c>ReaderGuardTests</c>), never an excuse to delete a generated file.
/// </summary>
internal static class AbilitySource
{
    /// <summary>A family that has a writer: its id, its type and the writer.</summary>
    internal readonly record struct Candidate(string FamilyId, Type Type, IAbilitySourceWriter Writer);

    // The families that write, from the readers discovery found: projected once, in the registry's order.
    private static readonly Lazy<IReadOnlyList<Candidate>> Shared = new(() =>
        [.. DefinitionGenerator.Readers.Where(f => f is IAbilitySourceWriter)
            .Select(f => new Candidate(f.Id, f.GetType(), (IAbilitySourceWriter)f))
            // A frame whose line no family reads yet writes itself.
            .Append(new Candidate("frame.face-down-cast", typeof(FaceDownCastSource), new FaceDownCastSource()))
            // Linked families share this frame while owning different printed lines.
            .Append(new Candidate("frame.creature-type-choice", typeof(CreatureTypeChoiceSource), new CreatureTypeChoiceSource()))
            // A Class is read by its sections (CR 717.3), so no line family owns its level bars.
            .Append(new Candidate("frame.class-section", typeof(ClassSectionSource), new ClassSectionSource()))
            .Append(new Candidate("frame.level-band", typeof(LevelerSections), new LevelerSections()))
            .OrderBy(candidate => candidate.Type.FullName, StringComparer.Ordinal)]);

    /// <summary>The families that write abilities.</summary>
    internal static IReadOnlyList<Candidate> Writers => Shared.Value;

    /// <summary>The call that writes <paramref name="ability"/>, the <paramref name="index"/>th of the card
    /// <paramref name="card"/>, from the one writer that claims it.</summary>
    /// <exception cref="NotSupportedException">No writer claims the ability.</exception>
    /// <exception cref="InvalidOperationException">Two writers claim it, or a writer wrote an empty or malformed call.</exception>
    internal static AbilitySourceCall Write(string card, int index, AbilityDef ability, IReadOnlyList<Candidate> candidates) =>
        Resolve(card, index, ability, candidates, writer => writer.TryWriteAbility(ability, card));

    /// <summary>The call that writes <paramref name="spell"/>, the spell ability of the card <paramref name="card"/>
    /// (#5990), from the one writer that claims it: the same rule as an ability, a spell no family writes is a fault of
    /// the engine and so are two that write it.</summary>
    /// <exception cref="NotSupportedException">No writer claims the spell.</exception>
    /// <exception cref="InvalidOperationException">Two writers claim it, or a writer wrote an empty or malformed call.</exception>
    internal static AbilitySourceCall WriteSpell(string card, SpellDef spell, IReadOnlyList<Candidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(spell);
        // A spell with a kicked form is the instruction frame's alone: another writer would drop the kicked part.
        if (spell.Kicked is not null) candidates = [.. candidates.Where(c => c.Writer is IKickedSpellWriter)];
        return Resolve(card, null, spell, candidates, writer => writer.TryWriteSpell(spell, card));
    }

    /// <summary>The line <paramref name="ability"/> prints as, asked of the one family that prints it (#6145); null when none does.</summary>
    /// <exception cref="InvalidOperationException">Two families print it.</exception>
    internal static string? PrintedLine(AbilityDef ability, out bool labelOnly) => PrintedLine(ability, Writers, out labelOnly);

    /// <summary>The same over <paramref name="candidates"/> (a test passes its own): the one line they print, null for none.</summary>
    /// <exception cref="InvalidOperationException">Two candidates print it.</exception>
    internal static string? PrintedLine(AbilityDef ability, IReadOnlyList<Candidate> candidates) =>
        PrintedLine(ability, candidates, out _);

    private static string? PrintedLine(AbilityDef ability, IReadOnlyList<Candidate> candidates, out bool labelOnly)
    {
        ArgumentNullException.ThrowIfNull(ability);
        ArgumentNullException.ThrowIfNull(candidates);
        string? found = null;
        Candidate winner = default;
        for (var i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            if (candidate.Writer.TryPrintAbility(ability) is not { } line) continue;
            if (found is null)
            {
                found = line;
                winner = candidate;
                continue;
            }
            var (first, second) = string.CompareOrdinal(winner.FamilyId, candidate.FamilyId) <= 0 ? (winner, candidate) : (candidate, winner);
            throw new InvalidOperationException(
                $"The ability is printed by more than one family: {first.FamilyId} ({first.Type.FullName}) and {second.FamilyId} ({second.Type.FullName}). {ability}");
        }
        labelOnly = found is not null && winner.Writer.LabelOnly;
        return found;
    }

    private static AbilitySourceCall Resolve(
        string card, int? index, object record, IReadOnlyList<Candidate> candidates, Func<IAbilitySourceWriter, AbilitySourceCall?> ask)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        AbilitySourceCall? found = null;
        Candidate winner = default;
        List<Candidate>? claimants = null;
        foreach (var candidate in candidates)
        {
            if (ask(candidate.Writer) is not { } call) continue;
            Check(call, candidate, card, index);
            if (found is null)
            {
                found = call;
                winner = candidate;
                continue;
            }
            claimants ??= [winner];
            claimants.Add(candidate);
        }
        if (claimants is not null)
        {
            var named = claimants
                .OrderBy(c => c.FamilyId, StringComparer.Ordinal).ThenBy(c => c.Type.FullName, StringComparer.Ordinal)
                .Select(c => $"{c.FamilyId} ({c.Type.FullName})");
            throw new InvalidOperationException(
                $"{card}: {What(index)} is written by more than one family: {string.Join(" and ", named)}. {record}");
        }
        return found ?? throw new NotSupportedException($"{card}: no family writes {What(index)}: {record}");
    }

    // What a fault names: the ability at an index of the card, or its spell ability (no index).
    private static string What(int? index) => index is { } i ? $"ability {i}" : "the spell";

    // A call is a builder call without its leading dot, and a namespace is a name: a writer cannot hand the file
    // anything else.
    private static void Check(AbilitySourceCall call, Candidate candidate, string card, int? index)
    {
        var fault = string.IsNullOrWhiteSpace(call.Call) ? "an empty call"
            : call.Call[0] == '.' || char.IsWhiteSpace(call.Call[0]) ? "a call that does not begin with its method"
            : !call.Namespaces.IsDefaultOrEmpty && call.Namespaces.Any(n => string.IsNullOrWhiteSpace(n) || n.Contains(';', StringComparison.Ordinal))
                ? "a namespace that is not a name"
            : null;
        if (fault is not null)
            throw new InvalidOperationException($"{card}: {candidate.FamilyId} ({candidate.Type.FullName}) wrote {fault} for {What(index)}.");
    }
}
