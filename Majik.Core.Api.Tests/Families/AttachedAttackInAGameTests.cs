using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using CoreGame = Majik.Core.Game.Game;
using F = Majik.Core.Keywords.KeywordActionFamilies;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class AttachedAttackInAGameTests
{
    // CR 303.4e, 508.3a, 603.3a: the attacking creature's controller need not control the Aura.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AqueousFormScriesForItsControllerWhenAnOpponentsCreatureAttacks(int seats, bool bot)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        host.ClearSummoningSickness();
        var aura = (Permanent)game.Place(game.Alice, "Aqueous Form", ZoneType.Hand);
        var blocker = Ready(game, game.Alice);
        game.Place(game.Bob, "Island", ZoneType.Library);
        game.Place(game.Alice, "Island", ZoneType.Library);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var library = game.Alice.Zones.Library.GetCards().ToArray();

        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "U");
        using var faults = EngineDiagnostics.Collect();
        Assert.True(await game.CastAsync(game.Alice, aura, host),
            string.Join(Environment.NewLine, faults.Faults.Select(fault => fault.Exception.Message)));
        await game.ResolveAsync();
        Assert.Same(host, aura.AttachedTo);
        Assert.False(BlockLegality.CanBlock(blocker, host, out _));

        var actions = game.Record<KeywordActionEvent>();
        if (bot) game.SetAgent(game.Alice, Majik.Bot.BotSeat.Create(game.Alice, "Scry fixture", seed: 62));
        else game.Script(game.Alice).QueueScryDecision(new ScryAction.ScryDecision([library[0]], []));
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(host, game.Alice)]));
        await game.RunTurnAsync(game.Bob);

        Assert.Same(game.Alice, Assert.Single(actions, e => e.Action == F.Scry).Player);
        Assert.Equal(18, game.Alice.LifeTotal);
        if (!bot) Assert.Equal(library.Reverse(), game.Alice.Zones.Library.GetCards());
    }

    // CR 508.3a, 603.3a, 113.7a: a firing is independent of the attachment and its later controller.
    [Theory]
    [InlineData("move")]
    [InlineData("unattach")]
    [InlineData("destroy")]
    [InlineData("change attachment control")]
    [InlineData("change host control")]
    public async Task AnAttackTriggerOnTheStackKeepsItsController(string response)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        var host = Ready(game, game.Alice);
        var other = Ready(game, game.Alice);
        var source = Attachment(game, game.Alice);
        source.AttachTo(host);
        source.ChangeController(game.Bob);
        Assert.Same(host, source.AttachedTo);

        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(host, game.Bob), new(other, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var firing = Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>());
            Assert.Same(game.Bob, firing.Controller);
            Assert.Same(source, firing.Source);
            switch (response)
            {
                case "move": source.AttachTo(other); break;
                case "unattach": source.Unattach(); break;
                case "destroy": game.Leave(source, ZoneType.Graveyard); break;
                case "change attachment control": source.ChangeController(game.Alice); break;
                case "change host control": host.ChangeController(game.Bob); break;
            }
            return PriorityAction.Pass;
        });
        var changes = game.Record<LifeChangedEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Same(game.Bob, Assert.Single(changes, e => e.NewLife > e.PreviousLife).Player);
    }

    // CR 508.4: attacking and having attacked are different. Equipping a late attacker does not generate an event.
    [Theory]
    [InlineData("unattached")]
    [InlineData("other attacks")]
    [InlineData("blocks")]
    [InlineData("enters attacking")]
    public async Task TheHostMustBeDeclaredAsAnAttacker(string setup)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        var host = Ready(game, setup == "blocks" ? game.Bob : game.Alice,
            setup == "enters attacking" ? ZoneType.Hand : ZoneType.Battlefield);
        var other = Ready(game, game.Alice);
        var source = Attachment(game, game.Alice);
        if (setup is "other attacks" or "blocks") source.AttachTo(host);
        if (setup == "blocks") game.Script(game.Bob).QueueBlockers(new BlockPlan([new(host, other)]));
        if (setup == "enters attacking")
            game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                game.PushSpell(game.Alice, new Instant("Late arrival", "{0}"),
                    new Effect("Put the attachment's host onto the battlefield attacking", async context =>
                    {
                        await EntersAttacking.PutAsync(context, host,
                            () => game.Services.Zones.MoveCard(host, ZoneType.Hand, ZoneType.Battlefield), defender: game.Bob);
                        source.AttachTo(host);
                    }));
                return PriorityAction.Pass;
            });

        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(setup == "unattached" ? host : other, game.Bob)]));
        var changes = game.Record<LifeChangedEvent>();
        var declarations = game.Record<CreatureAttacksEvent>();
        await game.RunTurnAsync(game.Alice);

        Assert.Same(setup == "unattached" ? host : other, Assert.Single(declarations).Attacker);
        Assert.DoesNotContain(changes, e => e.NewLife > e.PreviousLife);
    }

    // CR 500.8, 508.3a, 603.3b, 707.2: each source sees its own host every combat, then APNAP orders the stack.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoAttachmentsEachTriggerInBothCombats(bool sameHost)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        var host = Ready(game, game.Alice);
        var other = Ready(game, game.Alice);
        var source = Attachment(game, game.Alice);
        source.AttachTo(host);
        var copy = TokenFactory.CreateCopies(source, game.Bob, 1, game.Services.Zones).Single();
        copy.AttachTo(sameHost ? host : other);
        game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType != StepStateType.EndOfCombat) return;
            host.Untap();
            other.Untap();
        });
        for (var combat = 0; combat < 2; combat++)
            game.Script(game.Alice).QueueAttackers(new CombatPlan([new(host, game.Bob), new(other, game.Bob)]));
        var resolutions = game.Record<StackObjectResolvedEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(new[] { game.Bob, game.Alice, game.Bob, game.Alice }, resolutions
            .Select(resolution => resolution.StackObject).OfType<TriggeredAbility>().Select(firing => firing.Controller));
    }

    [Theory] // CR 500.8, 508.3a, 603.3a, 113.7a.
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task ShinyImpetusMakesTreasureInBothCombatsAfterTheSecondTriggerLosesItsAttachment(int seats, bool removeAura)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var host = Ready(game, game.Alice);
        var aura = (Permanent)game.Place(game.Bob, "Shiny Impetus");
        aura.AttachTo(host);
        var defender = seats == 4 ? game.Carol : game.Bob;
        game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            // CR 701.26b. A combat where the host did not tap leaves it ready.
            if (step.StepType == StepStateType.EndOfCombat && host.IsTapped) host.Untap();
        });
        var attacks = game.Record<CreatureAttacksEvent>();
        game.Services.EventBus.Subscribe<AttackersDeclaredEvent>(_ =>
        {
            if (attacks.Count != 2) return;
            game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                var pending = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
                Assert.Same(game.Bob, pending.Controller);
                Assert.Same(aura, pending.Source);
                Assert.Single(Treasures(game.Bob));
                game.Leave(removeAura ? aura : host, ZoneType.Exile);
                return PriorityAction.Pass;
            });
        });
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(host, defender)]));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(host, defender)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal([host, host], attacks.Select(attack => attack.Attacker));
        Assert.Equal(ZoneType.Exile, (removeAura ? aura : host).Zone);
        Assert.Equal(2, Treasures(game.Bob).Count());
        foreach (var seat in game.Players.Where(seat => seat != game.Bob)) Assert.Empty(Treasures(seat));

        static IEnumerable<ICard> Treasures(Player seat) =>
            seat.Zones.Battlefield.CardsView.Where(card => card.Name == "Treasure Token");
    }

    [Fact] // CR 301.5f, 508.5a: either kind of attachment sees only its host's defending player.
    public async Task TheAttackingHostsCanHaveDifferentDefenders()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]), carol: new(), dave: new());
        var first = Ready(game, game.Alice);
        var second = Ready(game, game.Alice);
        const string words = "this creature deals 1 damage to defending player";
        Attachment(game, game.Alice, words).AttachTo(first);
        Attachment(game, game.Alice, words, aura: true).AttachTo(second);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Carol)]));

        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Assert.Equal(new[] { 20, 19, 19, 20 }, game.Players.Select(seat => seat.LifeTotal));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(new[] { 20, 17, 17, 20 }, game.Players.Select(seat => seat.LifeTotal));
    }

    [Fact] // CR 603.3d, 608.2b, 400.7: even the same card returning is a new target.
    public async Task AnIllegalTargetIsNotRechosenOnResolution()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        var host = Ready(game, game.Alice);
        var target = Ready(game, game.Bob);
        var bystander = Ready(game, game.Bob);
        var armor = (Permanent)game.Place(game.Alice, "Argentum Armor");
        armor.AttachTo(host);
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(host, game.Bob)]));
        var checkedTarget = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Same(target, Assert.Single(Assert.Single(firing.ChosenTargets)));
            game.Leave(target, ZoneType.Exile);
            game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield);
            checkedTarget = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.True(checkedTarget);
        Assert.Equal(ZoneType.Battlefield, target.Zone);
        Assert.Equal(ZoneType.Battlefield, bystander.Zone);
        Assert.Empty(game.Services.Stack.GetAll());
    }

    [Fact]
    public async Task PendingAndStackedAttackTriggersResolveInAForkAndItsFork()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]), carol: new(), dave: new());
        var host = Ready(game, game.Alice);
        const string words = "this creature deals 1 damage to defending player";
        var source = Attachment(game, game.Bob, words);
        source.AttachTo(host);
        var sourceObject = source.Ref;
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(host, game.Carol)]));
        SandboxGame[] pending = [];
        SandboxGame[] stacked = [];

        game.Services.EventBus.Subscribe<AttackersDeclaredEvent>(_ =>
        {
            Assert.Equal(1, game.Services.Triggers.PendingCount);
            pending = ForkTwice();
            source.Unattach();
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            CheckFiring(game.Game, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top));
            game.Leave(source, ZoneType.Graveyard);
            stacked = ForkTwice();
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(2, pending.Length);
        Assert.Equal(2, stacked.Length);
        foreach (var copy in pending.Concat(stacked))
        {
            Assert.Empty(copy.State.StackCopyIssues);
            if (copy.Game.Services.Stack.Top is TriggeredAbility firing) CheckFiring(copy.Game, firing);
            using (copy.Driver.Open())
                await copy.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
            Assert.Equal(new[] { 20, 20, 19, 20 }, copy.Game.Players.Select(seat => seat.LifeTotal));
        }
        Assert.Equal(17, game.Carol.LifeTotal);

        SandboxGame[] ForkTwice()
        {
            var copy = Fork(game.Game);
            return [copy, Fork(copy.Game)];
        }

        static SandboxGame Fork(CoreGame live) => SandboxGame.From(live.Players, new GameRandom(1),
            _ => new ScriptedAgent { PlainAnswers = true }, live.Services.Stack, live.Services.TurnState, live.Services.Cards);

        void CheckFiring(CoreGame live, TriggeredAbility firing)
        {
            Assert.Equal(sourceObject, firing.SourceObject);
            Assert.Same(live.Players[1], firing.Controller);
            Assert.Same(live.Players[2], firing.TriggeringAttack?.DefendingPlayer);
        }
    }

    [Fact]
    public async Task FortyAttachmentsOnFortyAttackersProduceFortyFirings()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        var attacks = Enumerable.Range(0, 40).Select(_ =>
        {
            var host = Ready(game, game.Alice);
            Attachment(game, game.Alice).AttachTo(host);
            return new AttackerDeclaration(host, game.Bob);
        }).ToArray();
        game.Script(game.Alice).QueueAttackers(new CombatPlan(attacks));
        var changes = game.Record<LifeChangedEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(40, changes.Count(e => e.Player == game.Alice && e.NewLife > e.PreviousLife));
    }

    [Theory]
    [InlineData("Whenever equipped creature attacks alone with company", "draw a card")]
    [InlineData("Whenever enchanted creature attacks or blocks", "draw a card")]
    [InlineData("Whenever enchanted permanent attacks", "draw a card")]
    [InlineData("Whenever equipped creature you control attacks", "draw a card")]
    [InlineData("Whenever equipped creature attacks", "it deals 1 damage to defending player")]
    [InlineData("Whenever enchanted creature attacks", "you create a Treasure token for each creature it controls")]
    [InlineData("Whenever enchanted creature attacks", "each opponent creates a Treasure token")]
    public void MissingOrAdditionalWordsDoNotClaimAnAttachedAttack(string head, string words) =>
        Assert.Null(TriggerProductGame.TryFrame(head, words));

    [Theory]
    [InlineData("Whenever equipped creature attacks", "put a +1/+1 counter on it", typeof(EffectDef.PutCounters))]
    [InlineData("Whenever equipped creature attacks", "it gains flying until end of turn", typeof(EffectDef.GrantKeywords))]
    [InlineData("Whenever enchanted creature attacks", "you scry 2", typeof(EffectDef.LibraryLook))]
    [InlineData("Whenever enchanted creature attacks", "you create a Treasure token for each creature you control",
        typeof(EffectDef.CreatePredefinedTokens))]
    public void AttachedAttackBindsTheCompleteInstruction(string head, string words, Type effect)
    {
        var frame = TriggerProductGame.Frame(head, words);
        Assert.True(frame.When is TriggerDef.ObjectAttacks { Host: not null });
        Assert.Equal(effect, frame.Effect.GetType());
    }

    private static Permanent Attachment(TestGame game, Player owner, string words = "you gain 1 life", bool aura = false)
    {
        var definition = aura
            ? CardDefinition.Enchantment("Fixture attachment", "").WithSubtype(CardSubtype.Aura)
                .WithAbility(new Majik.Core.CardText.Families.EnchantCreatureFamily.EnchantCreatureDef())
            : CardDefinition.Artifact("Fixture attachment", "").WithSubtype(CardSubtype.Equipment);
        var frame = TriggerProductGame.Frame(AttachedAttackEventGame.Equipped, words);
        return (Permanent)game.Place(owner, DefinitionBuild.Build(definition.WithAbility(frame).Build(), owner));
    }

    private static Permanent Ready(TestGame game, Player owner, ZoneType zone = ZoneType.Battlefield)
    {
        var creature = (Permanent)game.Place(owner, "Grizzly Bears", zone);
        creature.ClearSummoningSickness();
        return creature;
    }
}
