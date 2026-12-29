using System.Collections;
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
        foreach (var name in NamedCardFactory.ContextEntryPointNames)
        {
            if (NamedCardFactory.DeclaredDefinitionOf(name) is not { } definition) continue;
            foreach (var face in definition.Faces)
            {
                foreach (var count in Reads(face))
                {
                    if (PaymentPreference.FromCount(count) is { } expected
                        && PaymentPreference.OfFace(face) is { } found
                        && expected.Measure == found.Measure && expected.Color == found.Color) continue;
                    missing.Add($"{face.Printed.Name}: {count.GetType().Name}");
                }
            }
        }
        Assert.True(missing.Count == 0, string.Join(Environment.NewLine, missing));
    }

    private static IEnumerable<QuantityDef.CastManaSpent> Reads(object? node)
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
                foreach (var count in Reads(child))
                    yield return count;
        }
        else if (DefinitionSchema.Shared.IsRecord(node.GetType()))
        {
            foreach (var member in DefinitionShape.StoredMembers(node.GetType()))
                foreach (var count in Reads(member.Property?.GetValue(node)))
                    yield return count;
        }
    }
}
