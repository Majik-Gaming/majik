using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Each proved spell discovers through the real cast flow and creates one
/// tapped Treasure batch for the discovered card's mana value shortfall.</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(DiscoverTreasureSpellFamily.FamilyName)]
public sealed class DiscoverTreasureSpellInAGameTests
{
    private const string Hit = "Hit the Mother Lode";
    private static readonly DiscoverTreasureSpellFamily Family = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryClaimCreatesOneTappedBatchAfterFinishingDiscovery(string name)
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Carol);
        await CheckDiscoveryThenTreasure(game, game.Carol, name, accept: true, doubled: false);
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(4, true, true)]
    public async Task StrictAdmissionAndBothOutcomesUseTheSamePrintedSpell(int seats, bool accept, bool doubled)
    {
        Assert.Empty(CardPlayability.RefusedIn([Hit], EmbeddedCardRepository.Shared, seats));
        var deck = new TestSeat();
        using var game = new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null,
            format: GameFormat.Legacy, playersGame: true);
        var you = game.Players[^1];
        game.SetTurn(you);
        await CheckDiscoveryThenTreasure(game, you, Hit, accept, doubled);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("Artisan of Kozilek", 1)]
    [InlineData("Ulamog, the Ceaseless Hunger", 0)]
    [InlineData("Worldspine Wurm", 0)]
    [InlineData("Forest", 10)]
    public async Task ExhaustionAndTheThresholdUseTheActualDiscoveredObject(string? name, int treasure)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var last = name is { } card ? OnTop(game, you, card) : null;
        var finished = game.Record<KeywordActionEvent>();
        game.Script(you).QueueYesNo(false);

        await PlayHit(game, you);

        AssertTreasures(you, treasure);
        var discovery = Assert.Single(finished);
        Assert.Equal(10, discovery.Amount);
        if (last is not null && name != "Worldspine Wurm")
            Assert.Same(last, Assert.Single(discovery.Objects));
        else
            Assert.Empty(discovery.Objects);
        if (last is not null)
            Assert.Equal(name is "Forest" or "Worldspine Wurm" ? ZoneType.Library : ZoneType.Hand, last.Zone);
    }

    [Theory]
    [InlineData("Wear // Tear", "Tear", true, false, 9)]
    [InlineData("Wear // Tear", "Tear", false, false, 7)]
    [InlineData("Wear // Tear", "Tear", true, true, 9)]
    [InlineData("Birgi, God of Storytelling", "Harnfel, Horn of Bounty", true, false, 5)]
    [InlineData("Birgi, God of Storytelling", "Harnfel, Horn of Bounty", false, false, 7)]
    public async Task TheChosenFaceAndItsLastKnownValueDetermineTheDifference(
        string hitName, string face, bool cast, bool removeOnCompletion, int treasure)
    {
        using var game = new TestGame(carol: new());
        var you = game.Alice;
        var hit = OnTop(game, you, hitName);
        var anthem = game.Place(game.Bob, "Glorious Anthem");
        game.Script(you).QueueYesNo(cast);
        if (cast)
        {
            game.Script(you).QueueMode(1);
            if (hitName == "Wear // Tear") game.Script(you).QueueTargets([anthem]);
        }

        Spell? discovered = null;
        var removed = false;
        game.Services.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (e.Spell is Spell spell && spell.Card.Name != Hit) discovered = spell;
        });
        if (removeOnCompletion)
            game.Services.EventBus.Subscribe<KeywordActionEvent>(_ =>
            {
                if (discovered is { } spell)
                    removed = OracleSpellBinder.CounterSpell(game.Services.Stack, spell);
            });

        await PlayHit(game, you);

        AssertTreasures(you, treasure);
        Assert.Equal(cast, discovered is not null);
        Assert.Equal(removeOnCompletion, removed);
        if (cast)
        {
            // The physical split card has reset to both names by now.
            Assert.Equal(face == "Tear" && !removeOnCompletion ? ZoneType.Graveyard : ZoneType.Battlefield,
                anthem.Zone);
            if (face != "Tear") Assert.Equal(face, discovered!.Card.Name);
        }
        else Assert.Equal(ZoneType.Hand, hit.Zone);
    }

    [Fact]
    public async Task TheLaterTreasuresCannotPayTheDiscoveredSpellsMandatoryCost()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var hit = OnTop(game, you, "Shrapnel Blast");
        game.Script(you).OtherOptionalAnswer = () => throw new InvalidOperationException("An unaffordable cast was offered.");

        await PlayHit(game, you);

        Assert.Equal(ZoneType.Hand, hit.Zone);
        AssertTreasures(you, 8);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task ASpellCopyUsesItsOwnControllerAndASeparateDiscoverResult()
    {
        using var game = new TestGame(carol: new());
        var originalHit = OnTop(game, game.Alice, "Centaur Courser");
        var copyHit = OnTop(game, game.Carol, "Grizzly Bears");
        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Carol).QueueYesNo(false);
        var source = await ScenarioKit.Cast(game, game.Alice, Hit, "4RRR");
        var original = Assert.IsType<Spell>(game.Services.Stack.Top);
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, game.Carol);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(ZoneType.Hand, originalHit.Zone);
        Assert.Equal(ZoneType.Hand, copyHit.Zone);
        AssertTreasures(game.Alice, 7);
        AssertTreasures(game.Carol, 8);
        AssertTreasures(game.Bob, 0);
    }

    [Fact]
    public async Task OnlyTheFollowUpReadsTheResultAndTheAnnouncedXIsStillAvailable()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var hit = OnTop(game, you, "Centaur Courser");
        var rider = new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.CreatePredefinedTokens(new QuantityDef.DiscoveredManaValueShortfall(4), PredefinedToken.Treasure, Tapped: true),
            new EffectDef.CreatePredefinedTokens(QuantityDef.AnnouncedX, PredefinedToken.Clue)));
        var effect = new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.Discover(QuantityDef.Of(4), rider),
            new EffectDef.CreatePredefinedTokens(new QuantityDef.DiscoveredManaValueShortfall(10), PredefinedToken.Food)));
        var definition = CardDefinition.Sorcery("Discovery scope fixture", "{X}").Spell(static _ => { }, effect).Build();
        var spell = (Card)DefinitionBuild.Build(definition, you);
        game.Place(you, spell, ZoneType.Hand);
        game.Script(you).QueueYesNo(false);
        await ScenarioKit.CastForX(game, you, spell, 2, "2");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, hit.Zone);
        AssertTreasures(you, 1);
        var tokens = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(2, tokens.Count(token => token.Name == PredefinedToken.Clue.TokenName));
        Assert.DoesNotContain(tokens, token => token.Name == PredefinedToken.Food.TokenName);
    }

    private static async Task CheckDiscoveryThenTreasure(TestGame game, Player you, string name, bool accept, bool doubled)
    {
        if (doubled) await ScenarioKit.PutReplacement(game, you, "Parallel Lives");
        var sentinel = OnTop(game, you, "Mountain");
        var hit = OnTop(game, you, "Centaur Courser");
        var miss = OnTop(game, you, "Forest");
        game.Script(you).QueueYesNo(accept);
        var trace = new List<string>();
        var pending = false;
        var stillAboveBottom = false;
        var treasuresAtCompletion = -1;
        var batches = new List<int>();
        game.Services.EventBus.Subscribe<KeywordActionEvent>(action =>
        {
            if (action.Action != KeywordActionFamilies.Discover) return;
            trace.Add("discover");
            treasuresAtCompletion = Treasures(you).Length;
            stillAboveBottom = ReferenceEquals(you.Zones.Library.CardsView[^1], miss);
        });
        game.Services.EventBus.Subscribe<CardsMovedTogetherEvent>(moved =>
        {
            var batch = moved.Moves.Moves.Count(move => move.ToZone == ZoneType.Battlefield
                && move.Card.Name == PredefinedToken.Treasure.TokenName);
            if (batch == 0) return;
            trace.Add("treasure");
            batches.Add(batch);
            pending = game.Services.Stack.ObjectsTopFirst.OfType<Spell>().Any(spell => ReferenceEquals(spell.Card, hit));
        });

        await PlayHit(game, you, name);

        var count = doubled ? 14 : 7;
        Assert.Equal(count, Assert.Single(batches));
        Assert.Equal(new[] { "discover", "treasure" }, trace);
        Assert.Equal(0, treasuresAtCompletion);
        Assert.True(stillAboveBottom);
        Assert.Equal(accept, pending);
        Assert.Equal(new[] { sentinel, miss }, you.Zones.Library.CardsView);
        Assert.Equal(accept ? ZoneType.Battlefield : ZoneType.Hand, hit.Zone);
        AssertTreasures(you, count);
    }

    private static async Task PlayHit(TestGame game, Player you, string name = Hit)
    {
        var source = await ScenarioKit.Cast(game, you, name, "4RRR");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, source.Zone);
    }

    private static Permanent[] Treasures(Player player) =>
        [.. player.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(card => card.IsToken && card.Name == PredefinedToken.Treasure.TokenName)];

    private static void AssertTreasures(Player player, int count)
    {
        var tokens = Treasures(player);
        Assert.Equal(count, tokens.Length);
        Assert.All(tokens, token => Assert.True(token.IsTapped));
    }

    private static Card OnTop(TestGame game, Player who, string name)
    {
        var card = game.Place(who, name, ZoneType.Library);
        who.Zones.Library.RemoveCard(card);
        who.Zones.Library.InsertCardAt(0, card);
        return card;
    }
}
