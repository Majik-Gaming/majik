using System.Collections.Immutable;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using SpellOnStack = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(PermanentGiftFamily.FamilyName)]
public sealed partial class PermanentGiftInAGameTests
{
    internal const string Scrapshooter = "Scrapshooter";
    private const string Family = "line." + PermanentGiftFamily.FamilyName;
    private const string Gift = PermanentGiftFamily.CardGift;
    private const string Destroy = PermanentGiftFamily.Destroy;
    private const string Opponent = "an opponent";
    private static readonly TestSeat Draws = new(Deck: ["Forest", "Forest", "Forest"]);
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    internal static bool Selects(CardEntity card) => card.Name == Scrapshooter;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCompleteCardIsAdmittedAndPlaysFromACommanderDeck(int seats)
    {
        const string commander = "Ghalta, Primal Hunger";
        var repository = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Scrapshooter], repository, seats).Should().BeEmpty();
        DeckCheck.Problems([new(commander, 1, IsCommander: true), new(Scrapshooter, 1), new("Forest", 98)],
            [], GameFormat.Commander, repository, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: [Scrapshooter, .. Enumerable.Repeat("Forest", 98)], Commanders: [commander]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var card = game.Alice.Zones.Library.GetCards().Single(card => card.Name == Scrapshooter);
        game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Hand);
        var recipient = game.Players[^1];
        var artifact = game.Place(game.Bob, "Sol Ring");
        await Cast(game, game.Alice, card, recipient);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        game.Script(game.Alice).QueueTargets([artifact]);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Battlefield);
        ((Permanent)card).HasEffectiveKeyword("Reach").Should().BeTrue();
        recipient.Zones.Hand.GetCards().Should().ContainSingle();
        artifact.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task APromiseDoesNotDrawUntilThePermanentEntersAndItsGiftResolves()
    {
        using var game = new TestGame(bob: Draws);
        var card = game.Place(game.Alice, Scrapshooter, ZoneType.Hand);
        var spell = await Cast(game, game.Alice, card, game.Bob);
        spell.GiftRecipient.Should().BeSameAs(game.Bob);
        spell.ChosenTargets.Should().BeEmpty();
        game.Bob.Zones.Hand.Count.Should().Be(0);

        await EnterFromStack(game);
        game.Services.Triggers.PendingCount.Should().Be(2);
        game.Bob.Zones.Hand.Count.Should().Be(0);
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        game.Bob.Zones.Hand.GetCards().Should().ContainSingle().Which.Name.Should().Be("Forest");
    }

    [Fact]
    public async Task DecliningOrCounteringTheSpellDoesNotDeliverTheGift()
    {
        using var game = new TestGame(bob: Draws);
        var card = game.Place(game.Alice, Scrapshooter, ZoneType.Hand);
        var artifact = game.Place(game.Bob, "Sol Ring");

        var declined = await Cast(game, game.Alice, card, null);
        declined.GiftRecipient.Should().BeNull();
        await EnterFromStack(game);
        game.Services.Triggers.PendingCount.Should().Be(0);
        artifact.Zone.Should().Be(ZoneType.Battlefield);
        game.Leave(card, ZoneType.Hand);

        var promised = await Cast(game, game.Alice, card, game.Bob);
        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Bob, "UU");
        (await game.CastAsync(game.Bob, counter, promised)).Should().BeTrue();
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Graveyard);
        artifact.Zone.Should().Be(ZoneType.Battlefield);
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Fact]
    public async Task CancellingAfterThePromiseLeavesNoGiftOnTheNextCast()
    {
        using var game = new TestGame(bob: Draws);
        var card = game.Place(game.Alice, Scrapshooter, ZoneType.Hand);
        var artifact = game.Place(game.Bob, "Sol Ring");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Forest");
        var promised = false;
        game.Script(game.Alice).QueueGiftRecipient(_ => { promised = true; return game.Bob; });
        game.Script(game.Alice).QueueMana(PaymentAnswer.Cancelled);
        await Assert.ThrowsAsync<CastCancelledException>(() => game.CastAsync(game.Alice, card));
        promised.Should().BeTrue();
        game.Services.Stack.IsEmpty.Should().BeTrue();
        game.Services.Triggers.PendingCount.Should().Be(0);
        card.Zone.Should().Be(ZoneType.Hand);

        var agent = game.Script(game.Alice);
        agent.QueueGiftRecipient((Player?)null);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Battlefield);
        artifact.Zone.Should().Be(ZoneType.Battlefield);
        game.Bob.Zones.Hand.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Gift, Wording = Opponent)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Destroy, Wording = Opponent)]
    public async Task TheGiftRecipientAndTheEnchantmentControllerCanBeDifferentOpponents(bool giftToThird)
    {
        using var game = new TestGame(bob: Draws, carol: Draws);
        var card = game.Place(game.Alice, Scrapshooter, ZoneType.Hand);
        var recipient = giftToThird ? game.Carol : game.Bob;
        var targetOwner = giftToThird ? game.Bob : game.Carol;
        var opponentAsset = game.Place(targetOwner, "Ghostly Prison");
        var creature = game.Place(targetOwner, "Grizzly Bears");
        var giftRecipientsAsset = game.Place(recipient, "Sol Ring");
        var own = game.Place(game.Alice, "Sol Ring");
        var recipients = new List<Player>();
        game.Script(game.Alice).QueueGiftRecipient(choices =>
        {
            recipients.AddRange(choices);
            return recipient;
        });
        game.AddMana(game.Alice, "1GG");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        recipients.Should().Equal(game.Bob, game.Carol);
        await EnterFromStack(game);
        game.Script(game.Alice).QueueTargets([opponentAsset]);
        await game.ResolveAsync();

        recipient.Zones.Hand.Count.Should().Be(1);
        targetOwner.Zones.Hand.Count.Should().Be(0);
        opponentAsset.Zone.Should().Be(ZoneType.Graveyard);
        creature.Zone.Should().Be(ZoneType.Battlefield);
        giftRecipientsAsset.Zone.Should().Be(ZoneType.Battlefield);
        own.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task TeamMatesAreNeitherGiftRecipientsNorLegalDestructionTargets()
    {
        using var game = new TestGame(bob: Draws, carol: Draws,
            seatTeams: ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1));
        var card = game.Place(game.Alice, Scrapshooter, ZoneType.Hand);
        var alliedArtifact = game.Place(game.Bob, "Sol Ring");
        game.Script(game.Alice).QueueGiftRecipient(choices =>
        {
            choices.Should().ContainSingle().Which.Should().Be(game.Carol);
            return game.Carol;
        });
        game.AddMana(game.Alice, "1GG");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();
        alliedArtifact.Zone.Should().Be(ZoneType.Battlefield);
        game.Carol.Zones.Hand.Count.Should().Be(1);
        game.Bob.Zones.Hand.Count.Should().Be(0);
    }

    [Fact]
    public async Task WithNoOpponentToAskTheSpellCanBeCastWithoutAGiftChoice()
    {
        using var game = new TestGame(bob: Draws,
            seatTeams: ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0));
        var card = game.Place(game.Alice, Scrapshooter, ZoneType.Hand);
        var promptCount = 0;
        game.Script(game.Alice).QueueGiftRecipient(_ => { promptCount++; return game.Bob; });
        game.AddMana(game.Alice, "1GG");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await EnterFromStack(game);
        promptCount.Should().Be(0);
        card.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Triggers.PendingCount.Should().Be(0);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Gift)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Destroy)]
    public async Task TheCasterAndFiringControllerOwnTheChoicesWhenSomeoneElseOwnsTheCard()
    {
        using var game = new TestGame(bob: Draws, carol: Draws);
        var card = game.Place(game.Bob, Scrapshooter, ZoneType.Exile);
        var asset = game.Place(game.Carol, "Sol Ring");
        game.SetTurn(game.Alice);
        card.GrantRuntimeExileCast(game.Alice, PermittedCastPrice.ItsManaCost);
        game.AddMana(game.Alice, "1GG");
        game.Script(game.Alice).QueueGiftRecipient(game.Bob);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new ExileCastAlternativeCost("Scrapshooter proof", card.RuntimeExileCastCost!)))).Should().BeTrue();
        await EnterFromStack(game);
        card.Owner.Should().Be(game.Bob);
        card.Controller.Should().Be(game.Alice);
        game.Services.Effects.Register(ControlEffects.Gain((Permanent)card, game.Carol));
        game.Script(game.Alice).QueueTargets([asset]);
        await game.ResolveAsync();
        card.Controller.Should().Be(game.Carol);
        asset.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.Zones.Hand.Count.Should().Be(1);
        game.Carol.Zones.Hand.Count.Should().Be(0);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Gift)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Destroy)]
    public async Task BlinkingTheSourceLeavesTheTwoOriginalFiringsAndCreatesNoNewPromises()
    {
        using var game = new TestGame(bob: Draws);
        var card = game.Place(game.Alice, Scrapshooter, ZoneType.Hand);
        var artifact = game.Place(game.Bob, "Sol Ring");
        await Cast(game, game.Alice, card, game.Bob);
        await EnterFromStack(game);
        var original = card.Ref;
        game.Leave(card, ZoneType.Exile);
        game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield);
        card.Ref.Should().NotBe(original);
        game.Services.Triggers.PendingCount.Should().Be(2);
        game.Script(game.Alice).QueueTargets([artifact]);
        await game.ResolveAsync();
        game.Bob.Zones.Hand.Count.Should().Be(1);
        artifact.Zone.Should().Be(ZoneType.Graveyard);
        card.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Gift)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Destroy)]
    public async Task EntryResolutionHonorsDrawAndDestructionReplacementsIndependently()
    {
        using var game = new TestGame(bob: Draws);
        var card = game.Place(game.Alice, Scrapshooter, ZoneType.Hand);
        var artifact = game.Place(game.Bob, "Sol Ring");
        var drawAttempts = 0;
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (intent, _) => intent.Player == game.Bob,
            (_, _) => { drawAttempts++; return null; }));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => intent.Card == artifact && intent.ToZone == ZoneType.Graveyard,
            (intent, _) => intent with { ToZone = ZoneType.Exile }));
        await Cast(game, game.Alice, card, game.Bob);
        game.Script(game.Alice).QueueTargets([artifact]);
        await game.ResolveAsync();
        drawAttempts.Should().Be(1);
        game.Bob.Zones.Hand.Count.Should().Be(0);
        artifact.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Gift)]
    [ProvesFamily(Family, Scenario.Copy, Partition = Destroy)]
    public async Task TheDuplicateSpellInheritsTheGiftWithItsNewControllerAndItsOwnEntry()
    {
        using var game = new TestGame(bob: Draws, carol: Draws);
        var card = game.Place(game.Alice, Scrapshooter, ZoneType.Hand);
        var alicesArtifact = game.Place(game.Alice, "Sol Ring");
        var bobsArtifact = game.Place(game.Bob, "Sol Ring");
        var cast = await Cast(game, game.Alice, card, game.Bob);
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, cast, game.Bob);
        var copy = game.Services.Stack.Top.Should().BeOfType<SpellOnStack>().Subject;
        copy.GiftRecipient.Should().Be(game.Bob);
        copy.Controller.Should().Be(game.Bob);
        game.Script(game.Bob).QueueTargets([alicesArtifact]);
        game.Script(game.Alice).QueueTargets([bobsArtifact]);
        await game.ResolveAsync();

        game.Bob.Zones.Hand.Count.Should().Be(2);
        game.Carol.Zones.Hand.Count.Should().Be(0);
        var token = game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle().Which;
        token.Name.Should().Be(Scrapshooter);
        token.IsToken.Should().BeTrue();
        token.HasEffectiveKeyword("Reach").Should().BeTrue();
        card.Controller.Should().Be(game.Alice);
        alicesArtifact.Zone.Should().Be(ZoneType.Graveyard);
        bobsArtifact.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ACopyOfTheBattlefieldPermanentHasNoSpellPromise()
    {
        using var game = new TestGame(bob: Draws);
        var card = (Permanent)game.Place(game.Alice, Scrapshooter, ZoneType.Hand);
        await Cast(game, game.Alice, card, game.Bob);
        await game.ResolveAsync();
        game.Bob.Zones.Hand.Count.Should().Be(1);

        var token = Tokens.TokenFactory.CreateCopies(card, game.Alice, 1, game.Services.Zones).Should().ContainSingle().Which;
        token.HasEffectiveKeyword("Reach").Should().BeTrue();
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();
        game.Bob.Zones.Hand.Count.Should().Be(1);
    }

    [Fact]
    public async Task ADepartedRecipientIsNotReplacedAndDoesNotPreventTheOtherTrigger()
    {
        using var game = new TestGame(bob: Draws, carol: Draws);
        var card = game.Place(game.Alice, Scrapshooter, ZoneType.Hand);
        var artifact = game.Place(game.Carol, "Sol Ring");
        await Cast(game, game.Alice, card, game.Bob);
        await EnterFromStack(game);
        var departure = game.Game.ConcedeWhenNextChecked(game.Bob);
        game.Script(game.Alice).QueueTargets([artifact]);
        await game.ResolveAsync();
        await departure;

        game.Bob.IsInGame.Should().BeFalse();
        game.Carol.Zones.Hand.Count.Should().Be(0);
        artifact.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ATargetThatComesUnderYourControlIsIllegalWhileTheGiftStillResolves()
    {
        using var game = new TestGame(bob: Draws);
        var card = game.Place(game.Alice, Scrapshooter, ZoneType.Hand);
        var artifact = (Permanent)game.Place(game.Bob, "Sol Ring");
        await Cast(game, game.Alice, card, game.Bob);
        await EnterFromStack(game);
        game.Script(game.Alice).QueueTargets([artifact]);
        await StackTriggers(game);
        game.Services.Stack.Count.Should().Be(2);
        game.Services.Effects.Register(ControlEffects.Gain(artifact, game.Alice));
        await game.ResolveAsync();

        artifact.Zone.Should().Be(ZoneType.Battlefield);
        artifact.Controller.Should().Be(game.Alice);
        game.Bob.Zones.Hand.Count.Should().Be(1);
    }

    [Theory]
    [InlineData("If the gift was promised, destroy target artifact or enchantment an opponent controls.")]
    [InlineData("When enters, if the gift was promised, destroy target artifact or enchantment an opponent controls.")]
    [InlineData("When another creature enters, if the gift was promised, destroy target artifact or enchantment an opponent controls.")]
    [InlineData("When this creature enters, destroy target artifact or enchantment an opponent controls if the gift was promised.")]
    [InlineData("When this creature enters, if the gift was promised, destroy target artifact or enchantment you control.")]
    [InlineData("When this creature enters, if the gift was promised, destroy target artifact or enchantment an opponent controls. Draw a card.")]
    public void ThePrintedTriggerRequiresTheExactUnequivocalPromiseAndTarget(string line)
    {
        var family = new PermanentGiftFamily();
        var card = new CardEntity { Name = "Gift Fixture", TypeLine = "Creature", OracleText = $"Gift a card\n{line}" };
        family.Read(card, line).Should().BeNull();
    }

    [Fact]
    public void TheFamilyUsesOnlyAnOwnedWholeParagraphAndAnOwnedGiftKeyword()
    {
        const string printed = "When this creature enters, if the gift was promised, destroy target artifact or enchantment an opponent controls.";
        var reader = new PermanentGiftFamily();
        var loaded = EmbeddedCardRepository.Shared.GetByName(Scrapshooter)!;
        var row = new CardEntity
        {
            Name = Scrapshooter,
            TypeLine = loaded.TypeLine,
            OracleText = $"Gift a card\n{printed}\nEquipped creature has “Reach\nGift a card\n{printed}\nFlying”",
        };
        reader.Read(row, printed).Should().BeNull();
        var occurrences = PrintedLines.Of(row).Where(line => line.RecordText == printed).ToArray();
        occurrences.Should().HaveCount(2);
        var reading = reader.Read(row, occurrences[0])!;
        reader.Read(row, occurrences[1]).Should().BeNull();
        reader.Read(row, "Gift a card").Should().BeNull();
        var giftOccurrences = PrintedLines.Of(row).Where(line => line.RecordText == "Gift a card").ToArray();
        reader.Read(row, giftOccurrences[0])!.Parameters.Should().Be(Gift);
        reader.Read(row, giftOccurrences[1]).Should().BeNull();
        reader.TryRender(reading).Should().Be(printed);
        reader.Uncite(reader.Cite(reading), row, occurrences[0]).Should().Be(reading);

        var missingGift = new CardEntity { Name = Scrapshooter, TypeLine = loaded.TypeLine, OracleText = printed };
        reader.Read(missingGift, printed).Should().BeNull();
        var unsupportedGift = new CardEntity { Name = Scrapshooter, TypeLine = loaded.TypeLine, OracleText = $"Gift a Fish\n{printed}" };
        reader.Read(unsupportedGift, printed).Should().BeNull();
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Gift)]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Destroy)]
    public async Task BothOwnedLinesAreIndependentlyNecessary()
    {
        var proof = ProofRunner.For(new PermanentGiftProof());
        foreach (var reading in proof.Cases)
        {
            await proof.Baseline(reading);
            (await proof.KillsLineRemoval(reading)).Should().BeTrue();
            foreach (var mutant in proof.Mutations(reading))
                (await proof.Kills(reading, mutant)).Should().BeTrue();
        }
    }

    internal static async Task<SpellOnStack> Cast(TestGame game, Player caster, ICard card, Player? recipient)
    {
        game.AddMana(caster, "1GG");
        game.Script(caster).QueueGiftRecipient(recipient);
        (await game.CastAsync(caster, card)).Should().BeTrue();
        return game.Services.Stack.Top.Should().BeOfType<SpellOnStack>().Subject;
    }

    private static Task EnterFromStack(TestGame game) =>
        game.Services.Resolver.ResolveTopAsync(game.Services.Stack, player => game.Script(player), game.Context());

    private static Task StackTriggers(TestGame game) =>
        game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
}

public sealed class PermanentGiftProof : WholeLineProof<PermanentGiftFamily>
{
    public override string PartitionOf(LineReading node) => PermanentGiftFamily.PartitionOf(node);

    protected override CardEntity Host(LineReading node) =>
        EmbeddedCardRepository.Shared.GetByName(PermanentGiftInAGameTests.Scrapshooter)!;

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Facts["artifact"] = scene.Game.Place(scene.Game.Bob, "Sol Ring");
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var row = Host(node);
        var definition = CardDefinition.Creature(row.Name, "{1}{G}{G}", 4, 4);
        foreach (var printed in PrintedLines.Of(row))
            if (Family.Read(row, printed) is { } reading && (!omitLine || reading != node))
                definition.WithAbility(Family.Define(reading)!.Value.Single());
        var card = scene.Game.Place(scene.You, DefinitionBuild.Build(definition.Build(), scene.You), ZoneType.Hand);
        await PermanentGiftInAGameTests.Cast(scene.Game, scene.You, card, scene.Game.Bob);
        scene.Game.Script(scene.You).QueueTargets([scene.Facts["artifact"]!]);
        await scene.Game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        scene.Game.Bob.Zones.Hand.Count.Should().Be(1);
        ((ICard)scene.Facts["artifact"]!).Zone.Should().Be(ZoneType.Graveyard);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = node.Parameters == PermanentGiftFamily.CardGift ? "treasure" : "exile" };
    }
}
