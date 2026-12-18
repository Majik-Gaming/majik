using System.Reflection;
using Majik.Core.CardText;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Every node family and proof the guards audit. The families and proofs are discovered, so two
/// do not edit the same file; the whole-line families are those of <c>Majik.Core.CardText</c>, whose
/// claims <see cref="FamilyLines"/> finds. This is the one registry of families, of claims and of cells.
/// </summary>
public static class FamilyRegistry
{
    private static readonly Assembly Tests = typeof(FamilyRegistry).Assembly;

    public static IReadOnlyList<INodeFamily> Families { get; } = NodeFamilyRegistry.Discover(typeof(INodeFamily).Assembly, Tests);

    /// <summary>The whole-line families, by id: each reads a printed line whole or not at all, and the test class that plays it
    /// is marked <see cref="PlaysFamilyAttribute"/>. They are the engine's: a fixture whole-line family of this assembly is
    /// audited (<see cref="Audited"/>) but claims no line of the pool.</summary>
    public static IReadOnlyList<WholeLineFamily> LineFamilies { get; } =
        [.. Families.OfType<WholeLineFamily>().Where(f => f.GetType().Assembly == typeof(WholeLineFamily).Assembly)
            .OrderBy(f => f.Id, StringComparer.Ordinal)];

    /// <summary>The whole-line family of this name.</summary>
    public static WholeLineFamily LineFamily(string name) =>
        LineFamilies.Single(f => f.Name == name);

    /// <summary>The whole-line family of this type.</summary>
    public static T Reader<T>() where T : WholeLineFamily => LineFamilies.OfType<T>().Single();

    /// <summary>Every claim of every whole-line family: the card, the printed line and the citation, only for the cards a real
    /// game has shown to be built from the family. A done record cites it instead of a test of the card.</summary>
    public static IEnumerable<((string Card, int Line), string Citation)> Claims() => LineFamilies.SelectMany(f => f.Claims());

    /// <summary>Cards all of whose rules text is claimed by families: line 0
    /// is all that is left to prove, and no <c>[Validates]</c> names them.</summary>
    public static IEnumerable<string> CardsMadeOfFamilies()
    {
        var claimed = Claims().Select(c => c.Item1).ToHashSet();
        return claimed.Select(c => c.Card).Distinct().Where(card =>
            DeckValidation.DeckValidation.Lines(card).Where(l => l.Line > 0).All(l => claimed.Contains((card, l.Line))));
    }

    /// <summary>One runner for each <see cref="INodeProof{TNode}"/> type of the test assembly.</summary>
    public static IReadOnlyList<ProofRunner> Proofs { get; } =
    [
        .. Tests.GetExportedTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && t.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .SelectMany(t => t.GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(INodeProof<>))
                .Select(i => (ProofRunner)typeof(ProofRunner).GetMethod(nameof(ProofRunner.For))!
                    .MakeGenericMethod(i.GetGenericArguments()[0]).Invoke(null, [Activator.CreateInstance(t)])!)),
    ];

    public static IReadOnlyList<AuditedFamily> Audited { get; } = Audit(Families, Proofs);

    internal static IReadOnlyList<AuditedFamily> Audit(IEnumerable<INodeFamily> families, IEnumerable<ProofRunner> proofs)
    {
        var byId = new Dictionary<string, ProofRunner>(StringComparer.Ordinal);
        foreach (var proof in proofs)
            if (!byId.TryAdd(proof.FamilyId, proof))
                throw new InvalidOperationException($"Two proof runners declare {proof.FamilyId}.");
        return [.. families.Select(f => new AuditedFamily(f.Id, f.Info, byId.GetValueOrDefault(f.Id), f.NodeType))];
    }

    /// <summary>Every test marked <see cref="ProvesFamilyAttribute"/>, and every cell a subclass of
    /// <see cref="NodePilot.NodeFamilyCells{TProof}"/> declares once for its family.</summary>
    public static IReadOnlyList<ProofCell> Cells { get; } = [.. Declared(Tests), .. Inherited(Tests, Families)];

    private static IEnumerable<ProofCell> Declared(Assembly assembly) =>
        assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .SelectMany(m => m.GetCustomAttributes<ProvesFamilyAttribute>()
                .Select(a => new ProofCell(a.Family, a.Scenario, a.Partition, a.Wording, $"{m.DeclaringType!.Name}.{m.Name}")));

    /// <summary>A cell of a <see cref="ProvesScenarioAttribute"/> method of a base class holds for the family of the proof the subclass
    /// names, for each partition of the family (or those of <see cref="ProvesPartitionsAttribute"/>); a family no registry knows gets the unnamed partition, so that the audit reports
    /// the cell as proving no registered family.</summary>
    private static IEnumerable<ProofCell> Inherited(Assembly assembly, IReadOnlyList<INodeFamily> families) =>
        assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && ProofOf(t) is not null).SelectMany(t => CellsOf(t, families));

    /// <summary>The cells one subclass of <see cref="NodePilot.NodeFamilyCells{TProof}"/> declares.</summary>
    internal static IEnumerable<ProofCell> CellsOf(Type type, IReadOnlyList<INodeFamily> families)
    {
        var familyId = ((NodePilot.ITreeProof)Activator.CreateInstance(ProofOf(type)!)!).FamilyId;
        var partitions = type.GetCustomAttribute<ProvesPartitionsAttribute>()?.Partitions
            ?? families.FirstOrDefault(f => f.Id == familyId)?.Info.PartitionsOrDefault ?? [""];
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
        foreach (var scenario in method.GetCustomAttributes<ProvesScenarioAttribute>().Select(a => a.Scenario))
        foreach (var partition in partitions)
            yield return new ProofCell(familyId, scenario, partition, null, $"{type.Name}.{method.Name}");
    }

    /// <summary>The proof a class's <see cref="NodePilot.NodeFamilyCells{TProof}"/> base names.</summary>
    private static Type? ProofOf(Type type)
    {
        for (var t = type; t is not null; t = t.BaseType)
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(NodePilot.NodeFamilyCells<>))
                return t.GetGenericArguments()[0];
        return null;
    }

    /// <summary>Whether a cell's test is a real game that runs and proves something (the rule of done records, #4884).</summary>
    public static (bool Real, string Why) IsRealGame(string test) =>
        (DoneRecords.DoneRecords.IsARealGameTest(test, out var why), why);
}
