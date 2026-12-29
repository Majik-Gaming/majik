using System.Collections;
using System.Reflection;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Payments;
using Xunit;

namespace Majik.Core.Api.Tests;

[Trait("Category", "Guard")]
public sealed class PaymentPreferenceGuardTests
{
    [Fact]
    public void EveryDefinedReaderOfPaymentCompositionReachesThePlanner()
    {
        var missing = new List<string>();
        var properties = new Dictionary<Type, PropertyInfo[]>();
        foreach (var name in NamedCardFactory.ContextEntryPointNames)
        {
            if (NamedCardFactory.DeclaredDefinitionOf(name) is not { } definition) continue;
            foreach (var face in definition.Faces)
            {
                foreach (var count in Reads(face, properties))
                {
                    if (count.PaymentWish is { } expected
                        && PaymentPreference.OfFace(face) is { } found
                        && expected.Measure == found.Measure && expected.Color == found.Color) continue;
                    missing.Add($"{face.Printed.Name}: {count.GetType().Name}");
                }
            }
        }
        Assert.True(missing.Count == 0, string.Join(Environment.NewLine, missing));
    }

    private static IEnumerable<QuantityDef.CastManaSpent> Reads(object? node, Dictionary<Type, PropertyInfo[]> properties)
    {
        if (node is null or string) yield break;
        if (node is QuantityDef.CastManaSpent read and not QuantityDef.CastManaSpent.Total)
        {
            yield return read;
            yield break;
        }

        if (node is IEnumerable items)
        {
            foreach (var child in items)
                foreach (var count in Reads(child, properties))
                    yield return count;
        }
        else if (DefinitionSchema.Shared.IsRecord(node.GetType()))
        {
            var type = node.GetType();
            if (!properties.TryGetValue(type, out var members))
            {
                members = [.. DefinitionShape.StoredMembers(type).Select(member => member.Property).OfType<PropertyInfo>()];
                properties.Add(type, members);
            }

            foreach (var member in members)
                foreach (var count in Reads(member.GetValue(node), properties))
                    yield return count;
        }
    }
}
