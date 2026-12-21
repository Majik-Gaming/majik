using System.Reflection;
using Majik.Core.Cards;
using Majik.Core.Simulation;
using Xunit;

namespace Majik.Core.Tests.Simulation;

[Trait("Category", "Guard")]
public sealed class MutableFieldTripwireTests
{
    [Fact]
    public void EveryFieldHasAValueMakerOrAnException()
    {
        CopyFields.CheckSpecimens(typeof(Card).Assembly.GetTypes());
        var liveOnly = new List<string>();
        foreach (var field in CopyFields.All)
        {
            var name = CopyFields.Name(field);
            if (field.GetCustomAttribute<NotCopiedAttribute>() is not { } attribute)
            {
                Assert.True(CopyFields.PlacedValues.Contains(name) || FieldValue.Registry.Supports(field.FieldType),
                    $"{name} needs a FieldValue<{field.FieldType.Name}> in Simulation/FieldValues.");
                continue;
            }

            Assert.False(string.IsNullOrWhiteSpace(attribute.Why), $"{name}: explain why this field is not copied.");
            Assert.True(attribute.Rule == CopyRule.Remade
                    ? CopyFields.Reader(field, attribute) is { } reader && reader.PropertyType.IsAssignableFrom(field.FieldType)
                    : attribute.ReadBy is null,
                $"{name}: use ReadBy only for a remade field and name its reading property.");
            if (attribute.Rule == CopyRule.LiveOnly) liveOnly.Add(name);
        }

        Assert.Equal(new[] { "Card.ZoneChanged", "CounterCollection.OnMutated" }, liveOnly.Order());
        Assert.Contains(CopyFields.All, field => CopyFields.Name(field) == "Player._citysBlessingBus"
            && field.GetCustomAttribute<NotCopiedAttribute>()?.Rule == CopyRule.ItsOwn);
    }
}
