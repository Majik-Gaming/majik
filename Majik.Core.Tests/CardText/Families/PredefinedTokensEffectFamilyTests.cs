using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Tokens;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>
/// #6569 — "create a Treasure token", "create two tapped Powerstone tokens" and "investigate" (CR 111.10, 701.7a, 701.16a)
/// as one effect any frame reads: the grammar reads each wording whole, renders it back as printed, refuses every word the
/// node does not carry, and the node refuses a token that is not made this way.
/// </summary>
[Trait("NotAGuard", "unit tests of one effect family's reader and writer")]
public sealed class PredefinedTokensEffectFamilyTests
{
    private static CardEntity Source(string type = "Creature — Bird") => new() { Name = "Zz Fixture Warden", TypeLine = type };

    private static EffectDef? Read(string text) =>
        Grammar.Engine.Start().Read<EffectDef>(NodeKind.Effect, new Phrase(text));

    private static string Render(EffectDef node) => Grammar.Engine.Start().Render(NodeKind.Effect, node);

    private static EffectDef.CreatePredefinedTokens Tokens(int count, PredefinedToken token, bool tapped = false) =>
        new(QuantityDef.Of(count), token, tapped);

    [Theory]
    [InlineData("create a Treasure token", 1, "Treasure", false)]
    [InlineData("Create a Treasure token", 1, "Treasure", false)]
    [InlineData("create two Treasure tokens", 2, "Treasure", false)]
    [InlineData("create three Food tokens", 3, "Food", false)]
    [InlineData("create a Clue token", 1, "Clue", false)]
    [InlineData("create a Blood token", 1, "Blood", false)]
    [InlineData("create a tapped Powerstone token", 1, "Powerstone", true)]
    [InlineData("create two tapped Powerstone tokens", 2, "Powerstone", true)]
    [InlineData("create ten tapped Treasure tokens", 10, "Treasure", true)]
    [InlineData("create a Lander token", 1, "Lander", false)]
    [InlineData("create a Junk token", 1, "Junk", false)]
    [InlineData("create a Map token", 1, "Map", false)]
    [InlineData("create a Gold token", 1, "Gold", false)]
    [InlineData("create a Shard token", 1, "Shard", false)]
    [InlineData("create an Incubator token", 1, "Incubator", false)]
    [InlineData("create a tapped Incubator token", 1, "Incubator", true)]
    public void AWording_IsReadWhole_AndRendersBackInLowerCase(string text, int count, string token, bool tapped)
    {
        var node = Read(text);

        node.Should().Be(Tokens(count, PredefinedToken.Named(token), tapped));
        Render(node!).Should().Be(char.ToLowerInvariant(text[0]) + text[1..]);
    }

    [Theory]
    [InlineData("investigate", 1)]
    [InlineData("Investigate", 1)]
    [InlineData("investigate twice", 2)]
    [InlineData("investigate three times", 3)]
    public void Investigate_IsTheCluesInvestigation_NotTheCreationOfAClueByName(string text, int count)
    {
        var node = Read(text);

        node.Should().Be(new EffectDef.CreatePredefinedTokens(QuantityDef.Of(count), PredefinedToken.Clue, Investigate: true));
        node.Should().NotBe(Tokens(count, PredefinedToken.Clue), "\"whenever you investigate\" sees the one and not the other (CR 701.16a)");
        Render(node!).Should().Be(char.ToLowerInvariant(text[0]) + text[1..]);
    }

    [Theory]
    [InlineData("create a Treasure tokens")]
    [InlineData("create two Treasure token")]
    [InlineData("create an Treasure token")]
    [InlineData("create a Incubator token")]
    [InlineData("create an tapped Treasure token")]
    [InlineData("create one Treasure token")]
    [InlineData("create eleven Treasure tokens")]
    [InlineData("create X Treasure tokens")]
    [InlineData("create that many Treasure tokens")]
    [InlineData("create a number of Treasure tokens equal to the number of opponents you have")]
    [InlineData("create a Treasure token for each creature you control")]
    [InlineData("create your choice of a Treasure token or a Food token")]
    [InlineData("create a Treasure token, then sacrifice this creature")]
    [InlineData("you create a Treasure token")]
    [InlineData("each opponent creates a Treasure token")]
    [InlineData("create a Cursed Role token")]
    [InlineData("create a Mutagen token")]
    [InlineData("investigate four times")]
    [InlineData("incubate 2")]
    [InlineData("draw two cards and create two Treasure tokens")]
    [InlineData("create a Treasure token.")]
    [InlineData("")]
    public void AWordTheNodeDoesNotCarry_IsNotRead(string text) => Read(text).Should().BeNull();

    [Fact]
    public void AListOfPredefinedTokensIsReadByTheGroupedCreationNode()
    {
        const string text = "create a Treasure token and a Food token";

        var node = Read(text);

        node.Should().BeOfType<EffectDef.CreateTokensTogether>().Which.Parts.Should().Equal(
            Tokens(1, PredefinedToken.Treasure), Tokens(1, PredefinedToken.Food));
        Render(node!).Should().Be(text);
    }

    [Fact]
    public void ACreatureToken_IsReadByItsOwnEffectNode()
    {
        const string text = "create a 1/1 white Human creature token";

        var node = Read(text);

        node.Should().BeOfType<EffectDef.CreateCreatureTokens>();
        Render(node!).Should().Be(text);
    }

    [Fact]
    public void AnActivatedAbility_ReadsItsEffect_AndPrintsTheLineBack()
    {
        var line = "{T}: Create a Treasure token.";

        var frame = Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(line, Source("Artifact"), out _);

        frame.Should().NotBeNull();
        frame!.Effect.Should().Be(Tokens(1, PredefinedToken.Treasure));
        Grammar.Engine.Start().Render(NodeKind.Ability, frame).Should().Be(line);
    }

    [Theory]
    [InlineData("{4}, {T}: Investigate.")]
    [InlineData("{4}, {T}: Create a tapped Powerstone token.")]
    [InlineData("{1}, Sacrifice another creature: Create two Treasure tokens.")]
    public void AnActivatedAbilityWithCosts_PrintsBackAsPrinted(string line)
    {
        var frame = Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(line, Source(), out _);

        frame.Should().NotBeNull();
        frame!.Effect.Should().BeOfType<EffectDef.CreatePredefinedTokens>();
        Grammar.Engine.Start().Render(NodeKind.Ability, frame).Should().Be(line);
    }

    [Theory]
    [InlineData("Whenever this creature attacks, create a Treasure token.", nameof(TriggerDef.AttacksSelf))]
    [InlineData("When this creature enters, investigate.", nameof(TriggerDef.EntersSelf))]
    [InlineData("At the beginning of your end step, create a tapped Powerstone token.", nameof(TriggerDef.YourStep))]
    [InlineData("Whenever a land you control enters, create two Food tokens.", nameof(TriggerDef.ObjectEnters))]
    public void ATriggeredAbility_ReadsItsEffect_AndPrintsTheLineBack(string line, string trigger)
    {
        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, Source(), out _);

        frame.Should().NotBeNull();
        frame!.When.GetType().Name.Should().Be(trigger);
        frame.Effect.Should().BeOfType<EffectDef.CreatePredefinedTokens>();
        var session = Grammar.Engine.Start();
        session.UseTargets([.. frame.Targets]);
        session.Render(NodeKind.Ability, frame).Should().Be(line);
    }

    [Fact]
    public void ALineThePredefinedTokenFamilyReadsWhole_IsNotClaimedByTheTriggeredLineFamilyToo()
    {
        var card = Source();
        var line = "When this creature enters, create a Treasure token.";
        card.OracleText = line;

        new PredefinedTokenFamily().Read(card, line).Should().NotBeNull();
        new TriggeredLineFamily().Read(card, line).Should().BeNull("a line is read whole by one family only");
    }

    [Fact]
    public void AnAttackThatMakesATokenIsClaimedByTheTriggeredFamily_WhoseProductGamesSeeTheToken()
    {
        const string line = "Whenever this creature attacks, create a Treasure token.";
        var card = Source();
        card.OracleText = line;
        new TriggeredLineFamily().Read(card, line).Should().NotBeNull();
    }

    [Fact]
    public void ARole_IsNotThisNodes_ItIsCreatedAttachedToACreature()
    {
        var create = () => new EffectDef.CreatePredefinedTokens(QuantityDef.Of(1), PredefinedToken.CursedRole);

        create.Should().Throw<ArgumentException>().WithMessage("*attached to a creature*");
    }

    [Theory]
    [InlineData("Treasure", false)]
    [InlineData("Clue", true)]
    public void ToInvestigate_IsToCreateAnUntappedClue(string token, bool tapped)
    {
        var create = () => new EffectDef.CreatePredefinedTokens(QuantityDef.Of(1), PredefinedToken.Named(token), tapped, Investigate: true);

        create.Should().Throw<ArgumentException>().WithMessage("*untapped Clue*");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public void ACountTheFamilyDoesNotWrite_CannotBeRendered(int count)
    {
        var node = Tokens(count, PredefinedToken.Treasure);

        var render = () => Render(node);

        render.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData("create X Treasure tokens", false)]
    [InlineData("create X tapped Treasure tokens, where X is the number of creature cards in your graveyard", true)]
    public void AnnouncedAndCountedAmountsRoundTripInTokenBatches(string words, bool counted)
    {
        var frame = Grammar.Engine.Start().Read<EffectDef>(NodeKind.Effect, new Phrase(words) { ReadsTokenBatchAmount = true });
        var node = Assert.IsType<EffectDef.CreatePredefinedTokens>(frame);
        Assert.Equal(PredefinedToken.Treasure, node.Token);
        Assert.Equal(counted, node.Tapped);
        if (counted) Assert.IsType<QuantityDef.InView>(node.Count);
        else Assert.Equal(QuantityDef.AnnouncedX, node.Count);
        Assert.Equal(words, Render(node));
        Assert.Null(Read(words));
    }

    [Theory]
    [InlineData(1, "Treasure", false, false, "new EffectDef.CreatePredefinedTokens(new QuantityDef.Fixed(1), PredefinedToken.Treasure)")]
    [InlineData(2, "Powerstone", true, false,
        "new EffectDef.CreatePredefinedTokens(new QuantityDef.Fixed(2), PredefinedToken.Powerstone, Tapped: true)")]
    [InlineData(1, "Clue", false, true,
        "new EffectDef.CreatePredefinedTokens(new QuantityDef.Fixed(1), PredefinedToken.Clue, Investigate: true)")]
    public void TheNode_IsWrittenAsItsOwnCall(int count, string token, bool tapped, bool investigate, string expected)
    {
        var writer = new DefinitionSourceWriter("Zz Fixture Warden");
        var node = new EffectDef.CreatePredefinedTokens(QuantityDef.Of(count), PredefinedToken.Named(token), tapped, investigate);

        node.SourceIn(writer).Should().Be(expected);
        writer.Namespaces.Should().Contain("Majik.Core.Tokens");
    }

    [Fact]
    public void TheFamily_NamesTheItemThatOwnsIt_AndTheRulesItRestsOn()
    {
        var family = new PredefinedTokensEffectFamily();

        family.Id.Should().Be("effect.create-predefined-tokens");
        family.Kind.Should().Be(NodeKind.Effect);
        family.Info.Item.Should().Be("Majik-Gaming/majik#6569");
        family.Info.Rules.Should().Contain(["CR 111.10", "CR 111.2", "CR 614.16", "CR 701.16a"]);
    }
}
