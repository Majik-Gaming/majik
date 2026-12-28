using System.Reflection;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class HandEntryCounterQualifierGuardTests
{
    [Fact]
    public void OnlyTheExistingHandEntryFieldsAndThePrintedQualifierCanBeClaimed()
    {
        string[] fields = [nameof(EffectDef.MayPutFromHand.What), nameof(EffectDef.MayPutFromHand.MaximumManaValue),
            nameof(EffectDef.MayPutFromHand.MaximumCount), nameof(EffectDef.MayPutFromHand.StampsEntry),
            nameof(EffectDef.MayPutFromHand.EntersTapped), nameof(EffectDef.MayPutFromHand.EntersTappedAndAttacking),
            nameof(EffectDef.MayPutFromHand.AdditionalCounters), nameof(EffectDef.MayPutFromHand.HasteDuration)];
        Assert.Equal(fields.Order(), typeof(EffectDef.MayPutFromHand)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(property => property.Name).Order());

        var scott = EmbeddedCardRepository.Shared.GetByName("Chief Montgomery Scott")!;
        var line = scott.OracleText!;
        var qualified = SliceInfo.Lower(line[(line.IndexOf(": ", StringComparison.Ordinal) + 2)..^1]);
        var node = Assert.IsType<EffectDef.MayPutFromHand>(HandEntryEffectFamily.Read(qualified));
        Assert.Equal(qualified, HandEntryEffectFamily.Words(node));
        Assert.Contains("if it's a Spacecraft", HandEntryEffectFamily.Question(node, limit: null), StringComparison.Ordinal);
        Assert.Contains("AdditionalCounters = ", node.SourceIn(new DefinitionSourceWriter(scott.Name)), StringComparison.Ordinal);
        Assert.False(HandEntryRows.Plain(node));
        Assert.False(OrderedSteps.Independent(node));
        var counted = node with { MaximumCount = QuantityDef.Of(2) };
        Assert.False(HandEntryRows.IsDrawThenEntry(new EffectDef.Instructions(
            Seq.Of<EffectDef>(new EffectDef.Draw(QuantityDef.Of(1)), counted)) { Joins = Seq.Of(EffectDef.StepJoin.Sentence) }));
        Assert.Null(HandEntryEffectFamily.Words(counted));
        Assert.Null(HandEntryEffectFamily.Read(qualified.Replace("Spacecraft, where", "Vehicle, where", StringComparison.Ordinal)));
    }
}
