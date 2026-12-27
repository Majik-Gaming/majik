using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Majik.TestSupport;

/// <summary>
/// Which test classes are guards, so that <c>tools/test-slot.sh --guards</c>
/// (<c>--filter Category=Guard</c>), which CI runs, runs all of them (#5217).
/// <para>
/// A test class must carry <c>[Trait("Category", "Guard")]</c> when
/// </para>
/// <list type="number">
/// <item>its name ends as a guard's does (<see cref="GuardName"/>),</item>
/// <item>it keeps a list of exceptions in code, a static collection named as in
/// <see cref="ExceptionListName"/>, or</item>
/// <item>its compiled code, or a helper it calls in its own test project or in
/// this one, reads something that grows without the class being touched: every
/// type of an assembly, every field, property or method of a type, the files of
/// a directory, the repository (it looks for <c>Majik.sln</c>), the whole card
/// pool (<c>Search</c>, the embedded resource, a walk of
/// <c>ImplementedCardNames</c>), or a checked-in baseline
/// (<see cref="Ratchet"/>, <see cref="FolderSnapshot"/>,
/// <see cref="GeneratedTables"/>).</item>
/// </list>
/// <para>
/// A class the rule finds that is not a guard (a slow game gate, say) says so
/// itself with <c>[Trait("NotAGuard", "why")]</c>. There is no list here to
/// keep. What the rule cannot see (a hand-written list of cards in an ordinary
/// test) is marked by whoever writes it.
/// </para>
/// </summary>
public static class GuardClasses
{
    /// <summary>Class names that make a test class a guard whatever it reads.</summary>
    public static readonly Regex GuardName = new(
        "(Guard|Tripwire|Inventory|Ratchet|Ceiling|Baseline|Drift|Audit|Classification|Scan|Parity|AllowList)(Unit|Policy|Shape)?Tests?$");

    /// <summary>The names a hand-kept list of exceptions goes by.</summary>
    public static readonly Regex ExceptionListName = new(
        @"^(Broken|Known\w*|Allowed\w*|AllowList|NotYet\w*|Listed|Exempt|Unproved\w*)$");

    /// <summary>
    /// Helpers the walk does not enter: they sweep the engine to run or compare
    /// a game, so every test that plays one would count.
    /// </summary>
    private static readonly HashSet<string> GamePlumbing = new(StringComparer.Ordinal)
    {
        "TestGame", "LayerShadow", "LayerShadowBaseline", "StateFingerprint", "ProvingGames",
        "RealGameProbe", "RegistryStores", "NoChangeDetector", "TokenNames",
    };

    private const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Static
        | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    /// <summary>
    /// The test classes of <paramref name="tests"/> the rule finds that carry
    /// neither trait, each with what was found.
    /// </summary>
    public static IReadOnlyList<string> Unmarked(Assembly tests) =>
        tests.GetTypes()
            .Where(IsTestClass)
            .Where(type => !IsMarked(type) && !HasTrait(type, "NotAGuard", null))
            .Select(type => (type, why: Why(type)))
            .Where(found => found.why is not null)
            .Select(found => $"{found.type.FullName}: {found.why}")
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>Empty when every guard class is marked; else what to do.</summary>
    public static string Problems(Assembly tests)
    {
        var unmarked = Unmarked(tests);
        return unmarked.Count == 0
            ? ""
            : $"""
               {unmarked.Count} guard class(es) would be left out of tools/test-slot.sh --guards.
               Mark each [Trait("Category", "Guard")], or [Trait("NotAGuard", "why")] if it is not one
               (the rule is in Majik.TestSupport/GuardClasses.cs):
               {string.Join(Environment.NewLine, unmarked)}
               """;
    }

    /// <summary>Whether the class carries the trait the filter selects.</summary>
    public static bool IsMarked(Type type) => HasTrait(type, "Category", "Guard");

    /// <summary>Why the rule takes the class for a guard; null when it does not.</summary>
    public static string? Why(Type type) => Why(type, focused: false);

    /// <summary>Why this class requires its whole test project.</summary>
    public static string? WhyNotFocused(Type type) =>
        IsMarked(type) ? "has the Guard trait" : Why(type, focused: true);

    private static string? Why(Type type, bool focused)
    {
        if (GuardName.IsMatch(type.Name)) return "its name";
        if (!focused && ExceptionList(type) is { } list) return $"keeps the exception list {list}";

        var seen = new HashSet<MethodBase>();
        var open = new Queue<MethodBase>();
        void Add(MethodBase method)
        {
            if (seen.Add(method)) open.Enqueue(method);
        }

        for (var t = type; t is not null && t.Assembly == type.Assembly; t = t.BaseType)
            foreach (var method in MethodsOf(t)) Add(method);
        if (focused)
            foreach (var method in ReachedByReflection(type)) Add(method);

        while (open.TryDequeue(out var method))
        {
            if (method.GetCustomAttribute<StateMachineAttribute>() is { } machine)
                foreach (var step in MethodsOf(machine.StateMachineType)) Add(step);

            var code = CompiledCode.Instructions(method).ToList();
            for (var i = 0; i < code.Count; i++)
            {
                var (op, token) = code[i];
                if (op == OpCodes.Ldstr)
                {
                    var literal = method.Module.ResolveString(token);
                    if (literal == "Majik.sln" || (focused && literal.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
                        return $"{Name(method)} looks for the repository";
                }
                else if (op.OperandType == OperandType.InlineMethod)
                {
                    var target = Resolve(method, token);
                    if (target?.DeclaringType is not { } owner) continue;
                    var sweep = focused ? FocusedSweep(target.Name, owner) : Sweep(target, owner, method, code, i);
                    if (focused && HandsOnItsAssembly(method, code, i, target, type.Assembly))
                        sweep = "takes its own assembly";
                    if (sweep is not null)
                        return $"{Name(method)} {sweep}";
                    if (!Follows(owner, type)) continue;
                    Add(Definition(target));
                    // An object made here is called through its interfaces and overrides,
                    // which the calls do not name.
                    if (focused && op == OpCodes.Newobj && !owner.IsAssignableTo(typeof(Delegate)))
                        foreach (var member in MethodsOf(owner.IsGenericType ? owner.GetGenericTypeDefinition() : owner)) Add(member);
                }
                else if (op == OpCodes.Ldsfld && Resolve(method.Module, token)?.DeclaringType is { } holder
                    && Follows(holder, type) && holder.TypeInitializer is { } initializer)
                {
                    Add(initializer);
                }
            }
        }

        return null;
    }

    /// <summary>What xUnit calls for <paramref name="type"/> without the class calling it:
    /// the sources of its theories' rows and its fixtures. A focused assembly holds only
    /// part of the project, so a source that reads its own assembly would give fewer rows.</summary>
    private static IEnumerable<MethodBase> ReachedByReflection(Type type)
    {
        var types = new HashSet<Type>();
        var found = new List<MethodBase>();
        for (var t = type; t is not null && t != typeof(object); t = t.BaseType)
        {
            Fixtures(t, "IClassFixture`1");
            foreach (var name in Attributes(t.CustomAttributes, "Xunit.CollectionAttribute")
                         .Select(a => a.ConstructorArguments[0].Value as string))
            {
                foreach (var definition in type.Assembly.GetTypes()
                             .Where(d => Attributes(d.CustomAttributes, "Xunit.CollectionDefinitionAttribute")
                                 .Any(a => a.ConstructorArguments[0].Value as string == name)))
                    Fixtures(definition, "ICollectionFixture`1");
            }
        }

        foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public))
            foreach (var attribute in method.CustomAttributes)
            {
                switch (attribute.AttributeType.FullName)
                {
                    case "Xunit.MemberDataAttribute":
                        var member = (string)attribute.ConstructorArguments[0].Value!;
                        var holder = attribute.NamedArguments.Where(a => a.MemberName == "MemberType")
                            .Select(a => (Type?)a.TypedValue.Value).SingleOrDefault() ?? type;
                        for (var t = holder; t is not null && t != typeof(object); t = t.BaseType)
                        {
                            found.AddRange(t.GetMethods(Declared).Where(m => m.Name == member || m.Name == "get_" + member));
                            if (t.GetField(member, Declared) is not null && t.TypeInitializer is { } initializer)
                                found.Add(initializer);
                        }
                        break;
                    case "Xunit.ClassDataAttribute":
                        types.Add((Type)attribute.ConstructorArguments[0].Value!);
                        break;
                    default:
                        // A data attribute of the project's own gives the rows itself.
                        if (Inherits(attribute.AttributeType, "Xunit.Sdk.DataAttribute"))
                            types.Add(attribute.AttributeType);
                        break;
                }
            }

        return found.Concat(types
            .Where(t => t.Assembly == type.Assembly || t.Assembly == typeof(GuardClasses).Assembly)
            .SelectMany(MethodsOf));

        void Fixtures(Type holder, string of)
        {
            foreach (var one in holder.GetInterfaces().Where(i => i.Name == of))
                types.Add(one.GetGenericArguments()[0]);
        }

        static IEnumerable<CustomAttributeData> Attributes(IEnumerable<CustomAttributeData> all, string name) =>
            all.Where(a => a.AttributeType.FullName == name);

        static bool Inherits(Type? attribute, string name) =>
            attribute is not null && (attribute.FullName == name || Inherits(attribute.BaseType, name));
    }

    /// <summary>Whether the instruction takes the test assembly as a value: <c>typeof(T).Assembly</c>
    /// for a <c>T</c> of it, or <c>GetType().Assembly</c>. Code this walk does not enter (the engine's
    /// registries) could then search it. Reading its resources, name or attributes, and comparing it,
    /// give the same in part of the project.</summary>
    private static bool HandsOnItsAssembly(
        MethodBase caller, List<(OpCode Op, int Token)> code, int at, MethodBase target, Assembly tests)
    {
        if (target.Name != "get_Assembly" || at == 0) return false;
        var (before, token) = code[at - 1];
        if (before.OperandType != OperandType.InlineMethod) return false;
        var source = Resolve(caller, token)?.Name;
        if (source == "GetTypeFromHandle")
        {
            if (at < 2 || code[at - 2].Op != OpCodes.Ldtoken || TypeAt(caller, code[at - 2].Token)?.Assembly != tests)
                return false;
        }
        else if (source != "GetType") return false;

        var next = code.Skip(at + 1).Take(2)
            .Where(c => c.Op.OperandType == OperandType.InlineMethod)
            .Select(c => Resolve(caller, c.Token)?.Name)
            .FirstOrDefault();
        return next is not ("GetManifestResourceStream" or "GetManifestResourceNames" or "GetName"
            or "GetCustomAttribute" or "op_Equality" or "op_Inequality");
    }

    private static Type? TypeAt(MethodBase caller, int token) =>
        caller.Module.ResolveType(
            token,
            caller.DeclaringType?.GetGenericArguments(),
            caller is MethodInfo { IsGenericMethod: true } m ? m.GetGenericArguments() : null);

    private static string? FocusedSweep(string name, Type owner)
    {
        if ((owner == typeof(Assembly) || owner == typeof(Module))
            && name is "GetTypes" or "GetExportedTypes" or "get_DefinedTypes" or "get_ExportedTypes"
                or "GetType" or "GetExecutingAssembly" or "GetCallingAssembly")
            return "searches an assembly";
        if ((owner == typeof(Directory) || owner == typeof(DirectoryInfo))
            && (name.StartsWith("Enumerate", StringComparison.Ordinal)
                || name is "GetFiles" or "GetDirectories" or "GetFileSystemEntries"))
            return "searches a directory";
        return null;
    }

    private static string? ExceptionList(Type type)
    {
        for (var t = type; t is not null && t.Assembly == type.Assembly; t = t.BaseType)
        {
            var members = t.GetFields(Declared).Where(f => f.IsStatic).Select(f => (f.Name, Type: f.FieldType))
                .Concat(t.GetProperties(Declared)
                    .Where(p => p.GetMethod is { IsStatic: true })
                    .Select(p => (p.Name, Type: p.PropertyType)));
            foreach (var member in members)
            {
                if (member.Type != typeof(string) && member.Type.IsAssignableTo(typeof(System.Collections.IEnumerable))
                    && ExceptionListName.IsMatch(member.Name))
                    return member.Name;
            }
        }
        return null;
    }

    private static string? Sweep(
        MethodBase target, Type owner, MethodBase caller, List<(OpCode Op, int Token)> code, int at)
    {
        var name = target.Name;
        if (name is "GetTypes" or "GetExportedTypes" && (owner == typeof(Assembly) || owner == typeof(Module)))
            return "reads every type of an assembly";
        if (name is "GetFields" or "GetProperties" or "GetMethods" && (owner == typeof(Type) || owner == typeof(TypeInfo)))
            return $"calls Type.{name}";
        if (name is "GetFiles" or "EnumerateFiles" && (owner == typeof(Directory) || owner == typeof(DirectoryInfo)))
            return "lists the files of a directory";
        if (name == "GetManifestResourceStream")
            return "reads an embedded resource";
        if (name == "Search" && owner.Name is "ICardRepository" or "EmbeddedCardRepository")
            return "searches the card pool";
        if (owner.Name is nameof(Ratchet) or nameof(FolderSnapshot) or nameof(GeneratedTables))
            return $"reads a checked-in baseline ({owner.Name})";
        if (name is "get_All" or "get_FactoryBackedNames" && owner.Name == "ImplementedCardNames"
            && !AsksForOneName(caller, code, at))
            return "walks every implemented card";
        return null;
    }

    // ImplementedCardNames.All.Contains("X") and All.Should().Contain("X") are
    // questions about one card, not a walk of the pool.
    private static bool AsksForOneName(MethodBase caller, List<(OpCode Op, int Token)> code, int at)
    {
        if (at + 1 >= code.Count) return false;
        var (op, token) = code[at + 1];
        return op == OpCodes.Ldstr
            || (op.OperandType == OperandType.InlineMethod && Resolve(caller, token)?.Name == "Should");
    }

    private static bool Follows(Type owner, Type from) =>
        (owner.Assembly == from.Assembly || owner.Assembly == typeof(GuardClasses).Assembly)
        && owner != typeof(GuardClasses)
        // #5828 — an allow list kept as a data file is read like the dictionary it
        // was: loading one does not make a game test a guard. The class that keeps
        // the list is one by its member's name.
        && Outermost(owner) != typeof(ExceptionList)
        && !GamePlumbing.Contains(Outermost(owner).Name);

    private static Type Outermost(Type type) => type.DeclaringType is { } outer ? Outermost(outer) : type;

    private static string Name(MethodBase method) => $"{Outermost(method.DeclaringType!).Name}.{method.Name}";

    private static MethodBase Definition(MethodBase method) =>
        method is MethodInfo { IsGenericMethod: true } generic ? generic.GetGenericMethodDefinition() : method;

    private static IEnumerable<MethodBase> MethodsOf(Type type) =>
        type.GetMethods(Declared).Cast<MethodBase>()
            .Concat(type.GetConstructors(Declared))
            .Concat(type.GetNestedTypes(Declared).SelectMany(MethodsOf));

    private static MethodBase? Resolve(MethodBase caller, int token) =>
        caller.Module.ResolveMethod(
            token,
            caller.DeclaringType?.GetGenericArguments(),
            caller is MethodInfo { IsGenericMethod: true } m ? m.GetGenericArguments() : null);

    private static FieldInfo? Resolve(Module module, int token)
    {
        // A field of a generic type needs arguments the walk does not have.
        try { return module.ResolveField(token); }
        catch (ArgumentException) { return null; }
    }

    private static bool IsTestClass(Type type) =>
        type is { IsClass: true, IsAbstract: false }
        && type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public)
            .Any(m => m.CustomAttributes.Any(a => IsFact(a.AttributeType)));

    private static bool IsFact(Type? attribute) =>
        attribute is not null && (attribute.FullName == "Xunit.FactAttribute" || IsFact(attribute.BaseType));

    private static bool HasTrait(Type type, string name, string? value)
    {
        for (Type? t = type; t is not null; t = t.BaseType)
        {
            foreach (var attribute in t.CustomAttributes)
            {
                if (attribute.AttributeType.FullName != "Xunit.TraitAttribute") continue;
                if ((string?)attribute.ConstructorArguments[0].Value == name
                    && (value is null || (string?)attribute.ConstructorArguments[1].Value == value))
                    return true;
            }
        }
        return false;
    }
}
