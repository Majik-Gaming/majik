using Majik.Bot;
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

    // CR 608.2b: the one target is illegal, so the ability does not resolve and the joined step does not happen either.
    [Theory]
    [InlineData("destroy target artifact and you gain 2 life")]
    [InlineData("draw a card, then destroy target artifact")]
    public async Task WithItsTargetGoneNoStepOfAJoinedInstructionHappens(string words)
    {
        using var game = Four();
        var trinket = Trinket(game, game.Bob);
        game.Script(game.Alice).QueueTargets([trinket]);
        await Trigger(game, words);
        var hand = game.Alice.Zones.Hand.GetCards().Count();

        game.Leave(trinket, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal((20, hand), (game.Alice.LifeTotal, game.Alice.Zones.Hand.GetCards().Count()));
    }

    // CR 608.2b is of an ability that has targets: with none chosen for "up to one", the other step happens.
    [Fact]
    public async Task WithNoTargetChosenTheOtherStepHappens()
    {
        using var game = Four();
        var trinket = Trinket(game, game.Bob);
        game.Script(game.Alice).QueueTargets([]);
        await Trigger(game, "destroy up to one target artifact. You gain 2 life");

        await game.ResolveAsync();

        Assert.Equal((22, ZoneType.Battlefield), (game.Alice.LifeTotal, trinket.Zone));
    }

    // CR 608.2c: an indestructible target is legal and stays; what is joined to it happens.
    [Fact]
    public async Task AnIndestructibleTargetStaysAndTheOtherStepHappens()
    {
        using var game = Four();
        var citadel = game.Place(game.Bob, "Darksteel Citadel");
        game.Script(game.Alice).QueueTargets([citadel]);
        await Trigger(game, "destroy target artifact and you gain 2 life");

        await game.ResolveAsync();

        Assert.Equal((22, ZoneType.Battlefield), (game.Alice.LifeTotal, citadel.Zone));
    }

    // CR 702.16b: the source is black, so it may target the other creature only.
    [Fact]
    public async Task ACreatureWithProtectionFromTheSourcesColourIsNotOffered()
    {
        using var game = Four();
        var (knight, bears) = (game.Place(game.Bob, "White Knight"), game.Place(game.Bob, "Grizzly Bears"));
        IReadOnlyList<object>? seen = null;
        game.Script(game.Alice).OtherTargets = request => { seen = request.LegalCandidates; return []; };

        await Trigger(game, "destroy up to one target creature", cost: "{B}");

        Assert.Contains(bears, seen!);
        Assert.DoesNotContain(knight, seen!);
    }

    // CR 702.18a, 702.11b: what may not be targeted is not offered. Your own hexproof permanent is.
    [Theory]
    [InlineData("shroud", false, false)]
    [InlineData("shroud", true, false)]
    [InlineData("hexproof", false, false)]
    [InlineData("hexproof", true, true)]
    public async Task APermanentThatCannotBeTargetedIsNotOffered(string keyword, bool yours, bool offered)
    {
        using var game = Four();
        var definition = CardDefinition.Creature("Fixture Warded", "", 2, 2).WithKeyword(keyword);
        var warded = (Permanent)game.Place(yours ? game.Alice : game.Bob,
            (Card)DefinitionBuild.Build(definition.Build(), yours ? game.Alice : game.Bob));
        IReadOnlyList<object>? seen = null;
        game.Script(game.Alice).OtherTargets = request => { seen = request.LegalCandidates; return []; };

        await Trigger(game, "destroy up to one target creature", cost: "{B}");

        Assert.Equal(offered, seen?.Contains(warded) ?? false);
    }

    // CR 702.21a: ward is asked of the trigger's controller, who cannot pay: the ability is countered.
    [Fact]
    public async Task AWardedTargetWhosePriceIsNotPaidSurvives()
    {
        using var game = Four();
        var raptor = game.Place(game.Bob, "Hulking Raptor");
        game.Script(game.Alice).QueueTargets([raptor]);
        await Trigger(game, "destroy target creature and you gain 2 life");

        await game.ResolveAsync();

        Assert.Equal((20, ZoneType.Battlefield), (game.Alice.LifeTotal, raptor.Zone));
    }

    // CR 603.3b, 101.4: the active player's ability goes on the stack first, so the other player's is on top. Each has its own
    // target.
    [Fact]
    public async Task TheAbilitiesOfTwoPlayersGoOnTheStackInTurnOrder()
    {
        using var game = Four();
        var (yours, theirs) = (Trinket(game, game.Alice), Trinket(game, game.Bob));
        var other = CardDefinition.Creature("Fixture Rival", "", 2, 8).WithAbility(
            TriggerProductGame.Frame("Whenever a creature an opponent controls enters", "destroy target artifact an opponent controls"));
        game.Place(game.Bob, (Card)DefinitionBuild.Build(other.Build(), game.Bob));
        game.Script(game.Alice).QueueTargets([theirs]);
        game.Script(game.Bob).QueueTargets([yours]);

        await Trigger(game, "destroy target artifact an opponent controls");

        Assert.Same(game.Bob, game.Services.Stack.Top!.Controller);
        await game.ResolveAsync();
        Assert.Equal((ZoneType.Graveyard, ZoneType.Graveyard), (yours.Zone, theirs.Zone));
    }

    // The words that name another player, another chooser or a later step's target are not the product's.
    [Theory]
    [InlineData("destroy target artifact that player controls")]
    [InlineData("destroy target artifact of an opponent's choice")]
    [InlineData("destroy target creature and destroy target artifact")]
    [InlineData("you may destroy target creature and draw a card")]
    [InlineData("destroy target creature. Its controller loses 2 life")]
    [InlineData("destroy two target artifacts")]
    [InlineData("destroy up to three target creatures")]
    [InlineData("exile target creature. Its controller loses 2 life")]
    [InlineData("exile target artifact that player controls")]
    [InlineData("exile any number of target creatures")]
    [InlineData("exile up to two target creatures of an opponent's choice")]
    public void WordsOutsideTheRowsAreNotClaimed(string words)
    {
        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(
            $"{Head}, {words}.", TriggeredLineFamily.Host("this creature"), out _);

        Assert.True(frame is null || TriggeredLineFamily.ProofOf(frame) is null, words);
    }

    // The exact set offered for each words, with a permanent of each kind on each side (CR 115.1, 601.2c).
    [Theory]
    [InlineData("exile up to one target creature", "their creature, your creature")]
    [InlineData("exile up to two target creatures", "their creature, your creature")]
    [InlineData("destroy up to two target creatures. They can't be regenerated", "their creature, your creature")]
    [InlineData("exile up to one target artifact", "their artifact, your artifact")]
    [InlineData("exile up to one target artifact an opponent controls", "their artifact")]
    [InlineData("exile up to one other target creature", "their creature, your creature")]
    public async Task TheTargetsOfferedAreTheOnesTheWordsName(string words, string expected)
    {
        using var game = Four();
        var named = new (string Name, Permanent It)[]
        {
            ("their artifact", Trinket(game, game.Bob)), ("your artifact", Trinket(game, game.Alice)),
            ("their creature", TriggerEventGame.Creature(game, game.Bob)),
            ("your creature", TriggerEventGame.Creature(game, game.Alice)),
        };
        IReadOnlyList<object>? seen = null;
        game.Script(game.Alice).OtherTargets = request => { seen = request.LegalCandidates; return []; };

        var source = await Trigger(game, words);

        var offered = named.Where(one => seen!.Contains(one.It)).Select(one => one.Name).Order().ToList();
        Assert.Equal(expected.Split(", "), offered);
        // The source and the creature whose entry this was are creatures too: "other" leaves only the source out (CR 115.1).
        if (words.Contains("creature", StringComparison.Ordinal))
            Assert.Equal(!words.Contains("other", StringComparison.Ordinal), seen!.Contains(source));
    }

    // CR 608.2b: one of two targets left, so the other is still exiled.
    [Theory]
    [InlineData("exile two target creatures", ZoneType.Exile)]
    [InlineData("destroy up to two target creatures", ZoneType.Graveyard)]
    public async Task OneOfTwoTargetsGoneTheOtherStillMoves(string words, ZoneType to)
    {
        using var game = Four();
        var (gone, stays) = (TriggerEventGame.Creature(game, game.Bob), TriggerEventGame.Creature(game, game.Carol));
        game.Script(game.Alice).QueueTargets([gone, stays]);
        await Trigger(game, words);

        game.Leave(gone, ZoneType.Hand);
        await game.ResolveAsync();

        Assert.Equal((ZoneType.Hand, to), (gone.Zone, stays.Zone));
    }

    // CR 702.12b, 701.13a: indestructible is destroyed by nothing and exiled all the same.
    [Theory]
    [InlineData("destroy target artifact", ZoneType.Battlefield)]
    [InlineData("exile target artifact", ZoneType.Exile)]
    public async Task IndestructibleStopsDestructionAndNotExile(string words, ZoneType ends)
    {
        using var game = Four();
        var citadel = game.Place(game.Bob, "Darksteel Citadel");
        game.Script(game.Alice).QueueTargets([citadel]);
        await Trigger(game, words);

        await game.ResolveAsync();

        Assert.Equal(ends, citadel.Zone);
    }

    // CR 701.19a, 701.19c: a shield saves the creature from "destroy", and not when it can't be regenerated.
    [Theory]
    [InlineData("destroy target creature", ZoneType.Battlefield)]
    [InlineData("destroy target creature. It can't be regenerated", ZoneType.Graveyard)]
    public async Task ARegenerationShieldSavesOnlyWhereRegenerationIsAllowed(string words, ZoneType ends)
    {
        using var game = Four();
        var creature = TriggerEventGame.Creature(game, game.Bob);
        game.Script(game.Alice).QueueTargets([creature]);
        await Trigger(game, words);
        creature.AddRegenerationShield();

        await game.ResolveAsync();

        Assert.Equal(ends, creature.Zone);
    }

    // CR 603.10a: two destroyed together each see the other die.
    [Fact]
    public async Task TwoTargetsDieTogetherAndSeeEachOther()
    {
        using var game = Four();
        var watcher = CardDefinition.Creature("Fixture Mourner", "", 1, 4)
            .WithAbility(TriggerProductGame.Frame("Whenever another creature you control dies", "you gain 1 life"));
        var victims = Enumerable.Range(0, 2)
            .Select(_ => (Permanent)game.Place(game.Bob, (Card)DefinitionBuild.Build(watcher.Build(), game.Bob))).ToArray();
        game.Script(game.Alice).QueueTargets([.. victims]);
        await Trigger(game, "destroy two target creatures");

        await game.ResolveAsync();

        Assert.Equal(22, game.Bob.LifeTotal);
    }

    // CR 603.3d, 603.5: a bot takes a removal it must take, and takes none of its own where "up to" or "you may" lets it.
    [Theory]
    [InlineData("exile up to one target creature", ZoneType.Battlefield)]
    [InlineData("destroy up to two target creatures", ZoneType.Battlefield)]
    [InlineData("you may exile target creature", ZoneType.Battlefield)]
    [InlineData("you may destroy target creature", ZoneType.Battlefield)]
    [InlineData("exile target creature", ZoneType.Exile)]
    public async Task ABotHarmsItsOwnCreatureOnlyWhereItMust(string words, ZoneType ends)
    {
        using var game = Four();
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 7)));
        TriggerEventGame.Creature(game, game.Alice);
        await EnterWithTheSeatsOwnAgents(game, words);
        // Three creatures of hers are on the battlefield: the source, this one and the one whose entry it was.
        Assert.Equal(ends == ZoneType.Battlefield ? 3 : 2,
            game.Alice.Zones.Battlefield.GetCards().Count(card => card is Permanent));
    }

    [Theory]
    [InlineData("you may exile target creature")]
    [InlineData("exile up to one target creature")]
    public async Task ABotTakesAnOpponentsCreature(string words)
    {
        using var game = Four();
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 7)));
        var theirs = TriggerEventGame.Creature(game, game.Bob);
        await EnterWithTheSeatsOwnAgents(game, words);

        Assert.Equal(ZoneType.Exile, theirs.Zone);
    }

    // The source is out, a creature of Alice's enters and the trigger is put and resolved by the seats' own agents.
    private static async Task EnterWithTheSeatsOwnAgents(TestGame game, string words)
    {
        var card = CardDefinition.Creature("Fixture Source", "", 2, 8).WithAbility(TriggerProductGame.Frame(Head, words));
        game.Place(game.Alice, (Card)DefinitionBuild.Build(card.Build(), game.Alice));
        game.Enter(game.Alice, TriggerEventGame.Creature(game, game.Alice, ZoneType.Hand));
        await game.ResolveAsync();
    }

    private static TestGame Four() => new(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
        carol: new(Deck: ScenarioKit.Library), dave: new(Deck: ScenarioKit.Library));

    private static Permanent Trinket(TestGame game, Player owner) => DestroyTargetInstructionGame.Trinket(game, owner);

    // Alice's source is on the battlefield, a creature of hers enters, and the trigger is put on the stack.
    internal static async Task<Permanent> Trigger(TestGame game, string words, bool sourceIsAnArtifact = false,
        string cost = "")
    {
        var card = CardDefinition.Creature("Fixture Source", cost, 2, 8).WithAbility(TriggerProductGame.Frame(Head, words));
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
