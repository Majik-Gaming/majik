using Majik.Bot;
using Majik.Bot.Probes;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CountedDrawThenHandEntryInAGameTests
{
    private const string Combadge = "Combadge";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheEquipmentPassStrictCommanderAdmission(int seats)
    {
        var deck = new CommanderGateDeck("Equipment fixture",
            [new("Isamaru, Hound of Konda", 1, IsCommander: true), new(Communicator, 1), new(Combadge, 1), new("Plains", 97)]);
        Assert.Empty(CommanderAdmission.Problems(deck, EmbeddedCardRepository.Shared, seats));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 0)]
    [InlineData(2, 100)]
    [InlineData(4, 100)]
    public async Task TheEntryMaximumScalesWithDistinctBearersAndZeroAsksNothing(int seats, int bearers)
    {
        using var game = NewGame(seats);
        var host = Ready(game, game.Alice);
        game.Place(game.Alice, (Permanent)DefinitionBuild.Build(Read(Communicator), game.Alice)).AttachTo(host);
        for (var i = 0; i < bearers; i++) Attach(game, game.Bob, Ready(game, game.Alice));
        for (var i = 0; i <= bearers; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        game.Place(game.Alice, "Plains", ZoneType.Hand);
        int? max = null;
        game.Script(game.Alice).OtherDeclarativeChoice = choice =>
        {
            if (choice is not { Kind: ChoiceKind.PickN, Intent: BotIntent.CheatIntoPlay }) return null;
            Assert.Null(max);
            max = choice.Max;
            return choice.Candidates.Take(choice.Max).ToArray();
        };
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(host, game.Bob)]));

        await game.PlayOnAsync(game.Alice, 2, 2);

        Assert.Equal(bearers == 0 ? null : bearers, max);
        Assert.Single(game.Alice.Zones.Library.CardsView);
        Assert.Equal(bearers, game.Alice.Zones.Battlefield.CardsView.OfType<Land>().Count(land => land.IsTapped));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CopiedEquipmentFiresSeparatelyAndABlinkedBearerCountsAsOther(int seats)
    {
        using var game = NewGame(seats);
        var host = Ready(game, game.Alice);
        var witness = Ready(game, game.Alice);
        var first = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(Read(Communicator), game.Alice));
        first.AttachTo(host);
        var token = Assert.Single(TokenFactory.CreateCopies(first, game.Bob, zones: game.Services.Zones));
        token.AttachTo(host);
        var copiedHost = Assert.Single(TokenFactory.CreateCopies(host, game.Alice, zones: game.Services.Zones));
        Assert.Empty(copiedHost.Abilities.OfType<TriggeredAbility>());
        var otherEquipment = Attach(game, game.Bob, witness);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        var limits = new List<int>();
        game.Script(game.Alice).OtherDeclarativeChoice = choice =>
        {
            if (choice is not { Kind: ChoiceKind.PickN, Intent: BotIntent.CheatIntoPlay }) return null;
            limits.Add(choice.Max);
            if (limits.Count == 1) otherEquipment.Unattach();
            return [];
        };
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(host, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var old = host.Ref;
            Assert.Equal(2, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count());
            game.Leave(host, ZoneType.Exile);
            game.Services.Zones.MoveCard(host, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            Assert.NotEqual(old, host.Ref);
            token.AttachTo(host);
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(game.Alice, 2, 2);

        Assert.Equal(new[] { 2, 1 }, limits);
        Assert.Single(game.Alice.Zones.Library.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfTheFiringCountsForItsOwnController(int seats)
    {
        using var game = NewGame(seats);
        var host = Ready(game, game.Alice);
        var equipment = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(Read(Communicator), game.Alice));
        equipment.AttachTo(host);
        Attach(game, game.Bob, Ready(game, game.Alice));
        Attach(game, game.Alice, Ready(game, game.Bob));
        Attach(game, game.Alice, Ready(game, game.Bob));
        foreach (var seat in new[] { game.Alice, game.Bob })
        {
            for (var i = 0; i < 3; i++) game.Place(seat, "Island", ZoneType.Library);
            game.Script(seat).QueueChoice(_ => []);
        }
        var draws = game.Record<CardDrawnEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(host, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var stack = game.Services.Stack;
            var entry = Assert.Single(stack.TargetableEntries().OfType<StackEntry>(), target => target.Object is TriggeredAbility);
            var copy = OntoTheStack.TryCopyTrigger(stack, entry, game.Bob, game.Services.EventBus);
            Assert.NotNull(copy);
            Assert.Same(host, copy.Source);
            Assert.Same(game.Bob, copy.Controller);
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(game.Alice, 2, 2);

        Assert.Equal(new[] { game.Bob, game.Bob, game.Alice }, draws.Select(draw => draw.Player));
        Assert.Single(game.Bob.Zones.Library.CardsView);
        Assert.Equal(2, game.Alice.Zones.Library.Count);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task CombadgeChecksTheOtherBearerAtDeclarationOnly(int seats, bool qualified)
    {
        using var game = NewGame(seats);
        var host = Ready(game, game.Bob);
        var other = Ready(game, game.Bob);
        var blocker = Ready(game, game.Alice);
        var badge = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(Read(Combadge), game.Alice));
        badge.AttachTo(host);
        var attachment = Attach(game, game.Alice, qualified ? other : blocker);
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(host, game.Alice)]));
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Equal(qualified ? 1 : 0, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count());
            attachment.AttachTo(qualified ? blocker : other);
            return PriorityAction.Pass;
        });
        bool? canBlock = null;
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareBlockers, context =>
        {
            canBlock = BlockLegality.CanBlock(blocker, host, out _);
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(game.Bob, 2, 2);

        Assert.Equal(!qualified, canBlock);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsAttackAndTakeALandFromTheirOwnHand(bool client)
    {
        using var game = NewGame(2);
        var host = Ready(game, game.Alice);
        var other = Ready(game, game.Alice);
        game.Place(game.Alice, (Permanent)DefinitionBuild.Build(Read(Communicator), game.Alice)).AttachTo(host);
        Attach(game, game.Bob, other);
        var land = game.Place(game.Alice, "Island", ZoneType.Library);
        IPlayerAgent bot = client ? BotSeat.Create(game.Alice, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);

        await game.PlayOnAsync(game.Alice, 2, 2);

        Assert.Contains(land, game.Alice.Zones.Battlefield.CardsView);
        Assert.True(Assert.IsType<Land>(land).IsTapped);
    }

    [Theory]
    [InlineData(Communicator, Communicator)]
    [InlineData(Combadge, Communicator)]
    [InlineData(Combadge, Combadge)]
    public async Task TheClientBotSpreadsTheAttachmentsThatCountEachOther(string first, string second)
    {
        using var game = NewGame(2);
        var creatures = new[] { (Permanent)game.Place(game.Alice, "Scaled Wurm"), Ready(game, game.Alice), Ready(game, game.Alice) };
        creatures[0].ClearSummoningSickness();
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Island");
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        var equipment = new[] { first, second }
            .Select(name => game.Place(game.Alice, (Permanent)DefinitionBuild.Build(Read(name), game.Alice))).ToArray();
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1, "heuristic"));

        await game.PlayOnAsync(game.Alice, 2, 2);

        Assert.All(equipment, worn => Assert.Contains(worn.AttachedTo, creatures));
        Assert.NotSame(equipment[0].AttachedTo, equipment[1].AttachedTo);
        Assert.Contains(creatures[0], equipment.Select(worn => worn.AttachedTo));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task JoiningCombatAttackingDoesNotFireTheGrant(int seats)
    {
        using var game = NewGame(seats);
        var declared = Ready(game, game.Alice);
        var late = (Permanent)game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var equipment = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(Read(Communicator), game.Alice));
        Attach(game, game.Bob, declared);
        var land = game.Place(game.Alice, "Island", ZoneType.Library);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(declared, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.PushSpell(game.Alice, new Instant("Late arrival", "{0}"),
                new Effect("Put the creature onto the battlefield attacking", async context =>
                {
                    await EntersAttacking.PutAsync(context, late,
                        () => game.Services.Zones.MoveCard(late, ZoneType.Hand, ZoneType.Battlefield), defender: game.Bob);
                    equipment.AttachTo(late);
                    Assert.True(late.IsAttacking());
                    Assert.Single(late.Abilities.OfType<TriggeredAbility>());
                }));
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(game.Alice, 2, 2);

        Assert.Same(late, equipment.AttachedTo);
        Assert.Equal(ZoneType.Library, land.Zone);
    }

    private static TestGame NewGame(int seats) => new(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);

    private static Permanent Ready(TestGame game, Player player)
    {
        var creature = (Permanent)game.Place(player, "Grizzly Bears");
        creature.ClearSummoningSickness();
        return creature;
    }
}
