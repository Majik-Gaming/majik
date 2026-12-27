using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class UpToGoadInAGameTests
{
    private const string Tenor = "Galvanizing Tenor";

    [Fact]
    public void TenorReadsAndRendersAnAnnouncementCeiling()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Tenor)!;
        var printed = PrintedLines.Of(card).Single(line => line.Number == 2);
        var family = new TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, printed));
        Assert.Equal(printed.RecordText, family.TryRender(reading));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!));
        Assert.IsType<QuantityDef.OpponentsAttackedThisTurn>(Assert.Single(frame.Targets).MaximumQuantity);
    }

    [Theory]
    [InlineData("When this creature enters, goad up to one target creature.", 1)]
    [InlineData("Whenever this creature attacks, goad up to two target creatures.", 2)]
    [InlineData("Whenever this creature enters or attacks, goad target creature.", -1)]
    public void FixedAndSingleTargetWordingsRoundTripThroughTheirOwnPartitions(string line, int maximum)
    {
        var grammar = Grammar.Engine;
        var frame = Assert.IsType<TriggeredAbilityDef>(grammar.ReadAbilitySyntax<TriggeredAbilityDef>(
            line, TriggeredLineFamily.Host("this creature"), out var session));
        Assert.Equal(maximum < 0 ? (1, 1) : (0, maximum), (frame.Targets[0].Min, frame.Targets[0].Max));
        Assert.Equal(maximum < 0 ? SelfEntryOrAttackGoadPartition.Name : WatchedEventPartition.Name,
            TriggeredLinePartition.OwnerOf(frame)?.Id);
        Assert.Equal(line, session.Render(NodeKind.Ability, frame));
    }

    [Theory]
    [InlineData("When this creature becomes monstrous, goad up to X target creatures your opponents control.")]
    [InlineData("When this creature enters, for each opponent, goad up to one target creature that opponent controls.")]
    [InlineData("Whenever this creature attacks, goad all creatures.")]
    [InlineData("Whenever this creature attacks, goad up to X target creatures, where X is the number of creatures you control.")]
    public void UnprovedSlotsAndWholeGroupsStayUnread(string line) =>
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, TriggeredLineFamily.Host("this creature"), out _));

    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 2)]
    [ExpectsContainedFault]
    public async Task TenorGoadsAndOnlyTwoCreaturesCanBlockIt(int seats, int blockers)
    {
        Assert.Null(CardImplementation.RefusalOf(Tenor));
        using var game = Table(seats);
        var tenor = Put(game, game.Alice, Tenor);
        game.Place(game.Alice, "Brave the Sands");
        var defender = game.Players[^1];
        var bears = Enumerable.Range(0, blockers).Select(_ => Put(game, defender, "Grizzly Bears")).ToArray();
        var target = Put(game, defender, "Hill Giant");
        Declare(game, (tenor, defender));
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(defender).QueueBlockers(new BlockPlan([.. bears.Select(bear => new BlockerDeclaration(bear, tenor))]));
        var blocks = game.Record<CreatureBlocksEvent>();

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        Assert.False(tenor.IsTapped);
        Assert.Equal(blockers == 1 ? 0 : 2, blocks.Count);
        Assert.Equal(blockers == 1 ? 16 : 20, defender.LifeTotal);
        Assert.True(game.Game.IsGoadedBy(game.Alice, target));
        Assert.All(bears, bear => Assert.False(game.Game.IsGoadedBy(game.Alice, bear)));
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, true, false)]
    [InlineData(4, false, false)]
    [InlineData(4, true, false)]
    [InlineData(4, false, true)]
    [InlineData(4, true, true)]
    public async Task TheBotOnlyGoadsAnAttackerItCanSendAtAnotherOpponent(int seats, bool clientBot, bool otherSeatsTaxAttacks)
    {
        using var game = Table(seats);
        var tenor = Put(game, game.Alice, Tenor);
        var foe = Put(game, game.Bob, "Colossal Dreadmaw");
        var defender = Put(game, game.Bob, "Wall of Omens");
        if (otherSeatsTaxAttacks)
            foreach (var seat in game.Players.Skip(2)) game.Place(seat, "Ghostly Prison");
        var own = Put(game, game.Alice, "Grizzly Bears");
        var others = Enumerable.Range(0, seats == 4 ? 96 : 0).Select(_ => Put(game, game.Bob, "Grizzly Bears")).ToArray();
        Declare(game, (tenor, game.Bob));
        IPlayerAgent bot = clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.Script(game.Alice).OtherTargets = request =>
        {
            Assert.Equal(seats == 4 ? 100 : 4, request.LegalCandidates.Count);
            var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
            var chosen = bot.ChooseTargetsAsync(game.Context(game.Alice), request).GetAwaiter().GetResult();
            Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
            return chosen;
        };

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        Assert.Equal(seats == 4 && !otherSeatsTaxAttacks, game.Game.IsGoadedBy(game.Alice, foe));
        Assert.False(game.Game.IsGoadedBy(game.Alice, defender));
        Assert.False(game.Game.IsGoadedBy(game.Alice, own));
        Assert.All(others, creature => Assert.False(game.Game.IsGoadedBy(game.Alice, creature)));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AStaleTargetIsSkippedWithoutSavingTheOthers(int seats, bool removeAll)
    {
        using var game = Table(seats);
        var tenor = Put(game, game.Alice, Tenor);
        var partner = Put(game, game.Alice, "Grizzly Bears");
        var first = Put(game, game.Bob, "Grizzly Bears");
        var second = Put(game, game.Bob, "Grizzly Bears");
        var oldRef = first.Ref;
        Declare(game, (tenor, game.Bob), (partner, game.Players[^1]));
        var script = game.Script(game.Alice);
        script.QueueTargets(seats == 4 ? [first, second] : [first]);
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Leave(tenor, ZoneType.Exile);
            game.Leave(first, ZoneType.Exile);
            game.Services.Zones.MoveCard(first, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
            if (removeAll) game.Leave(second, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });


        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        Assert.NotEqual(oldRef, first.Ref);
        Assert.False(game.Game.IsGoadedBy(game.Alice, first));
        var survives = seats == 4 && !removeAll;
        Assert.Equal(survives, game.Game.IsGoadedBy(game.Alice, second));

    }

    [Theory]
    [InlineData("self-entry", "goad up to one target creature")]
    [InlineData("self-attack", UpToGoadInstructionGame.Fixed)]
    public async Task AFixedCapGoadsEveryChosenCreature(string eventId, string words)
    {
        using var game = Table(4);
        var on = TriggerEventGame.All.Single(row => row.Id == eventId);
        await TriggerProductGame.Play(game, game.Alice, game.Bob, on, on.Heads[0], new UpToGoadInstructionGame(), words);
    }

    private static TestGame Table(int seats)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        return new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
    }

    private static Permanent Put(TestGame game, Player owner, string name)
    {
        var permanent = (Permanent)game.Place(owner, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static void Declare(TestGame game, params (Permanent Attacker, Player Defender)[] attacks) =>
        game.Script(game.Alice).QueueAttackers(new CombatPlan(
            [.. attacks.Select(attack => new AttackerDeclaration(attack.Attacker, attack.Defender))]));
}
