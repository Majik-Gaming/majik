using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class TokenCopyCreatorFramesInAGameTests
{
    private const string Instruction = "Target player creates a token that's a copy of target creature you control.";

    [Theory]
    [InlineData("Sorcery", Instruction)]
    [InlineData("Instant", "Choose one —\n• " + Instruction + "\n• Draw a card.")]
    public async Task SpellAndModeAskForTheCreatorAndOriginalSeparately(string type, string text)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), new TestSeat());
        var definition = Definition(type, text);
        var spell = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        var original = game.Place(game.Alice, "Serra Angel");
        game.AddMana(game.Alice, "U");
        if (type == "Instant") game.Script(game.Alice).QueueMode(0);
        Assert.True(await game.CastAsync(game.Alice, spell, game.Bob, original));
        await game.ResolveAsync();

        Assert.Equal("Serra Angel", Assert.Single(game.Bob.Zones.Battlefield.CardsView).Name);
        Assert.Same(original, Assert.Single(game.Alice.Zones.Battlefield.CardsView));
    }

    [Theory]
    [InlineData("Target player", true)]
    [InlineData("Target opponent", false)]
    public async Task TheKickedInstructionIsValuedForItsOwnCreator(string recipient, bool worthwhile)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), new TestSeat());
        var copy = Instruction.Replace("Target player", recipient, StringComparison.Ordinal).TrimEnd('.');
        var definition = Definition("Sorcery", $"Kicker {{1}}\nDraw a card. If this spell was kicked, {SliceInfo.Lower(copy)} instead.");
        var spell = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        var original = game.Place(game.Alice, "Serra Angel");
        var cost = new KickerAdditionalCost(spell, ManaCost.Parse("{1}"));
        game.AddMana(game.Alice, "1U");
        Assert.Equal(worthwhile, CastJudge.WorthKicking(game.Context(game.Alice), spell, [cost]));

        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueTargets([original]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [], AdditionalCosts: [cost])));
        await game.ResolveAsync();
        Assert.Equal("Serra Angel", Assert.Single(game.Bob.Zones.Battlefield.CardsView).Name);
    }

    /// <summary>CR 109.5, 608.2h: each printed creator, for a creature the third seat took from the fourth. The numbers are the
    /// tokens of the caster, the second, the third and the fourth seat.</summary>
    [Theory]
    [InlineData("Each player creates a token that's a copy of target creature.", 1, 1, 1, 1)]
    [InlineData("Each opponent creates a token that's a copy of target creature.", 0, 1, 1, 1)]
    [InlineData("Each other player creates a token that's a copy of target creature.", 0, 1, 1, 1)]
    [InlineData("You create a token that's a copy of target creature.", 1, 0, 0, 0)]
    [InlineData("Exile target creature. Its controller creates a token that's a copy of it.", 0, 0, 1, 0)]
    [InlineData("Exile target creature. Each player other than its controller creates a token that's a copy of it.", 1, 1, 0, 1)]
    [InlineData("Exile target creature. Each opponent creates a token that's a copy of it.", 0, 1, 1, 1)]
    [InlineData("Exile target creature. Create a token that's a copy of it.", 1, 0, 0, 0)]
    public async Task EachPrintedCreatorGetsTheCopy(string text, params int[] tokens)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(), new TestSeat(), dave: new TestSeat());
        var original = ScenarioKit.Steal(game, game.Players[3], game.Carol, "Serra Angel");
        var spell = game.Place(game.Alice, DefinitionBuild.Build(Definition("Sorcery", text), game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "U");
        Assert.True(await game.CastAsync(game.Alice, spell, original));
        await game.ResolveAsync();

        Assert.Equal(tokens, game.Players.Select(player => player.Zones.Battlefield.CardsView
            .OfType<Permanent>().Count(card => card.IsToken && card.Name == "Serra Angel" && card.Owner == player)));
    }

    /// <summary>"Its" is what the sentence named before. Beside a target or the source it is another object than the original, whose
    /// controller the instruction doesn't hold, so the line is not read.</summary>
    [Theory]
    [InlineData("Whenever a creature dies, its controller creates a token that's a copy of target creature.", false)]
    [InlineData("Whenever another creature dies, each player other than its controller creates a token that's a copy of this creature.", false)]
    [InlineData("Whenever a nontoken creature enters, its controller creates a token that's a copy of that creature.", true)]
    public void ItsControllerIsTheOriginalsOnlyWhereItNamesTheOriginal(string text, bool read) =>
        Assert.Equal(read, Generate("Creature — Bear", text).Card is not null);

    /// <summary>CR 704.5j: of five legendary copies one player keeps one.</summary>
    [Fact]
    public void FiveLegendaryCopiesAreWorthOne()
    {
        using var game = new TestGame();
        var legend = game.Place(game.Bob, "Isamaru, Hound of Konda");
        double? Worth(int count) => TokenCopyPolicy.Worth(
            new EffectDef.CreateTokenCopies(new CopiedObject.Target(0), new QuantityDef.Fixed(count)), game.Context(game.Alice), _ => [legend]);

        Assert.True(Worth(1) > 0);
        Assert.Equal(Worth(1), Worth(5));
    }

    private static CardDefinition Definition(string type, string text)
    {
        var generated = Generate(type, text);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        return generated.Card!.Definition;
    }

    private static GenerationResult Generate(string type, string text) => DefinitionGenerator.Generate(new CardEntity
    {
        Name = "Copy Creator Fixture", TypeLine = type, Layout = "normal", ManaCost = "{U}", OracleText = text,
        Power = type.StartsWith("Creature", StringComparison.Ordinal) ? "2" : null,
        Toughness = type.StartsWith("Creature", StringComparison.Ordinal) ? "2" : null,
    });
}
