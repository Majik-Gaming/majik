using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The targeted row of the trigger product after a watched event (line-shape proof design 4.8a): targets are chosen as the
/// ability is put on the stack (CR 603.3d) and asked again as it resolves (CR 608.2b).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class TargetedTriggerRowInAGameTests
{
    private const string Head = "Whenever another creature you control enters";

    [Fact]
    public async Task WithNoLegalTargetTheAbilityIsNotPutOnTheStack()
    {
        using var game = Four();

        await Trigger(game, "destroy target artifact");

        Assert.Null(game.Services.Stack.Top);
    }

    [Fact]
    public async Task UpToOneGoesOnTheStackWithNoTargetAndDestroysNothing()
    {
        using var game = Four();

        game.Script(game.Alice).QueueTargets([]);
        var source = await Trigger(game, "destroy up to one target artifact");

        Assert.NotNull(game.Services.Stack.Top);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, source.Zone);
    }

    [Fact]
    public async Task ATargetThatLeftAndCameBackIsANewObjectAndSurvives()
    {
        using var game = Four();
        var trinket = Trinket(game, game.Bob);
        game.Script(game.Alice).QueueTargets([trinket]);
        await Trigger(game, "destroy target artifact");

        game.Leave(trinket, ZoneType.Hand);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(trinket, ZoneType.Hand, ZoneType.Battlefield, game.Bob);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, trinket.Zone);
    }

    // CR 608.2b: "an opponent controls" is asked again, and the permanent is yours by then.
    [Fact]
    public async Task ATargetThatCameUnderYourControlIsNoLongerAnOpponents()
    {
        using var game = Four();
        var trinket = Trinket(game, game.Bob);
        game.Script(game.Alice).QueueTargets([trinket]);
        await Trigger(game, "destroy target artifact an opponent controls");

        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(trinket, game.Alice));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, trinket.Zone);
    }

    // CR 115.1: "another" leaves the source out, though it is an artifact.
    [Fact]
    public async Task AnotherTargetIsNeverTheSource()
    {
        using var game = Four();

        var source = await Trigger(game, "destroy another target artifact", sourceIsAnArtifact: true);

        Assert.Null(game.Services.Stack.Top);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
    }

    // CR 113.7a: the ability on the stack does not need its source.
    [Fact]
    public async Task TheTargetIsDestroyedThoughTheSourceLeft()
    {
        using var game = Four();
        var trinket = Trinket(game, game.Bob);
        game.Script(game.Alice).QueueTargets([trinket]);
        var source = await Trigger(game, "destroy target artifact");

        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, trinket.Zone);
    }

    // The words that name another player, another chooser or a later step's target are not the product's.
    [Theory]
    [InlineData("destroy target artifact that player controls")]
    [InlineData("destroy target artifact of an opponent's choice")]
    [InlineData("destroy target creature and draw a card")]
    [InlineData("destroy two target artifacts")]
    [InlineData("destroy target creature. It can't be regenerated")]
    public void WordsOutsideTheRowsAreNotClaimed(string words)
    {
        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(
            $"{Head}, {words}.", TriggeredLineFamily.Host("this creature"), out _);

        Assert.True(frame is null || TriggeredLineFamily.ProofOf(frame) is null, words);
    }

    private static TestGame Four() => new(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
        carol: new(Deck: ScenarioKit.Library), dave: new(Deck: ScenarioKit.Library));

    private static Permanent Trinket(TestGame game, Player owner) => DestroyTargetInstructionGame.Trinket(game, owner);

    // Alice's source is on the battlefield, a creature of hers enters, and the trigger is put on the stack.
    private static async Task<Permanent> Trigger(TestGame game, string words, bool sourceIsAnArtifact = false)
    {
        var card = CardDefinition.Creature("Fixture Source", "", 2, 8).WithAbility(TriggerProductGame.Frame(Head, words));
        if (sourceIsAnArtifact) card.WithType(CardType.Artifact);
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(card.Build(), game.Alice));
        var held = TriggerEventGame.Creature(game, game.Alice, ZoneType.Hand);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(held, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        using (game.Game.EnterScope())
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        return source;
    }
}
