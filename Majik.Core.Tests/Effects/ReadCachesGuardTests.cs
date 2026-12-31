using System.Reflection;
using System.Runtime.CompilerServices;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Effects;

[Trait("Category", "Guard")]
public sealed class ReadCachesGuardTests
{
    private const long MarkerGeneration = 319_541;

    [Fact]
    public void EveryGenerationCacheIsHiddenDuringAProjectionAndRestoredAfterward()
    {
        using var game = new TestGame();
        var service = game.Services.Effects;
        var fields = typeof(ContinuousEffectsService).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Where(IsGenerationCache).OrderBy(field => field.Name, StringComparer.Ordinal).ToArray();
        Assert.NotEmpty(fields);

        var marked = fields.Select(field => (Field: field, Marker: Mark(field))).ToArray();
        foreach (var (field, marker) in marked)
            field.SetValue(service, marker);

        using (service.IsolateReadCaches())
            foreach (var (field, marker) in marked)
                Assert.False(Equals(marker, field.GetValue(service)), $"The projection can see {field.Name}.");

        foreach (var (field, marker) in marked)
            Assert.True(Equals(marker, field.GetValue(service)), $"The projection did not restore {field.Name}.");
    }

    private static bool IsGenerationCache(FieldInfo field)
    {
        if (field.FieldType == typeof(long))
            return field.Name != "_generation" && field.Name.EndsWith("Generation", StringComparison.Ordinal);

        if (TupleNames(field).Any(IsGenerationName)) return true;
        if (GenerationField(field.FieldType) is not null) return true;
        return DictionaryContract(field.FieldType)?.GenericTypeArguments is [_, var value] && GenerationField(value) is not null;
    }

    private static Type? DictionaryContract(Type type) =>
        type.GetInterfaces().Prepend(type).FirstOrDefault(candidate => candidate.IsGenericType
            && (candidate.GetGenericTypeDefinition() == typeof(IDictionary<,>)
                || candidate.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)));

    private static bool IsGenerationName(string? name) => name is "Generation" or "gen";

    private static IList<string?> TupleNames(FieldInfo field) =>
        field.GetCustomAttribute<TupleElementNamesAttribute>()?.TransformNames ?? Array.Empty<string?>();

    private static FieldInfo? GenerationField(Type type) =>
        type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(field => field.FieldType == typeof(long) && IsGenerationName(field.Name));

    private static object Mark(FieldInfo field)
    {
        if (field.FieldType == typeof(long)) return MarkerGeneration;
        var markerType = field.FieldType;
        if (markerType.IsInterface && DictionaryContract(markerType) is { } contract)
            markerType = typeof(Dictionary<,>).MakeGenericType(contract.GenericTypeArguments);
        var marker = Activator.CreateInstance(markerType, nonPublic: true)!;
        var tupleIndex = TupleNames(field).ToList().FindIndex(IsGenerationName);
        var generationSlot = field.FieldType.GetField($"Item{tupleIndex + 1}") ?? GenerationField(field.FieldType);
        // Dictionaries are marked by their own reference, so replacing contents in place cannot pass.
        generationSlot?.SetValue(marker, MarkerGeneration);
        return marker;
    }
}
