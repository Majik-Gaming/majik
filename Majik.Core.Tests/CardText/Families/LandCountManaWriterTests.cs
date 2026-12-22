using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class LandCountManaWriterTests
{
    private const string Text = "{T}: Add {C}{C}. Activate only if you control five or more lands.";
    private static readonly LandCountManaFamily Family = new();

    [Fact]
    public void WritesTheFixedOutputAndTypedLandCountCondition()
    {
        var row = Card(Text);
        var reading = Assert.IsType<LineReading>(Family.Read(row, Text));
        Assert.Equal(Text, Family.TryRender(reading));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), row));
        var frame = Assert.IsType<TapManaDef>(Assert.Single(Family.Define(reading)!.Value));
        Assert.Equal(new ConditionDef.YouControlAtLeast(5, ObjectFilter.Is(CardType.Land)), frame.ActivationCondition);
        var writer = (IAbilitySourceWriter)Family;
        Assert.Contains("new ConditionDef.YouControlAtLeast(5, ObjectFilter.Is(CardType.Land))",
            writer.TryWriteAbility(frame, row.Name)!.Value.Call);
        Assert.Null(writer.TryWriteAbility(frame with
        {
            ActivationCondition = new ConditionDef.YouControlAtLeast(5, ObjectFilter.Is(CardType.Creature)),
        }, row.Name));
    }

    [Theory]
    [InlineData("{T}: Add {C}{C}. Spend this mana only to cast colorless spells. Activate only if you control seven or more lands.")]
    [InlineData("{T}: Add {C}{C}. Activate only if you control five or more creatures.")]
    [InlineData("{T}: Add {C}{C}. Activate only if an opponent controls five or more lands.")]
    [InlineData("{1}, " + Text)]
    [InlineData(Text + " Draw a card.")]
    [InlineData("This land has “" + Text + "”")]
    [InlineData("Station\n8+ | " + Text)]
    public void AChangedOrScopedLineDoesNotBindTheWholeFamily(string oracle)
    {
        var row = Card(oracle);
        Assert.DoesNotContain(PrintedLines.Of(row).Skip(1), printed => Family.Read(row, printed) is not null);
    }

    [Theory]
    [InlineData(Text, true)]
    [InlineData("Station\n8+ | " + Text, false)]
    [InlineData("This land has “Haste.\n" + Text + "”", false)]
    public void RawManaBindingUsesOnlyTheScopedTypedRead(string oracle, bool binds)
    {
        using var game = new TestGame();
        var row = Card("{T}: Add {G}.\n" + oracle);
        var source = game.Place(game.Alice, new Land(row.Name));
        OracleManaBinder.Bind(source, row, game.Alice);
        var mana = source.Abilities.OfType<ManaAbility>().ToArray();
        Assert.Equal(binds ? 2 : 1, mana.Length);
        Assert.True(Assert.Single(mana, ability => ability.ManaGenerated.Equals(ManaCost.Parse("G"))).CanActivate());
        Assert.Equal(ManaCost.Parse("G"), Assert.Single(OracleManaBinder.ParseTapManaCosts(row.OracleText)));
        if (!binds) return;
        var gated = Assert.Single(mana, ability => ability.ManaGenerated.Equals(ManaCost.Parse("CC")));
        Assert.Equal(5, gated.ConditionRead!.ControlledMinimum);
        Assert.False(gated.CanActivate());
    }

    private static CardEntity Card(string oracle) => new() { Name = "Count Fixture", TypeLine = "Land", OracleText = oracle };
}
