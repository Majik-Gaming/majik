using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Combat.Declarations;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "Target creature defending player controls" in a trigger definition, dealt damage by the source (CR 508.5, 802.2a,
/// 603.3d, 608.2b), played with Tyrant's Familiar, whose ability is quoted by its commander static (CR 903.3, 611.3a).
/// </summary>
[Trait("Category", "Guard")]
public sealed class DefendingPlayerDamageInAGameTests
{
    private const string Familiar = "Tyrant's Familiar";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = AttackDefenderCreatureDamagePartition.Name;
    private const string Whelp = "Hellkite Whelp";
    private const string Isamaru = "Isamaru, Hound of Konda";

    // ---- CR 611.3a: the bonus and the ability come with the commander ----

    [Fact]
    public async Task WithTheCommanderItIsSevenSevenAndDealsSevenToTheDefendersCreature()
    {
        using var game = Commanders();
        var familiar = Ready(game, game.Alice);
        Command(game, game.Alice);
        var victim = Victim(game, game.Bob);
        game.Script(game.Alice).QueueTargets([victim]);

        StaticBonusProof.Stats(familiar).Should().Be((7, 7));
        await Attack(game, game.Alice, (familiar, game.Bob));

        victim.MarkedDamage.Should().Be(7);
        Request(game, game.Alice).LegalCandidates.Should().Equal(victim);
        Request(game, game.Alice).Description.Should().Be("target creature defending player controls");
    }

    // Haste is printed: a Familiar that entered this turn attacks, with the commander or without (CR 702.10b).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ItAttacksTheTurnItEntersAndHasTheAbilityOnlyWithTheCommander(bool commanded)
    {
        using var game = Commanders();
        if (commanded) Command(game, game.Alice);
        var familiar = (Permanent)game.Enter(game.Alice, Familiar);
        var victim = Victim(game, game.Bob);
        game.Script(game.Alice).OtherTargets = request => [request.LegalCandidates[0]];

        StaticBonusProof.Stats(familiar).Should().Be(commanded ? (7, 7) : (5, 5));
        await Attack(game, game.Alice, (familiar, game.Bob));

        victim.MarkedDamage.Should().Be(commanded ? 7 : 0);
        game.Script(game.Alice).TargetRequestsSeen.Should().HaveCount(commanded ? 1 : 0);
    }

    // CR 603.10a does not apply: the condition is read as it attacks (CR 603.2, 508.1m); later changes do nothing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFiredTriggerResolvesAfterTheCommanderLeaves(bool familiarLeavesToo)
    {
        using var game = Commanders();
        var familiar = Ready(game, game.Alice);
        var commander = Command(game, game.Alice);
        var victim = Victim(game, game.Bob);
        game.Script(game.Alice).QueueTargets([victim]);
        await Declare(game, game.Alice, (familiar, game.Bob));
        await Announce(game, game.Alice);

        game.Script(game.Alice).QueueYesNo(false);
        game.Leave(commander, ZoneType.Exile);
        StaticBonusProof.Stats(familiar).Should().Be((5, 5));
        var hits = game.Record<DamageDealtEvent>();
        if (familiarLeavesToo) game.Leave(familiar, ZoneType.Graveyard);
        await game.ResolveAsync();

        victim.MarkedDamage.Should().Be(7, "the ability exists apart from its source (CR 113.7a, 608.2h)");
        hits.Should().ContainSingle().Which.SourceCard.Should().BeSameAs(familiar);
    }

    // CR 508.5: the defending player is still the one attacked after the attacker is removed from combat.
    [Fact]
    public async Task AnAttackerRemovedFromCombatStillDealsItsDamage()
    {
        using var game = Commanders();
        var familiar = Ready(game, game.Alice);
        Command(game, game.Alice);
        var victim = Victim(game, game.Bob);
        game.Script(game.Alice).QueueTargets([victim]);
        await Declare(game, game.Alice, (familiar, game.Bob));
        await Announce(game, game.Alice);

        using (game.Game.EnterScope()) LiveAttack.End(game.Alice);
        await game.ResolveAsync();

        victim.MarkedDamage.Should().Be(7);
    }

    // ---- CR 508.5, 802.2a: whose creatures are offered ----

    [Fact]
    public async Task EachTriggerOffersItsOwnDefendingPlayersCreaturesAtFourSeats()
    {
        using var game = Commanders(seats: 4);
        var first = Ready(game, game.Alice);
        var second = Ready(game, game.Alice);
        Command(game, game.Alice);
        var mine = Victim(game, game.Alice);
        var bobs = Victim(game, game.Bob);
        var carols = Victim(game, game.Carol);
        var daves = Victim(game, game.Players[3]);
        game.Script(game.Alice).OtherTargets = request => [request.LegalCandidates[0]];

        await Attack(game, game.Alice, (first, game.Bob), (second, game.Carol));

        game.Script(game.Alice).TargetRequestsSeen.Select(r => r.LegalCandidates.Single())
            .Should().BeEquivalentTo(new object[] { bobs, carols });
        (bobs.MarkedDamage, carols.MarkedDamage, daves.MarkedDamage, mine.MarkedDamage).Should().Be((7, 7, 0, 0));
    }

    [Fact]
    public async Task AnAttackOnAPlaneswalkerOffersItsControllersCreatures()
    {
        using var game = Commanders(seats: 3);
        var familiar = Ready(game, game.Alice);
        Command(game, game.Alice);
        var walker = (Permanent)game.Place(game.Carol, (Permanent)DefinitionBuild.Build(
            CardDefinition.Planeswalker("Fixture Walker", "{3}", 4).Build(), game.Carol));
        Victim(game, game.Bob);
        var victim = Victim(game, game.Carol);
        game.Script(game.Alice).OtherTargets = request => [request.LegalCandidates[0]];

        await Attack(game, game.Alice, (familiar, walker));

        Request(game, game.Alice).LegalCandidates.Should().Equal(victim);
        victim.MarkedDamage.Should().Be(7);
    }

    // CR 508.5, 506.4c: the walker leaves combat with its controller, and the defending player stays the one attacked.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATakenPlaneswalkerDoesNotChangeTheDefendingPlayer(bool afterTheTarget)
    {
        using var game = Commanders(seats: 3);
        var familiar = Ready(game, game.Alice);
        Command(game, game.Alice);
        var walker = (Permanent)game.Place(game.Carol, (Permanent)DefinitionBuild.Build(
            CardDefinition.Planeswalker("Fixture Walker", "{3}", 4).Build(), game.Carol));
        var bystander = Victim(game, game.Bob);
        var victim = Victim(game, game.Carol);
        game.Script(game.Alice).OtherTargets = request => [request.LegalCandidates[0]];
        await Declare(game, game.Alice, (familiar, walker));

        if (afterTheTarget) await Announce(game, game.Alice);
        game.Services.Effects.Register(ControlEffects.Gain(walker, game.Bob));
        game.CheckStateBasedActions();
        if (!afterTheTarget) await Announce(game, game.Alice);
        await game.ResolveAsync();

        Request(game, game.Alice).LegalCandidates.Should().Equal(victim);
        (victim.MarkedDamage, bystander.MarkedDamage).Should().Be((7, 0));
    }

    [Fact]
    public async Task AnAttackOnABattleOffersItsProtectorsCreatures()
    {
        using var game = Commanders(seats: 3);
        var familiar = Ready(game, game.Alice);
        Command(game, game.Alice);
        game.Script(game.Bob).QueueChoice(_ => [game.Carol]);
        var battle = (Permanent)await game.EnterAsync(game.Bob, "Invasion of Gobakhan");
        Victim(game, game.Bob);
        var victim = Victim(game, game.Carol);
        game.Script(game.Alice).OtherTargets = request => [request.LegalCandidates[0]];

        await Attack(game, game.Alice, (familiar, battle));

        Request(game, game.Alice).LegalCandidates.Should().Equal(victim);
        victim.MarkedDamage.Should().Be(7);
    }

    [Fact]
    public async Task WithNoLegalCreatureTheTriggerIsRemovedWithNoPrompt()
    {
        using var game = Commanders();
        var familiar = Ready(game, game.Alice);
        Command(game, game.Alice);
        Victim(game, game.Alice);

        await Declare(game, game.Alice, (familiar, game.Bob));
        game.Services.Triggers.PendingCount.Should().Be(1);
        await Announce(game, game.Alice);

        game.Services.Stack.GetAll().Should().BeEmpty("CR 603.3d");
        game.Script(game.Alice).TargetRequestsSeen.Should().BeEmpty();
    }

    // ---- CR 608.2b ----

    [Theory]
    [InlineData("control")]
    [InlineData("not a creature")]
    [InlineData("hexproof")]
    [InlineData("left and returned")]
    public async Task AnIllegalTargetIsDealtNothing(string change)
    {
        using var game = Commanders(seats: 3);
        var familiar = Ready(game, game.Alice);
        Command(game, game.Alice);
        var victim = Victim(game, game.Bob);
        game.Script(game.Alice).QueueTargets([victim]);
        await Declare(game, game.Alice, (familiar, game.Bob));
        await Announce(game, game.Alice);
        var hits = game.Record<DamageDealtEvent>();

        if (change == "control") game.Services.Effects.Register(ControlEffects.Gain(victim, game.Carol));
        else if (change == "not a creature") game.Services.Effects.Register(TypeEffects.NotACreature(victim));
        else if (change == "hexproof") game.Services.Effects.Register(AbilityEffects.Grant(victim, "Hexproof"));
        else
        {
            game.Leave(victim, ZoneType.Exile);
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(victim, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        }
        await game.ResolveAsync();

        hits.Should().BeEmpty();
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    [Fact]
    public async Task ADefenderWhoConcedesWithTheTriggerOnTheStackIsDealtNothing()
    {
        using var game = Commanders(seats: 3);
        var familiar = Ready(game, game.Alice);
        Command(game, game.Alice);
        var victim = Victim(game, game.Bob);
        game.Script(game.Alice).QueueTargets([victim]);
        await Declare(game, game.Alice, (familiar, game.Bob));
        await Announce(game, game.Alice);
        var hits = game.Record<DamageDealtEvent>();

        using var scope = game.Game.EnterScope();
        var leaving = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();
        await leaving;

        hits.Should().BeEmpty("CR 800.4a");
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    // CR 115.7c: a changed target is judged by the trigger's own defending player: Spellskite takes it only there.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ItsTargetCanBeChangedOnlyToACreatureOfTheDefendingPlayer(bool defenders)
    {
        using var game = Commanders();
        var familiar = Ready(game, game.Alice);
        Command(game, game.Alice);
        var victim = Victim(game, game.Bob);
        var skite = (Permanent)game.Place(defenders ? game.Bob : game.Alice, "Spellskite");
        game.Script(game.Alice).QueueTargets([victim]);
        await Declare(game, game.Alice, (familiar, game.Bob));
        await Announce(game, game.Alice);
        var trigger = game.Services.Stack.GetAll().Single();
        var redirector = defenders ? game.Bob : game.Alice;
        game.AddMana(redirector, "U");

        (await game.ActivateAsync(redirector, skite.Abilities.OfType<IActivatedAbility>().Single(), trigger)).Should().BeTrue();
        await game.ResolveAsync();

        victim.MarkedDamage.Should().Be(defenders ? 0 : 7);
        skite.Zone.Should().Be(defenders ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    // CR 700.2b, 603.3c: a mode is offered only when this attack's defending player has a creature. No printed card has the
    // target in a mode yet. A copy keeps the defending player of the firing it copies (CR 707.10, 707.10b).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AModeIsJudgedByTheDefendingPlayerAndACopyKeepsThatPlayer(bool defended)
    {
        using var game = Commanders(seats: 4);
        var frame = new TriggeredAbilityDef(new TriggerDef.AttacksSelf("this creature"), new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("Put a +1/+1 counter on this creature.", default,
                new EffectDef.PutCounters(new Affected.ThisObject(), Majik.Core.Counters.CounterType.PlusOnePlusOne, 1)),
            new ModeDef("It deals 2 damage to target creature defending player controls.",
                Seq.Of(TargetSpec.CreatureDefendingPlayerControls),
                new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(2))))));
        var attacker = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture attacker", "{R}", 3, 3).WithAbility(frame).Build(), game.Alice));
        attacker.ClearSummoningSickness();
        Victim(game, game.Carol);
        var victim = defended ? Victim(game, game.Bob) : null;
        game.Script(game.Alice).QueueMode(defended ? 1 : 0);
        if (defended) game.Script(game.Alice).QueueTargets([victim!]);

        await Declare(game, game.Alice, (attacker, game.Bob));
        await Announce(game, game.Alice);

        var original = game.Services.Stack.TargetableEntries().OfType<Majik.Core.Stack.StackEntry>().Single();
        ((TriggeredAbility)original.Object).ModeOfEntry(original.Id)!.Value.Choice.Should().Equal(defended ? 1 : 0);
        game.Script(game.Alice).TargetRequestsSeen.Should().HaveCount(defended ? 1 : 0);
        if (defended)
        {
            Request(game, game.Alice).LegalCandidates.Should().Equal(victim!);
            var copy = Majik.Core.Stack.OntoTheStack.CopyTriggeredMode(game.Services.Stack, original, game.Carol, game.Services.EventBus);
            copy.DefendingPlayer.Should().BeSameAs(game.Bob);
        }
        await game.ResolveAsync();

        attacker.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne).Should().Be(defended ? 0 : 1);
        if (defended) victim!.MarkedDamage.Should().Be(4, "the ability and its copy each deal 2");
    }

    // ---- control: "your commander" and the trigger follow the Familiar's controller ----

    [Fact]
    public async Task AStolenFamiliarAsksItsNewControllerAndAttacksTheirDefender()
    {
        using var game = Commanders(seats: 3);
        var familiar = Ready(game, game.Alice);
        Command(game, game.Alice);
        game.Services.Effects.Register(ControlEffects.Gain(familiar, game.Bob));
        StaticBonusProof.Stats(familiar).Should().Be((5, 5), "Bob's commander is asked (CR 109.5)");
        Command(game, game.Bob);
        familiar.ClearSummoningSickness();
        var victim = Victim(game, game.Carol);
        Victim(game, game.Alice);
        game.Script(game.Bob).OtherTargets = request => [request.LegalCandidates[0]];

        await Attack(game, game.Bob, (familiar, game.Carol));

        Request(game, game.Bob).LegalCandidates.Should().Equal(victim);
        victim.MarkedDamage.Should().Be(7);
        game.Script(game.Alice).TargetRequestsSeen.Should().BeEmpty();
    }

    // ---- ordinary damage from the Familiar ----

    [Fact]
    public async Task LifelinkAndDeathtouchApplyToItsDamage()
    {
        using var game = Commanders();
        var familiar = Ready(game, game.Alice);
        Command(game, game.Alice);
        game.Services.Effects.Register(AbilityEffects.Grant(familiar, "Lifelink"));
        game.Services.Effects.Register(AbilityEffects.Grant(familiar, "Deathtouch"));
        var victim = Victim(game, game.Bob, toughness: 20);
        game.Script(game.Alice).QueueTargets([victim]);
        var life = game.Alice.LifeTotal;

        await Attack(game, game.Alice, (familiar, game.Bob));

        game.Alice.LifeTotal.Should().Be(life + 7);
        victim.Zone.Should().Be(ZoneType.Graveyard);
    }

    // 7 doubled and then halved (rounded up in the prevention) is 7; halved first is 3, doubled 6.
    [Theory]
    [InlineData(0, 6)]
    [InlineData(1, 7)]
    public async Task TheDamagedCreaturesControllerOrdersADoublingAndAHalving(int first, int dealt)
    {
        using var game = Commanders();
        var familiar = Ready(game, game.Alice);
        Command(game, game.Alice);
        game.Place(game.Alice, "Furnace of Rath");
        game.Place(game.Bob, "Gisela, Blade of Goldnight");
        var victim = Victim(game, game.Bob, toughness: 30);
        game.Script(game.Alice).QueueTargets([victim]);
        game.Script(game.Bob).QueueReplacementOrder(first);
        var hits = game.Record<DamageDealtEvent>();

        await Attack(game, game.Alice, (familiar, game.Bob));

        game.Script(game.Bob).ReplacementOrdersAsked.Should().ContainSingle("CR 616.1");
        game.Script(game.Alice).ReplacementOrdersAsked.Should().BeEmpty();
        hits.Should().ContainSingle().Which.Amount.Should().Be(dealt);
    }

    // ---- forks, replay, bots ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AForkWithTheTriggerWaitingOrOnTheStackResolvesByItself(bool stacked)
    {
        using var game = Commanders();
        var familiar = Ready(game, game.Alice);
        Command(game, game.Alice);
        var victim = Victim(game, game.Bob);
        if (stacked) game.Script(game.Alice).QueueTargets([victim]);
        await Declare(game, game.Alice, (familiar, game.Bob));
        if (stacked) await Announce(game, game.Alice);

        var sandbox = SandboxGame.From(game.Game.Players, new GameRandom(7),
            _ => new ScriptedAgent { PlainAnswers = true, OtherTargets = aim => [aim.LegalCandidates[0]] },
            game.Game.Services.Stack, game.Game.Services.TurnState,
            EmbeddedCardRepository.Shared);
        sandbox.State.IsComplete.Should().BeTrue();
        var copy = (Permanent)sandbox.Game.TryGet(victim.Ref)!;
        using (sandbox.UncheckedDriver.Open()) await sandbox.UncheckedDriver.PriorityRoundAsync();

        copy.MarkedDamage.Should().Be(7);
        victim.MarkedDamage.Should().Be(0);
    }

    [Fact]
    public async Task ABotChoosesACreatureOfTheDefendingPlayer()
    {
        using var game = Commanders();
        var familiar = Ready(game, game.Alice);
        Command(game, game.Alice);
        var mine = Victim(game, game.Alice);
        var theirs = Victim(game, game.Bob);
        await Declare(game, game.Alice, (familiar, game.Bob));
        game.SetAgent(game.Alice, new HeuristicBotAgent());

        await Announce(game, game.Alice);
        await game.ResolveAsync();

        (theirs.MarkedDamage, mine.MarkedDamage).Should().Be((7, 0));
    }

    [Fact]
    public async Task TheOpenTargetPromptReplaysWithTheSameCandidates()
    {
        const int seed = 4127;
        using var game = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var attack = await Until(game, prompts.Reader, prompt => prompt.AttackOptions is not null);
        await Submit(game, attack, new DeclareAttackersCommand([new(Of(game, Familiar).InstanceId, game.Bob.Id)]));
        var aim = await Until(game, prompts.Reader, prompt => prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)));
        var expected = new[] { Of(game, "Grizzly Bears", game.Bob).InstanceId };
        aim.Candidates!.Select(c => c.InstanceId).Should().Equal(expected);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            onFacadeCreated: facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt)))
            .WaitAsync(HangGuard.Bound);
        var restored = await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (replayPrompts.Reader.TryRead(out var next)) restored = next;

        restored.Candidates!.Select(c => c.InstanceId).Should().Equal(expected);
        await Submit(replay, restored, new ChooseTargetsCommand(expected));
        await Submit(game, aim, new ChooseTargetsCommand(expected));
        await Until(replay, replayPrompts.Reader, _ => replay.LiveStack.Count == 0);
        await Until(game, prompts.Reader, _ => game.LiveStack.Count == 0);
        Of(replay, "Grizzly Bears", replay.Bob).Zone.Should().Be(ZoneType.Graveyard);
        Of(game, "Grizzly Bears", game.Bob).Zone.Should().Be(ZoneType.Graveyard);

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var facade = LiveTable.CreateCommander(new Seat(Battlefield: [Familiar]), Isamaru,
                new Seat(Battlefield: ["Grizzly Bears"]), Isamaru).Facade;
            facade.Place(facade.Alice, facade.Alice.Zones.Command.GetCards().Single(), ZoneType.Battlefield);
            return facade;
        }

        static Card Of(GameFacade facade, string name, Player? owner = null)
        {
            owner ??= facade.Alice;
            return (Card)owner.Zones.Battlefield.GetCards().Concat(owner.Zones.Graveyard.GetCards()).Single(c => c.Name == name);
        }
    }

    // ---- the triggered partition: the same ability printed on the creature itself (Hellkite Whelp) ----

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public async Task ThePrintedLineAndItsHostileMutations(LineReading reading)
    {
        var runner = ProofRunner.For(new TriggeredLineProof());
        await runner.Baseline(reading);
        (await runner.KillsLineRemoval(reading)).Should().BeTrue();
        foreach (var mutation in runner.Mutations(reading).Cast<LineReading>())
            (await runner.Kills(reading, mutation)).Should().BeTrue(mutation.Parameters);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task ATakenAttackerAimsAtTheDefenderForItsNewController()
    {
        using var game = new TestGame(carol: new());
        var whelp = Printed(game, game.Alice);
        game.Services.Effects.Register(ControlEffects.Gain(whelp, game.Bob));
        whelp.ClearSummoningSickness();

        await Verify(game, game.Bob, game.Carol, whelp, 1);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task TheThirdSeatsCreatureIsOfferedWhenTheThirdSeatIsAttacked()
    {
        using var game = new TestGame(carol: new());
        var bystander = Victim(game, game.Bob);

        await Verify(game, game.Alice, game.Carol, Printed(game, game.Alice), 1);

        bystander.MarkedDamage.Should().Be(0);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ATokenCopyHasTheAbility()
    {
        using var game = new TestGame();
        var whelp = Printed(game, game.Alice);
        Permanent copy;
        using (game.Game.EnterScope())
            copy = (Permanent)TokenFactory.CreateCopies(whelp, game.Alice, 1, game.Services.Zones).Single();
        copy.ClearSummoningSickness();

        await Verify(game, game.Alice, game.Bob, copy, 1);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ADepartedAttackerStillDealsItsDamage()
    {
        using var game = new TestGame();
        var whelp = Printed(game, game.Alice);
        var victim = Victim(game, game.Bob);
        game.Script(game.Alice).QueueTargets([victim]);
        await Declare(game, game.Alice, (whelp, game.Bob));
        await Announce(game, game.Alice);
        var hits = game.Record<DamageDealtEvent>();

        game.Leave(whelp, ZoneType.Graveyard);
        await game.ResolveAsync();

        victim.MarkedDamage.Should().Be(1);
        hits.Should().ContainSingle().Which.SourceCard.Should().BeSameAs(whelp);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task ADoublingAppliesToItsDamage()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Furnace of Rath");

        await Verify(game, game.Alice, game.Bob, Printed(game, game.Alice), 2);
    }

    private static Permanent Printed(TestGame game, Player player)
    {
        var whelp = (Permanent)game.Place(player, Whelp);
        whelp.ClearSummoningSickness();
        return whelp;
    }

    // Only the attacked player's creature is offered and dealt the damage, by the attacker.
    private static async Task Verify(TestGame game, Player you, Player defender, Permanent attacker, int dealt)
    {
        var victim = Victim(game, defender);
        var mine = Victim(game, you);
        game.Script(you).OtherTargets = request => [request.LegalCandidates[0]];
        var hits = game.Record<DamageDealtEvent>();

        await Attack(game, you, (attacker, defender));

        if (hits.Count > 0) Request(game, you).LegalCandidates.Should().Equal(victim);
        (victim.MarkedDamage, mine.MarkedDamage).Should().Be((dealt, 0));
        hits.Should().ContainSingle().Which.SourceCard.Should().BeSameAs(attacker);
    }

    private sealed class PartitionGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Creature("Fixture attacker", "{R}", 3, 3);
            if (frame is not null) definition.WithAbility(frame);
            var attacker = (Permanent)game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));
            attacker.ClearSummoningSickness();
            return Verify(game, game.Alice, game.Bob, attacker, PrintedDamage(printed.Parameters));
        }

        internal override Task PlayCard(TestGame game, Table table, string card)
        {
            var attacker = table.Put(card);
            attacker.ClearSummoningSickness();
            var line = PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(card)!)
                .Single(printed => printed.Text.EndsWith("damage to target creature defending player controls.", StringComparison.Ordinal));
            return Verify(game, table.You, table.Foe, attacker, PrintedDamage(line.Text));
        }

        private static int PrintedDamage(string line) =>
            int.Parse(System.Text.RegularExpressions.Regex.Match(line, @"deals (\d+) damage").Groups[1].Value,
                System.Globalization.CultureInfo.InvariantCulture);

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return System.Text.RegularExpressions.Regex.Replace(line, @"deals (\d+) damage",
                m => $"deals {int.Parse(m.Groups[1].Value) + 1} damage");
            yield return line.Replace("attacks", "blocks", StringComparison.Ordinal);
            yield return line.Replace("target creature defending player controls", "any target", StringComparison.Ordinal);
            yield return line.Replace("it deals", "you may have it deal", StringComparison.Ordinal);
            yield return line.Replace("controls.", "controls, then draw a card.", StringComparison.Ordinal);
        }
    }

    private static async Task<PromptDto> Until(GameFacade facade, ChannelReader<PromptDto> reader, Func<PromptDto, bool> stop)
    {
        while (true)
        {
            var prompt = await reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (stop(prompt)) return prompt;
            await Submit(facade, prompt, SnapshotReplayTests.NextCommand(facade, prompt));
        }
    }

    private static Task Submit(GameFacade facade, PromptDto prompt, GameCommand command) =>
        facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

    // ---- the table ----

    private static TestGame Commanders(int seats = 2)
    {
        TestSeat Seat() => new(Deck: ["Forest", "Forest", "Forest", "Forest"], Commanders: [Isamaru]);
        return new TestGame(Seat(), Seat(), seats > 2 ? Seat() : null, dave: seats > 3 ? Seat() : null,
            format: GameFormat.Commander);
    }

    private static Permanent Ready(TestGame game, Player player)
    {
        var familiar = (Permanent)game.Place(player, Familiar);
        familiar.ClearSummoningSickness();
        return familiar;
    }

    private static Permanent Command(TestGame game, Player player) =>
        (Permanent)game.Place(player, game.CommandersOf(player)[0]);

    private static Creature Victim(TestGame game, Player player, int toughness = 9) =>
        game.Place(player, new Creature("Victim", "", 1, toughness));

    private static TargetRequest Request(TestGame game, Player player) => game.Script(player).TargetRequestsSeen.Single();

    internal static async Task Attack(TestGame game, Player controller, params (Permanent Attacker, object Defender)[] attacks)
    {
        await Declare(game, controller, attacks);
        await Announce(game, controller);
        await game.ResolveAsync();
    }

    internal static async Task Announce(TestGame game, Player active)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(active,
            game.Players.ToDictionary(player => player,
                player => AgentRegistry.Get(player) ?? game.Script(player)), game.Context(active));
    }

    internal static async Task Declare(TestGame game, Player controller, params (Permanent Attacker, object Defender)[] attacks)
    {
        using var scope = game.Game.EnterScope();
        var script = game.Script(controller);
        var plan = new CombatPlan([.. attacks.Select(attack => new AttackerDeclaration(attack.Attacker, attack.Defender))]);
        script.QueueAttackers(plan);
        var request = new AttackRequest(controller, [.. attacks.Select(attack => attack.Attacker)], game.Players,
            game.Services.Effects, game.Services.AttackRestrictions);
        var context = new DeclarationContext(controller, script, game.Context(controller),
            game.Services.Effects, game.Services.EventBus);
        var proposal = await AttackDeclaring.RunAsync(request, context, default);
        AttackDeclaring.Commit(proposal, game.Game.BeginCombat(controller), context);
    }
}
