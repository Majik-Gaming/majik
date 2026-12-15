using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// The writer of one ability of a generated definition (#6076). It names no family and no ability shape: it asks the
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
            .Select(f => new Candidate(f.Id, f.GetType(), (IAbilitySourceWriter)f))]);

    /// <summary>The families that write abilities.</summary>
    internal static IReadOnlyList<Candidate> Writers => Shared.Value;

    /// <summary>The call that writes <paramref name="ability"/>, the <paramref name="index"/>th of the card
    /// <paramref name="card"/>, from the one writer that claims it.</summary>
    /// <exception cref="NotSupportedException">No writer claims the ability.</exception>
    /// <exception cref="InvalidOperationException">Two writers claim it, or a writer wrote an empty or malformed call.</exception>
    internal static AbilitySourceCall Write(string card, int index, AbilityDef ability, IReadOnlyList<Candidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        AbilitySourceCall? found = null;
        Candidate winner = default;
        List<Candidate>? claimants = null;
        foreach (var candidate in candidates)
        {
            if (candidate.Writer.TryWriteAbility(ability, card) is not { } call) continue;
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
                $"{card}: ability {index} is written by more than one family: {string.Join(" and ", named)}. {ability}");
        }
        return found ?? throw new NotSupportedException($"{card}: no family writes ability {index}: {ability}");
    }

    // A call is a builder call without its leading dot, and a namespace is a name: a writer cannot hand the file
    // anything else.
    private static void Check(AbilitySourceCall call, Candidate candidate, string card, int index)
    {
        var fault = string.IsNullOrWhiteSpace(call.Call) ? "an empty call"
            : call.Call[0] == '.' || char.IsWhiteSpace(call.Call[0]) ? "a call that does not begin with its method"
            : !call.Namespaces.IsDefaultOrEmpty && call.Namespaces.Any(n => string.IsNullOrWhiteSpace(n) || n.Contains(';', StringComparison.Ordinal))
                ? "a namespace that is not a name"
            : null;
        if (fault is not null)
            throw new InvalidOperationException($"{card}: {candidate.FamilyId} ({candidate.Type.FullName}) wrote {fault} for ability {index}.");
    }
}
