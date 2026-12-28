using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class HandEntryHasteQualifierGuardTests
{
    [Theory]
    [InlineData("a creature", "That creature", "", "Indefinite")]
    [InlineData("an Elemental creature", "That creature", " until end of turn", "UntilEndOfTurn")]
    [InlineData("an artifact", "That artifact", "", "Indefinite")]
    public void OnlyASingleEntryCanReadAndWriteItsHasteRider(string selection, string subject, string suffix, string field)
    {
        var words = $"you may put {selection} card from your hand onto the battlefield. {subject} gains haste{suffix}";
        var put = Assert.IsType<EffectDef.MayPutFromHand>(HandEntryEffectFamily.Read(words));
        Assert.Equal(suffix.Length == 0 ? DurationDef.Indefinite : DurationDef.UntilEndOfTurn, put.HasteDuration);
        Assert.Equal(words, HandEntryEffectFamily.Words(put));
        Assert.Contains($"HasteDuration = DurationDef.{field}", put.SourceIn(new DefinitionSourceWriter("Fixture"))!);
        Assert.False(HandEntryRows.Plain(put));
        Assert.False(OrderedSteps.Independent(put));

        var several = put with { MaximumCount = QuantityDef.Of(1) };
        Assert.Null(HandEntryEffectFamily.Words(several));
        Assert.Null(several.SourceIn(new DefinitionSourceWriter("Fixture")));
        Assert.Null(HandEntryEffectFamily.Read(words.Replace(selection, $"up to one {selection[(selection.IndexOf(' ') + 1)..]}", StringComparison.Ordinal)));
        Assert.Null(HandEntryEffectFamily.Read(words + ". Sacrifice it at the beginning of the next end step"));
    }
}
