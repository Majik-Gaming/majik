using Majik.TestSupport;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DragonEggInAGameTests
{
    private const string Line = "When this creature dies, create a 2/2 red Dragon creature token with flying and "
        + "\"{R}: This token gets +1/+0 until end of turn.\"";

    private static TriggeredAbilityDef? Read(string line, string name = "Source") =>
        Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, new CardEntity { Name = name, TypeLine = "Creature — Dragon Egg" }, out _);

    // CR 111.3.
    [Fact]
    public void TheQuotedLineReadsAndPrintsBackExactly()
    {
        var frame = Read(Line);
        Assert.NotNull(frame);
        Assert.Equal(Line, Grammar.Engine.Start().Render(NodeKind.Ability, frame));
        var tokens = Assert.IsType<EffectDef.CreateCreatureTokens>(frame.Effect);
        Assert.IsType<ActivatedAbilityDef>(Assert.Single(tokens.Abilities));
        Assert.Contains(frame, RequiredCard.Definition("Dragon Egg").Faces[0].Abilities);
    }

    // Read whole or refuse the line.
    [Theory]
    [InlineData("\"Creatures you control get +1/+1.\"")]
    [InlineData("\"{T}: Add {R}.\"")]
    [InlineData("\"{R}: This token gets +1/+0 until end of turn.\" and \"{R}: This token gets +1/+0 until end of turn.\"")]
    [InlineData("\"{R}: This token gets +1/+0 until end of turn, bravely.\"")]
    [InlineData("\"{R}: Dragon Egg gets +1/+0 until end of turn.\"")]
    [InlineData("\"When this token dies, create a 1/1 red Dragon creature token with 'When this token dies, create a 1/1 red Dragon creature token with \"flying.\"'.\"")]
    public void AnyOtherQuoteIsNotRead(string quote) =>
        Assert.Null(Read($"When this creature dies, create a 2/2 red Dragon creature token with flying and {quote}", Egg));

    [Theory]
    [InlineData("\"{R}: Target creature gets +1/+0 until end of turn.\"")]
    [InlineData("\"{R}: This creature gets +1/+0 until end of turn.\"")]
    [InlineData("\"{R}: This token gets +1/+0 until end of turn. Activate only once each turn.\"")]
    public void OtherPermanentAbilitiesRoundTrip(string quote)
    {
        var line = $"When this creature dies, create a 2/2 red Dragon creature token with flying and {quote}";
        var frame = Assert.IsType<TriggeredAbilityDef>(Read(line, Egg));
        Assert.Equal(line, Grammar.Engine.Start().Render(NodeKind.Ability, frame));
    }

    // The slot holds one triggered or activated frame with no link (CR 607.2d).
    [Fact]
    public void TheSlotRefusesEveryOtherShape()
    {
        var plain = new EffectDef.CreateCreatureTokens(QuantityDef.Of(1), 2, 2, ManaColor.Red, Seq.Of(CardSubtype.Dragon), default);
        var pump = Assert.IsType<EffectDef.CreateCreatureTokens>(Read(Line)!.Effect).Abilities[0];
        var staticFrame = new EquipDef("{1}");
        var linked = new TriggeredAbilityDef(new TriggerDef.DiesSelf("this creature"),
            new EffectDef.ModifyPt(new Affected.Linked(new LinkDef.Chosen(ChoiceSlot.Creature)), new QuantityDef.Fixed(1),
                new QuantityDef.Fixed(0), DurationDef.UntilEndOfTurn));

        Assert.Throws<ArgumentException>(() => plain with { Abilities = Seq.Of<FrameDef>(pump, pump) });
        Assert.Throws<ArgumentException>(() => plain with { Abilities = Seq.Of<FrameDef>(staticFrame) });
        Assert.Throws<ArgumentException>(() => plain with { Abilities = Seq.Of<FrameDef>(linked) });
        Assert.Empty(plain.Abilities);
    }
}
