using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CountedDrawThenHandEntryInAGameTests
{
    private const string Communicator = "Starfleet Communicator";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BothAttackPairsAreReadAndPlayedThroughTheirProductRows(int seats)
    {
        var pairs = new[]
        {
            (Event: "self-attack", Head: "Whenever this creature attacks",
                Instruction: "where-x", Words: WhereXInstructionGame.AttachedCount),
            (Event: "self-attack-with-another-bearer", Head: SelfAttackWithAnotherBearerEventGame.Head,
                Instruction: "restrict-combat", Words: SelfAttackWithAnotherBearerEventGame.Effect),
        };
        foreach (var (eventId, head, instructionId, words) in pairs)
        {
            using var game = NewGame(seats);
            game.Place(game.Bob, "Island", ZoneType.Library);
            var frame = TriggerProductGame.Frame(head, words);
            Assert.True(TriggerProductGame.Allowed(frame));
            Assert.Equal(eventId, TriggerProduct.EventOf(frame.When)?.Id);
            Assert.Equal(instructionId, TriggerProduct.InstructionOf(frame.Effect)?.Id);
            Assert.NotNull(TriggeredLineFamily.ProofOf(frame));
            await TriggerProductGame.Play(game, game.Alice, game.Bob,
                TriggerEventGame.All.Single(row => row.Id == eventId), head,
                TriggerInstructionGame.All.Single(row => row.Id == instructionId), words);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheEquippedAttackerDrawsForEachOtherEquippedCreature(int seats)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Communicator)!;
        var generated = DefinitionGenerator.Generate(card);
        Assert.Empty(generated.Refusals);
        var definition = Assert.IsType<GeneratedCard>(generated.Card).Definition;

        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Alice, "Goblin Piker");
        host.ClearSummoningSickness();
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        source.AttachTo(host);
        for (var i = 0; i < 2; i++)
            game.Place(game.Bob, (Permanent)DefinitionBuild.Build(definition, game.Bob)).AttachTo(other);
        var opposing = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        Attach(game, game.Alice, opposing);
        Attach(game, game.Bob, host);
        game.Place(game.Alice, "Goblin Piker", ZoneType.Hand);
        var land = game.Place(game.Alice, "Island", ZoneType.Hand);
        var choices = 0;
        game.Script(game.Alice).OtherDeclarativeChoice = request =>
        {
            if (request is not { Kind: ChoiceKind.PickN, Intent: BotIntent.CheatIntoPlay }) return null;
            Assert.Equal(1, request.Max);
            Assert.All(request.Candidates.OfType<Card>(), card => Assert.True(card.HasType(CardType.Land)));
            choices++;
            return choices == 1 ? [land] : [];
        };
        var before = 0;
        var after = 0;
        for (var i = 0; i < 8; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(host, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Single(game.Services.Stack.GetAll());
            before = game.Alice.Zones.Library.Count;
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            after = game.Alice.Zones.Library.Count;
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(game.Alice, 2, 2);

        Assert.Equal(1, before - after);
        Assert.Equal(1, choices);
        Assert.True(Assert.IsAssignableFrom<Permanent>(land).IsTapped);
        Assert.Contains(land, game.Alice.Zones.Battlefield.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReplacementChangesTheBoardAfterXIsBound(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        host.ClearSummoningSickness();
        var first = (Permanent)game.Place(game.Bob, "Goblin Piker");
        var second = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Bob, "Scute Swarm");
        var granter = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(Read(Communicator), game.Alice));
        granter.AttachTo(host);
        Attach(game, game.Alice, first);
        var one = game.Place(game.Bob, "Island", ZoneType.Hand);
        var two = game.Place(game.Bob, "Plains", ZoneType.Hand);
        var spare = game.Place(game.Bob, "Swamp", ZoneType.Hand);
        game.Place(game.Bob, "Goblin Piker", ZoneType.Hand);
        for (var i = 0; i < 8; i++) game.Place(game.Bob, "Forest", ZoneType.Library);
        var batches = game.Record<CardsMovedTogetherEvent>();
        var drawAttempts = 0;
        var landed = 0;
        game.Script(game.Bob).OtherDeclarativeChoice = request =>
        {
            if (request is not { Kind: ChoiceKind.PickN, Intent: BotIntent.CheatIntoPlay }) return null;
            Assert.Equal(2, request.Max);
            Assert.Equal(3, request.Candidates.Count);
            Assert.All(game.Players.Where(seat => seat != game.Bob),
                seat => Assert.False(SeatCardView.Of(seat, one).MayKnowFace));
            landed++;
            return [one, two];
        };
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(host, game.Alice)]));
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Single(game.Services.Stack.GetAll());
            // The second bearer is present when the firing starts. The granter no longer supplies the ability.
            granter.AttachTo(second);
            game.Services.Replacements.Register<DrawCardIntent>(new LambdaReplacement<DrawCardIntent>(
                (draw, _) => draw.Player == game.Bob,
                (_, _) =>
                {
                    if (++drawAttempts == 1) game.Leave(second, ZoneType.Graveyard);
                    return null;
                }));
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(game.Bob, 2, 2);

        Assert.Equal(2, drawAttempts);
        Assert.Equal(1, landed);
        Assert.Contains(one, game.Bob.Zones.Battlefield.CardsView);
        Assert.Contains(two, game.Bob.Zones.Battlefield.CardsView);
        Assert.Equal(ZoneType.Hand, spare.Zone);
        Assert.Contains(batches, batch => batch.Moves.Moves.Count(move => ReferenceEquals(move.Card, one)
            || ReferenceEquals(move.Card, two)) == 2);
        Assert.Equal(2, game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Count(card => card.IsToken && card.HasSubtype(CardSubtype.Insect)));
    }

    [Theory]
    [InlineData("a Communicator")]
    [InlineData("an Equipment")]
    [InlineData("an Aura")]
    public void TheAttachmentSubtypeAndArticleRoundTrip(string attachment)
    {
        var words = $"other creatures you control with {attachment} attached to them";
        var quantity = CountNoun.Read(words, plural: true, asItResolves: true);
        Assert.NotNull(CountNoun.BattlefieldGroup(quantity));
        Assert.Equal(words, CountNoun.Print(quantity!, plural: true, asItResolves: true));
        var singular = $"another creature with {attachment} attached to it";
        var filter = CountNoun.ReadAnotherBearer(singular);
        Assert.NotNull(filter);
        Assert.Equal(singular, CountNoun.PrintAnotherBearer(filter));
    }

    [Theory]
    [InlineData("other creatures you control with a Equipment attached to them")]
    [InlineData("other creatures you control with a Goblin attached to them")]
    [InlineData("other creatures you control with base power 1")]
    [InlineData("other creatures you control with a Communicator attached to it")]
    public void NearbyNounsRequireTheirOwnWording(string words) =>
        Assert.Null(CountNoun.Read(words, plural: true, asItResolves: true));

    [Theory]
    [InlineData("When this creature enters", WhereXInstructionGame.AttachedCount)]
    [InlineData("Whenever this creature attacks", WhereXInstructionGame.DrawThenLand)]
    [InlineData("Whenever this creature attacks", "you may put up to X land cards from your hand onto the battlefield tapped")]
    public void OnlyTheClosedAttackSequenceReadsTheBoundMaximum(string head, string words)
    {
        var frame = TriggerProductGame.TryFrame(head, words);
        Assert.False(frame is not null && TriggerProductGame.Allowed(frame));
    }

    internal static CardDefinition Read(string name)
    {
        var result = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.Empty(result.Refusals);
        return Assert.IsType<GeneratedCard>(result.Card).Definition;
    }

    internal static Permanent Attach(TestGame game, Player owner, Permanent host, CardSubtype type = CardSubtype.Communicator)
    {
        var builder = CardDefinition.Artifact("Attachment fixture", "{1}").WithSubtypes(CardSubtype.Equipment, type);
        var attachment = game.Place(owner, (Permanent)DefinitionBuild.Build(builder.Build(), owner));
        attachment.AttachTo(host);
        return attachment;
    }
}
