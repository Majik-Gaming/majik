using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>
/// #5996, the whole line "{mana}, {T}, Sacrifice this artifact: Draw N cards." (CR 602.2b, 601.2h, 121.1, 113.7a, 400.7):
/// the shapes it reads, the near misses it must not, the render and the citation, the one definition it stands for and
/// the text the generator writes for it.
/// </summary>
[Trait("NotAGuard", "unit tests of the reader; the guards over the pool are ReaderGuardTests and ArtifactSacrificeDrawProofTests")]
public sealed class ArtifactSacrificeDrawFamilyTests
{
    private static readonly ArtifactSacrificeDrawFamily Family = new();

    private static string Line(string mana = "{1}{U}", string cards = "two cards", string self = "this artifact") =>
        $"{mana}, {{T}}, Sacrifice {self}: Draw {cards}.";

    private static CardEntity Rock(string typeLine = "Artifact", string? text = null, string name = "Fixture Rock") =>
        WriterTestKit.Row(name, typeLine, text ?? Line(), cost: "{2}", power: null, toughness: null);

    // ── What it reads ───────────────────────────────────────────────────

    [Theory]
    [InlineData("{1}{U}", "a card", 1)]
    [InlineData("{1}{U}", "two cards", 2)]
    [InlineData("{2}", "three cards", 3)]
    [InlineData("{3}{W}", "four cards", 4)]
    [InlineData("{W/U}{W/U}", "five cards", 5)]
    [InlineData("{W/U}{W/U}{W/U}{W/U}", "two cards", 2)]
    [InlineData("{G}", "a card", 1)]
    public void TheMana_AndTheCount_AreTheParameters(string mana, string cards, int count)
    {
        var line = Line(mana, cards);
        var reading = Family.Read(Rock(text: line), line);

        reading.Should().Be(new LineReading("artifact-sacrifice-draw", $"{mana};{count}", "this artifact"));
        Family.TryRender(reading!).Should().Be(line);
        Family.Cite(reading!).Should().StartWith("family:artifact-sacrifice-draw(");
    }

    [Fact]
    public void TheDefinition_IsTheFrameWithItsThreeCostsInPrintedOrder()
    {
        var reading = Family.Read(Rock(), Line())!;

        var ability = Family.Define(reading)!.Value.Single().Should().BeOfType<ActivatedAbilityDef>().Subject;

        ability.Costs.Should().Equal(new CostDef.Mana("{1}{U}"), new CostDef.TapSelf(), new CostDef.SacrificeSelf("this artifact"));
        ability.Effect.Should().Be(new EffectDef.Draw(new QuantityDef.Fixed(2)));
        ArtifactSacrificeDrawFamily.Of(ability).Should().Be(("{1}{U}", 2));
        ArtifactSacrificeDrawFamily.PrintedLine(ability).Should().Be(Line());
    }

    [Theory]
    [InlineData("{1}{U}", "a card", ArtifactSacrificeDrawFamily.One)]
    [InlineData("{1}{U}", "two cards", ArtifactSacrificeDrawFamily.SeveralPlain)]
    [InlineData("{W/U}{W/U}", "two cards", ArtifactSacrificeDrawFamily.SeveralHybrid)]
    [InlineData("{W/U}{W/U}", "a card", ArtifactSacrificeDrawFamily.One)]
    public void ThePartition_FollowsTheCountAndTheHybridMana(string mana, string cards, string partition) =>
        ArtifactSacrificeDrawFamily.PartitionOf(Family.Read(Rock(text: Line(mana, cards)), Line(mana, cards))!).Should().Be(partition);

    [Theory]
    [InlineData("Artifact")]
    [InlineData("Legendary Artifact")]
    [InlineData("Artifact — Clue")]
    [InlineData("Artifact Creature — Construct")]
    public void AnyArtifact_ReadsIt(string typeLine) =>
        Family.Read(Rock(typeLine), Line()).Should().NotBeNull();

    // ── What it refuses ─────────────────────────────────────────────────

    [Theory]
    [InlineData("{X}{U}", "two cards")]
    [InlineData("{1}{U}", "six cards")]
    [InlineData("{1}{U}", "no cards")]
    [InlineData("{1}{U}", "two cards.")]
    [InlineData("{1}{U}", "X cards")]
    [InlineData("{1}{U}", "a card for each creature you control")]
    [InlineData("1U", "two cards")]
    [InlineData("{1}{U} ", "two cards")]
    [InlineData("{T}", "two cards")]
    [InlineData("{1}{U}{T}", "two cards")]
    public void ADifferentManaOrCount_IsNotThisFamilys(string mana, string cards)
    {
        var line = Line(mana, cards);
        Family.Read(Rock(text: line), line).Should().BeNull();
    }

    [Theory]
    [InlineData("{1}{U}, {T}, Sacrifice this creature: Draw two cards.")]
    [InlineData("{1}{U}, {T}, Sacrifice this land: Draw two cards.")]
    [InlineData("{1}{U}, {T}, Sacrifice Fixture Rock: Draw two cards.")]
    [InlineData("{1}{U}, {T}, Sacrifice ~: Draw two cards.")]
    [InlineData("{1}{U}, {T}, Sacrifice an artifact: Draw two cards.")]
    [InlineData("{1}{U}, {T}, Sacrifice this artifact, Discard a card: Draw two cards.")]
    [InlineData("{1}{U}, {T}, Pay 1 life, Sacrifice this artifact: Draw two cards.")]
    [InlineData("{1}{U}, Sacrifice this artifact: Draw two cards.")]
    [InlineData("{T}, Sacrifice this artifact: Draw two cards.")]
    [InlineData("{1}{U}, Sacrifice this artifact, {T}: Draw two cards.")]
    [InlineData("{T}, {1}{U}, Sacrifice this artifact: Draw two cards.")]
    [InlineData("{1}{U}, {T}, Sacrifice this artifact: Draw two cards. Activate only as a sorcery.")]
    [InlineData("{1}{U}, {T}, Sacrifice this artifact: Draw two cards, then discard a card.")]
    [InlineData("{1}{U}, {T}, Sacrifice this artifact: Draw two cards. You lose 2 life.")]
    [InlineData("{1}{U}, {T}, Sacrifice this artifact: Target player draws two cards.")]
    [InlineData("{1}{U}, {T}, Sacrifice this artifact: You draw two cards.")]
    [InlineData("{1}{U}, {T}, Sacrifice this artifact: Scry 2.")]
    [InlineData("{1}{U}, {T}, sacrifice this artifact: Draw two cards.")]
    [InlineData("{1}{U}, {T}, Sacrifice this artifact: draw two cards.")]
    [InlineData("{1}{U}, {T}, Sacrifice this artifact: Draw two cards")]
    [InlineData("{1}{U}, {T}, Sacrifice this artifact: Draw two cards. (A reminder.)")]
    [InlineData("Boast — {1}{U}, {T}, Sacrifice this artifact: Draw two cards.")]
    [InlineData("{1}{U}, {T}, Sacrifice this artifact: Draw two cards.\n{1}{U}, {T}, Sacrifice this artifact: Draw two cards.")]
    public void ADifferentCostOrEffect_IsNotThisFamilys(string line) =>
        Family.Read(Rock(text: line), line).Should().BeNull();

    [Theory]
    [InlineData("Creature — Bird")]
    [InlineData("Enchantment")]
    [InlineData("Land")]
    [InlineData("Instant")]
    [InlineData("Planeswalker — Fixture")]
    public void ACardThatIsNoArtifact_IsNotThisFamilys(string typeLine) =>
        Family.Read(Rock(typeLine), Line()).Should().BeNull();

    [Fact]
    public void ANullCard_ReadsNothing() =>
        Family.Read(null, Line()).Should().BeNull();

    [Fact]
    public void ALineTheCardDoesNotPrint_IsNotRead() =>
        Family.Read(Rock(text: "Flying"), Line()).Should().BeNull();

    [Fact]
    public void ALineOfAnotherFace_IsNotRead()
    {
        var card = WriterTestKit.Row("Fixture Rock // Fixture Hall", "Artifact // Land", layout: "transform",
            power: null, toughness: null);
        card.Faces =
        [
            new CardEntityFace("Fixture Rock", "{2}", "Artifact", Line(), null, null),
            new CardEntityFace("Fixture Hall", null, "Land", null),
        ];

        Family.Read(card, Line()).Should().BeNull("a two-faced card's line holds in its face's own state (CR 711.2)");
        Family.Read(card, "Fixture Rock: " + Line()).Should().BeNull();
    }

    [Fact]
    public void AReadingOfAnotherFamily_OrOfOddParameters_HasNoRenderAndNoDefinition()
    {
        foreach (var bad in new[]
                 {
                     new LineReading("landfall-pump", "{1}{U};2", "this artifact"),
                     new LineReading("artifact-sacrifice-draw", "{1}{U};6", "this artifact"),
                     new LineReading("artifact-sacrifice-draw", "{1}{U};0", "this artifact"),
                     new LineReading("artifact-sacrifice-draw", "{X}{U};2", "this artifact"),
                     new LineReading("artifact-sacrifice-draw", "{1}{U}", "this artifact"),
                     new LineReading("artifact-sacrifice-draw", ";2", "this artifact"),
                     new LineReading("artifact-sacrifice-draw", "{1}{U};2", "this creature"),
                     new LineReading("artifact-sacrifice-draw", "{1}{U};2", "this artifact", "more"),
                 })
        {
            Family.TryRender(bad).Should().BeNull(bad.ToString());
            Family.Define(bad).Should().BeNull(bad.ToString());
        }
    }

    [Fact]
    public void AnAbilityThatIsNotExactlyTheFrame_IsNotRecognised()
    {
        var mana = new CostDef.Mana("{1}{U}");
        var all = Seq.Of<CostDef>(mana, new CostDef.TapSelf(), new CostDef.SacrificeSelf("this artifact"));
        var draw = new EffectDef.Draw(new QuantityDef.Fixed(2));
        ActivatedAbilityDef Make(Seq<CostDef>? costs = null, EffectDef? effect = null, TimingDef? timing = null) =>
            new(costs ?? all, Seq.Of<TargetSpec>(), effect ?? draw, timing ?? TimingDef.AnyTime);

        ArtifactSacrificeDrawFamily.Of(Make()).Should().Be(("{1}{U}", 2));
        ArtifactSacrificeDrawFamily.Of(Make(costs: Seq.Of<CostDef>(mana, new CostDef.TapSelf()))).Should().BeNull();
        ArtifactSacrificeDrawFamily.Of(Make(effect: new EffectDef.Draw(new QuantityDef.Fixed(6)))).Should().BeNull();
        ArtifactSacrificeDrawFamily.Of(Make(effect: new EffectDef.Draw(new QuantityDef.Fixed(0)))).Should().BeNull();
        ArtifactSacrificeDrawFamily.Of(Make(timing: TimingDef.Sorcery)).Should().BeNull();
        ArtifactSacrificeDrawFamily.Of(Make(costs: Seq.Of<CostDef>(mana, new CostDef.TapSelf(), new CostDef.SacrificeSelf())))
            .Should().BeNull("another spelling of the source is another line");
    }

    [Fact]
    public void TheFrameOfALine_IsOnlyForALineThisFamilyReads()
    {
        ArtifactSacrificeDrawFamily.Frame(Rock(), Line()).Should().NotBeNull();
        ArtifactSacrificeDrawFamily.Frame(Rock("Creature — Bird"), Line()).Should().BeNull();
        ArtifactSacrificeDrawFamily.Frame(Rock(), Line(cards: "six cards")).Should().BeNull();
        ArtifactSacrificeDrawFamily.Frame(Rock(), "Flying").Should().BeNull();
    }
}
