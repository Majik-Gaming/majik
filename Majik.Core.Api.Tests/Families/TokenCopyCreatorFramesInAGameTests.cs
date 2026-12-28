using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(ActivatedTokenCopyFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed class TokenCopyCreatorFramesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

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

    [Fact]
    public async Task AnActivationCanNameAnotherCreatorAndItsCopiedObject()
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), new TestSeat());
        var definition = Definition("Artifact", "{1}: " + Instruction);
        var source = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        var original = game.Place(game.Alice, "Serra Angel");
        var activation = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        game.AddMana(game.Alice, "1");
        Assert.True(await game.ActivateAsync(game.Alice, activation, game.Bob, original));
        await game.ResolveAsync();

        var token = Assert.IsType<Creature>(Assert.Single(game.Bob.Zones.Battlefield.CardsView));
        Assert.True(token.IsToken);
        Assert.Equal("Serra Angel", token.Name);
        Assert.True(new ActivatedTokenCopyFamily().ReadsNoLineYet);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsActivateForTheirOwnCopyAndPassAnOpponents(bool client)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), new TestSeat());
        var gift = Definition("Artifact", "{1}: " + Instruction.Replace("Target player", "Target opponent", StringComparison.Ordinal));
        game.Place(game.Alice, DefinitionBuild.Build(gift, game.Alice));
        game.Place(game.Alice, "Serra Angel");
        game.AddMana(game.Alice, "1");
        IPlayerAgent bot = client ? BotSeat.Create(game.Alice, "Default", 71, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        Assert.IsNotType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        var benefit = Definition("Artifact", "{1}: " + Instruction);
        var source = game.Place(game.Alice, DefinitionBuild.Build(benefit, game.Alice));
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(source, action.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();

        Assert.Empty(game.Bob.Zones.Battlefield.CardsView);
        Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), token => token.IsToken);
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

    private static CardDefinition Definition(string type, string text)
    {
        var card = new CardEntity
        {
            Name = "Copy Creator Fixture", TypeLine = type, Layout = "normal", ManaCost = "{U}", OracleText = text,
        };
        var generated = DefinitionGenerator.Generate(card);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        return generated.Card!.Definition;
    }
}
