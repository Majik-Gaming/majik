using System.Collections.Frozen;
using System.Reflection;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>
/// The registry of record examples (#6085), found by reflection the way <c>NodeFamilyRegistry.Discover</c> finds node families:
/// every concrete <see cref="RecordCase"/> of the test assembly, public or not, nested or not. There is no list to edit, so two
/// pull requests that add a record never touch the same file. Nothing is skipped silently: a case that cannot be used fails by name.
/// <para>The cases are found once per process (<see cref="All"/>); <see cref="Resolve"/>, <see cref="Instantiate"/>,
/// <see cref="Missing"/> and <see cref="Problems"/> are pure functions so that the guard's own tests can hand them planted cases.</para>
/// </summary>
internal static class DefinitionCases
{
    private static readonly Lazy<IReadOnlyDictionary<Type, RecordCase>> Found =
        new(() => Resolve(Discover(typeof(DefinitionCases).Assembly)));

    /// <summary>Every example, by the record it makes.</summary>
    /// <exception cref="InvalidOperationException">A case cannot be used, or two cases claim one record; names each class.</exception>
    internal static IReadOnlyDictionary<Type, RecordCase> All => Found.Value;

    /// <summary>The cases of a type of the assembly that makes a <typeparamref name="TBase"/>.</summary>
    internal static IEnumerable<RecordCase> Of<TBase>() => All.Where(found => typeof(TBase).IsAssignableFrom(found.Key)).Select(found => found.Value);

    /// <summary>One instance of each case class of <paramref name="assembly"/> (the planted ones of the registry's and the frame cases' own tests excepted).</summary>
    internal static IReadOnlyList<RecordCase> Discover(Assembly assembly) =>
        Instantiate(assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false }
            && typeof(RecordCase).IsAssignableFrom(t) && Outermost(t) != typeof(DefinitionCaseRegistryTests)
            && Outermost(t) != typeof(DefinitionFrameCaseTests)));

    /// <summary>One instance of each type, in the order of their full names.</summary>
    /// <exception cref="InvalidOperationException">Names an unusable case, including one whose constructor throws.</exception>
    internal static IReadOnlyList<RecordCase> Instantiate(IEnumerable<Type> types)
    {
        var problems = new List<string>();
        var made = new List<RecordCase>();
        foreach (var type in types.OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            if (type.ContainsGenericParameters)
                problems.Add($"{type.FullName}: an open generic class cannot be a case; derive a closed class from RecordCase<T>");
            else if (type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.EmptyTypes) is null)
                problems.Add($"{type.FullName}: a case needs a parameterless constructor");
            else
            {
                try
                {
                    made.Add((RecordCase)Activator.CreateInstance(type, nonPublic: true)!);
                }
                catch (TargetInvocationException thrown)
                {
                    throw new InvalidOperationException($"{type.FullName}: the case constructor threw", thrown.InnerException ?? thrown);
                }
            }
        }

        if (problems.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, problems));
        return made;
    }

    /// <summary>The cases by the record each makes.</summary>
    /// <exception cref="InvalidOperationException">A case makes a type other than the <c>T</c> of its <c>RecordCase&lt;T&gt;</c>, or two cases make
    /// one record. Each message names the record and every case class involved, in ordinal order.</exception>
    internal static IReadOnlyDictionary<Type, RecordCase> Resolve(IEnumerable<RecordCase> cases)
    {
        var problems = new List<string>();
        var made = new List<(Type Record, RecordCase Case)>();
        foreach (var found in cases)
        {
            var example = found.Example();
            if (example is null)
            {
                problems.Add($"{found.GetType().FullName}: its example is null");
                continue;
            }

            var record = example.GetType();
            made.Add((record, found));
            if (DeclaredRecord(found.GetType()) is { IsAbstract: false } declared && declared != record)
                problems.Add($"{found.GetType().FullName}: its example is a {record.FullName}, not the {declared.FullName} it is a case of");
        }

        foreach (var group in made.GroupBy(m => m.Record).Where(g => g.Count() > 1))
            problems.Add($"{group.Key.FullName}: two cases make it: " +
                string.Join(" and ", group.Select(m => m.Case.GetType().FullName!).Order(StringComparer.Ordinal)));

        if (problems.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, problems.Order(StringComparer.Ordinal)));
        return made.ToFrozenDictionary(m => m.Record, m => m.Case);
    }

    /// <summary>Every concrete type of <paramref name="engine"/> that is definition data, nested and not public ones included.
    /// No list of base types: a record of any base is found.</summary>
    internal static IReadOnlyList<Type> Inventory(Assembly engine) => Inventory(engine.GetTypes());

    internal static IReadOnlyList<Type> Inventory(IEnumerable<Type> types) =>
        types.Where(t => t is { IsAbstract: false, IsInterface: false } && typeof(IDefinitionData).IsAssignableFrom(t))
            .OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();

    /// <summary>What to fix: a record with no case (names the file to add), and a case of a type that is not definition data.</summary>
    internal static IReadOnlyList<string> Missing(IEnumerable<Type> inventory, IReadOnlyDictionary<Type, RecordCase> cases)
    {
        var records = inventory.ToList();
        return records.Where(r => !cases.ContainsKey(r))
            .Select(r => $"{Written(r)} has no example: add Majik.Core.Tests/Definitions/Cases/{Written(r).Replace(".", "")}Case.cs "
                + $"with a class deriving RecordCase<{Written(r)}> that makes one (Cases/RecordCase.cs)")
            .Concat(cases.Keys.Where(c => !records.Contains(c))
                .Select(c => $"{cases[c].GetType().FullName} makes a {c.FullName}, which is not definition data: delete the case"))
            .Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>What is wrong with one case: its examples are not equal values, or a value that must differ equals it, or a
    /// construction it must refuse does not throw an <see cref="ArgumentException"/>.</summary>
    internal static IReadOnlyList<string> Problems(Type record, RecordCase found)
    {
        var problems = new List<string>();
        var a = found.Example();
        var b = found.Example();
        var name = record.Name;
        if (a is null || b is null || a.GetType() != record || b.GetType() != record)
        {
            problems.Add($"{found.GetType().FullName}: both examples must be {record.FullName}; got " +
                $"{a?.GetType().FullName ?? "null"} and {b?.GetType().FullName ?? "null"}");
            return problems;
        }

        if (!found.OneInstance && ReferenceEquals(a, b))
            problems.Add($"{name}: two examples are one object, so equality is not proved; make a new value each time, or set OneInstance if the record has only one");
        if (!a.Equals(b)) problems.Add($"{name}: two examples are not equal");
        if (a.GetHashCode() != b.GetHashCode()) problems.Add($"{name}: two equal examples have different hash codes");
        foreach (var other in found.Different())
            if (a.Equals(other) || other.Equals(a)) problems.Add($"{name}: a value listed as different equals the example");

        var index = 0;
        foreach (var construct in found.Refused())
        {
            index++;
            try
            {
                construct();
                problems.Add($"{name}: refused construction {index} did not throw");
            }
            catch (ArgumentException)
            {
            }
            catch (Exception thrown)
            {
                problems.Add($"{name}: refused construction {index} threw {thrown.GetType().Name}, not an ArgumentException");
            }
        }

        return problems;
    }

    /// <summary>The <c>T</c> of the <c>RecordCase&lt;T&gt;</c> a class derives from, or null for a class that derives from <see cref="RecordCase"/> alone.</summary>
    private static Type? DeclaredRecord(Type caseType)
    {
        for (var t = caseType; t is not null; t = t.BaseType)
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(RecordCase<>)) return t.GetGenericArguments()[0];
        return null;
    }

    private static Type Outermost(Type t) => t.DeclaringType is { } outer ? Outermost(outer) : t;

    private static string Written(Type t) => t.DeclaringType is { } outer ? Written(outer) + "." + t.Name : t.Name;
}
