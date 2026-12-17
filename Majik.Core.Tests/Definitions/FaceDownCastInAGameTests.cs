using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Simulation;
using Majik.Core.Tests.CardText;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>
/// #5977, CR 702.37a — morph's price goes with the card: a card built from its printed text and one built from a
/// definition carry the same static ability once, a face-up copy has its own (CR 707.2), a face-down object and a copy
/// of one have none (CR 708.2), and a copy of the game keeps it. The card is still refused: nothing casts it face down
/// until #5979.
/// </summary>
public sealed class FaceDownCastInAGameTests
{
    private static FaceDownCastDef Morph(string cost) => new(FaceDownKind.Morph, new CostDef.Mana(cost));

    private static CardDefinition Morpher(string cost) =>
        CardDefinition.Creature("Fixture Morpher", "{2}{G}", 3, 3).WithAbility(Morph(cost)).Build();

    /// <summary>The one face-down cast ability of <paramref name="card"/>, its own.</summary>
    private static FaceDownCastAbility OwnAbility(ICard card)
    {
        var ability = card.Abilities.OfType<FaceDownCastAbility>().Should().ContainSingle().Which;
        ability.Source.Should().BeSameAs(card);
        return ability;
    }

    private static void HasNone(ICard card) => card.Abilities.OfType<FaceDownCastAbility>().Should().BeEmpty();

    [Theory]
    [InlineData("Proteus Machine", "{0}")]          // zero, an artifact creature
    [InlineData("Willbender", "{1}{U}")]            // one colour
    [InlineData("Sagu Mauler", "{3}{G}{U}")]        // two colours, beside other keywords
    [InlineData("Whetwheel", "{3}")]                // generic only, a noncreature artifact
    [InlineData("Zoetic Cavern", "{2}")]            // a land
    [InlineData("Lumithread Field", "{1}{W}")]      // an enchantment
    [InlineData("Akroma, Angel of Fury", "{3}{R}{R}{R}")]
    public void ACardBuiltFromItsText_HasTheAbilityOnce_WithItsPrintedPrice(string name, string cost)
    {
        using var game = new TestGame();

        var card = game.Place(game.Alice, name, ZoneType.Hand);

        var ability = OwnAbility(card);
        card.Abilities.OfType<KeywordAbility>().Should().ContainSingle(k => k.Keyword == "Morph");
        ability.Definition.Should().Be(Morph(cost));
        ability.Controller.Should().BeSameAs(game.Alice);
    }

    [Theory]
    [InlineData("Bane of the Living")]     // {X}{B}{B}
    [InlineData("Fathom Seer")]            // not mana
    [InlineData("Den Protector")]          // megamorph
    [InlineData("Bubble Smuggler")]        // disguise
    [InlineData("Grizzly Bears")]
    public void ACardWithoutAFixedManaMorphPrice_HasNoAbility(string name)
    {
        using var game = new TestGame();

        HasNone(game.Place(game.Alice, name, ZoneType.Hand));
    }

    /// <summary>A factory-built card gets the binder over what its factory built, so binding twice must add nothing.</summary>
    [Fact]
    public void BindingTheCardDataAgain_AddsNoSecondAbility()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Willbender", ZoneType.Hand);

        KeywordBinder.Bind(card, EmbeddedCardRepository.Shared.GetByName("Willbender")!, game.Alice);

        OwnAbility(card);
        card.Abilities.OfType<KeywordAbility>().Should().ContainSingle(k => k.Keyword == "Morph");
    }

    [Theory]
    [InlineData("Morph {2}{W}", "{2}{W}")]
    [InlineData("Morph {0} (You may cast this card face down.)", "{0}")]
    [InlineData("Morph {X}{B}{B}", null)]
    [InlineData("Morph {X}{X}{R}", null)]
    [InlineData("Morph {2}, Discard a card.", null)]
    [InlineData("Morph {2} and/or {G}", null)]
    [InlineData("LEVEL 2-3\nMorph {2}", null)]
    [InlineData("Morph—Discard a card.", null)]
    [InlineData("Morph {2} and then draw a card.", null)]
    [InlineData("Morph", null)]
    [InlineData("Megamorph {1}{G}", null)]
    [InlineData("Creatures you control have morph {2}.", null)]
    public void OnlyAWholeFixedManaLine_IsRead(string line, string? cost)
    {
        var read = PrintedKeywordLines.Parse(line).Select(FaceDownCastDef.Read).SingleOrDefault(frame => frame is not null);

        read.Should().Be(cost is null ? null : Morph(cost));
    }

    [Fact]
    public void ADefinitionCard_HasTheSameAbility_AndAChangedSymbolChangesIt()
    {
        using var game = new TestGame();

        var green = game.Place(game.Alice, (Card)DefinitionBuild.Build(Morpher("{2}{G}"), game.Alice), ZoneType.Hand);
        var blue = (Card)DefinitionBuild.Build(Morpher("{2}{U}"), game.Alice);

        green.Abilities.OfType<KeywordAbility>().Should().ContainSingle(k => k.Keyword == "Morph");
        OwnAbility(green).Definition.Should().Be(Morph("{2}{G}"));
        OwnAbility(blue).Definition.Should().NotBe(OwnAbility(green).Definition);
    }

    public static TheoryData<bool> Routes => [true, false];

    // The card to copy, on the battlefield: a definition card, or a pool card built from its text.
    private static Permanent OnBattlefield(TestGame game, bool definition) => (Permanent)(definition
        ? game.Place(game.Alice, (Card)DefinitionBuild.Build(Morpher("{3}{G}"), game.Alice))
        : game.Place(game.Alice, "Sagu Mauler"));

    private static string PriceOf(bool definition) => definition ? "{3}{G}" : "{3}{G}{U}";

    private static async Task<Permanent> CloneOf(TestGame game, Permanent original)
    {
        var clone = (Permanent)game.Game.CreateCard(game.Alice, "Clone");
        game.Script(game.Alice).QueueFromPile(_ => original);
        game.PushSpell(game.Alice, clone);
        await game.ResolveAsync();
        clone.Zone.Should().Be(ZoneType.Battlefield);
        return clone;
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ACloneOfAMorphCreature_HasTheSamePriceAsItsOwn(bool definition)
    {
        using var game = new TestGame();
        var original = OnBattlefield(game, definition);

        var clone = await CloneOf(game, original);

        OwnAbility(clone).Definition.Should().Be(Morph(PriceOf(definition)));
        ((Creature)clone).HasEffectiveKeyword("Morph").Should().BeTrue("the keyword is a copiable value (CR 707.2)");
        OwnAbility(original).Should().NotBeSameAs(OwnAbility(clone));
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void ATokenCopyOfAMorphCreature_HasTheSamePriceAsItsOwn(bool definition)
    {
        using var game = new TestGame();
        var original = OnBattlefield(game, definition);

        using var scope = game.Game.EnterScope();
        var token = TokenFactory.CreateCopies(original, game.Alice, 1, game.Services.Zones).Single();

        OwnAbility(token).Definition.Should().Be(Morph(PriceOf(definition)));
        ((Creature)token).HasEffectiveKeyword("Morph").Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task AFaceDownCreature_AndACloneOfIt_HaveNoPrice(bool definition)
    {
        using var game = new TestGame();
        var original = OnBattlefield(game, definition);
        original.MarkFaceDown();
        original.Abilities.Should().BeEmpty();

        var clone = await CloneOf(game, original);

        clone.IsFaceDown.Should().BeFalse("the copy is face up with the face-down values (CR 708.10)");
        ((Creature)clone).GetPower().Should().Be(2);
        ((Creature)clone).HasEffectiveKeyword("Morph").Should().BeFalse();
        clone.Abilities.Should().BeEmpty();

        original.TurnFaceUp();
        OwnAbility(original).Definition.Should().Be(Morph(PriceOf(definition)));
        HasNone(clone);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void AFaceDownCopy_RegainsOnlyTheCopiedPrice_WhenItHasAbilities(bool definition)
    {
        using var game = new TestGame();
        var original = OnBattlefield(game, definition);
        var copy = (Permanent)game.Place(game.Alice, "Willbender");
        var effects = game.Services.Effects;
        using var scope = game.Game.EnterScope();
        var copying = CopyEffects.RegisterCopy(effects, copy, original);
        OwnAbility(copy).Definition.Should().Be(Morph(PriceOf(definition)));

        copy.MarkFaceDown();
        copy.Abilities.Should().BeEmpty("a face-down copy has no printed abilities (CR 708.2a)");
        var fork = GameStateCloner.Clone(game.Players);
        var forked = (Permanent)fork.CardMap[copy.InstanceId];
        forked.Abilities.Should().BeEmpty();
        forked.TurnFaceUp();
        OwnAbility(forked).Definition.Should().Be(Morph(PriceOf(definition)));
        copy.IsFaceDown.Should().BeTrue();

        var loss = AbilityEffects.LoseAll(copy);
        effects.Register(loss);
        copy.TurnFaceUp();
        HasNone(copy);
        effects.Unregister(loss);
        OwnAbility(copy).Definition.Should().Be(Morph(PriceOf(definition)));
        effects.Unregister(copying);
        OwnAbility(copy).Definition.Should().Be(Morph("{1}{U}"));

        original.MarkFaceDown();
        CopyEffects.RegisterCopy(effects, copy, original);
        HasNone(copy);
        original.TurnFaceUp();
        HasNone(copy);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void ACopyOfTheGame_KeepsItsOwnBinding(bool definition)
    {
        using var game = new TestGame();
        var original = OnBattlefield(game, definition);
        var ability = OwnAbility(original);

        var fork = GameStateCloner.Clone(game.Players);

        var forked = (Card)fork.CardMap[original.InstanceId];
        forked.Should().NotBeSameAs(original);
        var its = OwnAbility(forked);
        its.Should().NotBeSameAs(ability);
        its.Definition.Should().Be(ability.Definition);
        its.Controller.Should().BeSameAs(fork.Players[0]);

        forked.RemoveAbility(its);
        OwnAbility(original).Should().BeSameAs(ability);
    }

    /// <summary>#5981 opens the gate, with the proof; the data alone makes nothing playable.</summary>
    [Theory]
    [InlineData("Sagu Mauler")]
    [InlineData("Zoetic Cavern")]
    [InlineData("Proteus Machine")]
    public void TheCardIsStillRefused(string name)
    {
        UnimplementedCards.TryGetCastWay(name, out var way).Should().BeTrue();
        way.Text.Should().Be("Morph");
    }

    [Fact]
    public void TheSourceWriter_WritesTheFrameAsABuilderCall_WithNoPrintedText()
    {
        var card = WriterTestKit.Hand(Morph("{2}{W}"));

        var text = DefinitionSource.Write(card);

        text.Should().Contain(".WithAbility(new FaceDownCastDef(FaceDownKind.Morph, new CostDef.Mana(\"{2}{W}\")))");
        text.Should().NotContain("Morph {");
    }
}
