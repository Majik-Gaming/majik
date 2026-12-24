using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Rules;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>Triggered abilities that deal damage to a chosen target (CR 115.4, 120.3, 603.3d, 608.2b), at two and four
/// seats: the source as it last existed (CR 113.7a, 608.2h), protection, the targets offered, illegal targets, several
/// triggers, an announced X (CR 107.3m), defending player (CR 508.5), commander damage (CR 903.10a), and a forked and a
/// replayed game.</summary>
public sealed class DamageTriggersInAGameTests
{
    private static TestGame Table(int seats, GameFormat format = GameFormat.Modern, TestSeat? alice = null) =>
        seats == 2 ? new TestGame(alice, format: format) : new TestGame(alice, format: format,
            carol: new TestSeat(), dave: new TestSeat());

    private static Player Foe(TestGame game) => game.Players[^1];

    private static Permanent Put(TestGame game, Player owner, string name) => (Permanent)game.Place(owner, name);

    private static Permanent Bulwark(TestGame game, Player owner, params string[] keywords)
    {
        var card = CardDefinition.Creature("Fixture Bulwark", "", 1, 20);
        foreach (var keyword in keywords) card.WithKeyword(keyword);
        return (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(card.Build(), owner));
    }

    private static Card Fixture(Player owner, string words, params string[] keywords)
    {
        var card = CardDefinition.Creature("Fixture Source", "", 2, 8)
            .WithAbility(TriggerProductGame.Frame("When this creature enters", words));
        foreach (var keyword in keywords) card.WithKeyword(keyword);
        return (Card)DefinitionBuild.Build(card.Build(), owner);
    }

    private static List<object> Offered(TestGame game, Player you, Func<IReadOnlyList<object>, object> choose)
    {
        var offered = new List<object>();
        game.Script(you).OtherTargets = request =>
        {
            offered.AddRange(request.LegalCandidates);
            return [choose(request.LegalCandidates)];
        };
        return offered;
    }

    // The instant is cast with the entry trigger waiting, so it resolves first.
    private static async Task Murder(TestGame game, Player caster, Permanent victim)
    {
        game.AddMana(caster, "BBB");
        (await game.CastAsync(caster, game.Place(caster, "Murder", ZoneType.Hand), victim)).Should().BeTrue();
    }

    [Theory]
    [InlineData(2, "lifelink")]
    [InlineData(4, "lifelink")]
    [InlineData(2, "infect")]
    [InlineData(4, "infect")]
    [InlineData(2, "deathtouch")]
    [InlineData(4, "deathtouch")]
    public async Task ASourceThatHasLeftDealsItsDamageAsItLastExisted(int seats, string keyword)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var foe = Foe(game);
        var target = Bulwark(game, foe);
        Offered(game, you, _ => keyword == "deathtouch" ? target : foe);
        var source = game.Enter(you, Fixture(you, "this creature deals 2 damage to any target", keyword));

        await Murder(game, foe, (Permanent)source);
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Graveyard);
        you.LifeTotal.Should().Be(keyword == "lifelink" ? 22 : 20);
        foe.LifeTotal.Should().Be(keyword == "lifelink" ? 18 : 20);
        foe.PoisonCounters.Should().Be(keyword == "infect" ? 2 : 0);
        target.Zone.Should().Be(keyword == "deathtouch" ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATargetThatHasLeftTakesNoDamageAndGivesNoLife(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var foe = Foe(game);
        var target = Bulwark(game, foe);
        var bystander = Bulwark(game, foe);
        Offered(game, you, _ => target);
        game.Enter(you, Fixture(you, "this creature deals 2 damage to any target", "lifelink"));

        await Murder(game, foe, target);
        await game.ResolveAsync();

        bystander.MarkedDamage.Should().Be(0);
        game.Players.Should().OnlyContain(seat => seat.LifeTotal == 20);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ProtectionFromTheSourcesColourIsNeverOffered(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var foe = Foe(game);
        var paladin = Put(game, foe, "Paladin en-Vec");
        var bears = Put(game, foe, "Grizzly Bears");
        var offered = Offered(game, you, _ => bears);

        var kavu = game.Enter(you, "Flametongue Kavu");
        await game.ResolveAsync();

        offered.Should().BeEquivalentTo(new object[] { bears, kavu });
        paladin.MarkedDamage.Should().Be(0);
        bears.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnyTargetOffersExactlyPlayersCreaturesPlaneswalkersAndBattles(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var foe = Foe(game);
        var mine = Put(game, you, "Grizzly Bears");
        var theirs = Put(game, foe, "Grizzly Bears");
        var walker = Put(game, foe, "Chandra Nalaar");
        var battle = (Permanent)await game.EnterAsync(foe, "Invasion of Gobakhan");
        Put(game, foe, "Sol Ring");
        Put(game, foe, "Mountain");
        var offered = Offered(game, you, _ => foe);

        var archer = game.Enter(you, "Skeleton Archer");
        await game.ResolveAsync();

        offered.Should().BeEquivalentTo([.. game.Players.Cast<object>(), mine, theirs, walker, battle, archer]);
        foe.LifeTotal.Should().Be(19);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnotherTargetNeverOffersTheSource(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var alone = Offered(game, you, candidates => candidates.OfType<Permanent>().OrderByDescending(p => p.Name == "Fixture Bulwark").First());
        var source = (Permanent)game.Enter(you, Fixture(you, "this creature deals 1 damage to another target creature"));
        await game.ResolveAsync();

        alone.Should().BeEmpty("with no other creature the ability is removed from the stack (CR 603.3d)");
        source.MarkedDamage.Should().Be(0);

        var other = Bulwark(game, Foe(game));
        game.Enter(you, Fixture(you, "this creature deals 1 damage to another target creature"));
        await game.ResolveAsync();

        other.MarkedDamage.Should().Be(1);
        source.MarkedDamage.Should().Be(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PreventedDamageGainsNoLife(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var foe = Foe(game);
        Offered(game, you, _ => foe);
        game.Enter(you, Fixture(you, "this creature deals 2 damage to any target", "lifelink"));
        game.AddMana(foe, "W");
        game.Script(foe).QueueMode(1);
        (await game.CastAsync(foe, game.Place(foe, "Healing Salve", ZoneType.Hand), foe)).Should().BeTrue();

        await game.ResolveAsync();

        foe.LifeTotal.Should().Be(20);
        you.LifeTotal.Should().Be(20);
    }

    // CR 614.9, 702.15b: the source still deals the damage, to the new recipient, and its lifelink still sees it.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task RedirectedDamageIsDealtToTheNewRecipientOnly(int seats, bool toACreature)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var foe = Foe(game);
        var shield = Bulwark(game, foe);
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => ReferenceEquals(intent.TargetPlayer, foe),
            (intent, _) => toACreature ? intent with { TargetPlayer = null, TargetCreature = shield }
                : intent with { TargetPlayer = game.Bob }));
        Offered(game, you, _ => foe);

        game.Enter(you, Fixture(you, "this creature deals 2 damage to any target", "lifelink"));
        await game.ResolveAsync();

        foe.LifeTotal.Should().Be(20);
        shield.MarkedDamage.Should().Be(toACreature ? 2 : 0);
        if (!toACreature) game.Bob.LifeTotal.Should().Be(18);
        you.LifeTotal.Should().Be(22);
    }

    // CR 113.7a, 109.5, 702.15b: "you" chose the target and the ability stays yours; the life goes to whoever controls the
    // source as it deals the damage.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASourceStolenWithItsTriggerWaitingGivesTheLifeToItsNewController(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var foe = Foe(game);
        var target = Bulwark(game, foe);
        Offered(game, you, _ => target);
        var source = (Permanent)game.Enter(you, Fixture(you, "this creature deals 2 damage to any target", "lifelink"));
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(source, foe));

        await game.ResolveAsync();

        target.MarkedDamage.Should().Be(2);
        foe.LifeTotal.Should().Be(22);
        you.LifeTotal.Should().Be(20);
    }

    // CR 800.4a, 608.2b: the player is gone before the ability resolves; nobody else is damaged and the game goes on.
    [Theory]
    [InlineData("Whenever this creature deals combat damage to a player", "this creature deals 1 damage to that player")]
    [InlineData("Whenever this creature attacks", "this creature deals 1 damage to defending player")]
    [InlineData("Whenever this creature attacks", "this creature deals 1 damage to target opponent")]
    public async Task APlayerWhoLeftIsDealtNothingAndNobodyIsInTheirPlace(string head, string words)
    {
        using var game = Table(4, alice: new TestSeat(Deck: ["Island", "Island"]));
        var you = game.Alice;
        var foe = Foe(game);
        var source = (Creature)game.Place(you, (Card)DefinitionBuild.Build(CardDefinition.Creature("Fixture Source", "", 2, 8)
            .WithKeyword("lifelink").WithAbility(TriggerProductGame.Frame(head, words)).Build(), you));
        source.ClearSummoningSickness();
        Offered(game, you, _ => foe);
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, foe)]));
        var left = false;
        var step = head.EndsWith("attacks", StringComparison.Ordinal) ? StepStateType.DeclareAttackers : StepStateType.CombatDamage;
        game.Script(you).QueuePriorityAt(step, _ =>
        {
            game.Services.Stack.Count.Should().Be(1, "the ability waits for the player it names");
            game.Game.Leave(foe, LeaveReason.Conceded);
            left = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you, turn: 2);

        left.Should().BeTrue();
        game.Players.Where(seat => seat != foe && seat != you).Should().OnlyContain(seat => seat.LifeTotal == 20);
        you.LifeTotal.Should().Be(step == StepStateType.CombatDamage ? 22 : 20, "only the combat damage was dealt");
        game.Services.Stack.Count.Should().Be(0);
    }

    // CR 603.3b: the active player's abilities go on the stack first, each player's in the order that player chooses.
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task SeveralDamageTriggersGoOnTheStackInApnapOrderAsEachControllerChooses(int seats, bool reversed)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var foe = Foe(game);
        game.SetTurn(you);
        foreach (var (owner, amount) in new[] { (foe, 1), (you, 2), (you, 3) })
            game.Place(owner, (Card)DefinitionBuild.Build(CardDefinition.Creature("Fixture Source", "", 1, 8)
                .WithAbility(TriggerProductGame.Frame("Whenever another creature dies", $"this creature deals {amount} damage to target opponent"))
                .Build(), owner));
        Offered(game, you, _ => foe);
        Offered(game, foe, _ => you);
        if (reversed) game.Script(you).QueueTriggerOrder(waiting => [.. waiting.Reverse()]);
        var dealt = game.Record<DamageDealtEvent>();
        var victim = Put(game, foe, "Grizzly Bears");

        game.Leave(victim, ZoneType.Graveyard);
        await game.ResolveAsync();

        dealt.Select(hit => hit.Amount).Should().Equal(reversed ? new[] { 1, 2, 3 } : new[] { 1, 3, 2 });
        you.LifeTotal.Should().Be(19);
        foe.LifeTotal.Should().Be(15);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADeclinedMayDealsNothing(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var flier = Put(game, Foe(game), "Serra Angel");
        Offered(game, you, _ => flier);
        game.Script(you).QueueYesNo(false);

        game.Enter(you, "Geistcatcher's Rig");
        await game.ResolveAsync();

        flier.MarkedDamage.Should().Be(0);
        flier.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoTriggersAtOnceEachDealTheirOwnDamage(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var foe = Foe(game);
        var victim = Bulwark(game, foe);
        Put(game, you, "Vigilante Justice");
        Put(game, you, "Vigilante Justice");
        game.Script(you).QueueTargets([foe]);
        game.Script(you).QueueTargets([victim]);

        game.Enter(you, "Elite Vanguard");
        await game.ResolveAsync();

        foe.LifeTotal.Should().Be(19);
        victim.MarkedDamage.Should().Be(1);
    }

    [Theory]
    [InlineData(2, 3)]
    [InlineData(4, 3)]
    [InlineData(2, 0)]
    public async Task TheAnnouncedXIsDealt(int seats, int x)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var foe = Foe(game);
        game.AddMana(you, "R" + new string('R', x));
        game.Script(you).QueueX(x);
        Offered(game, you, _ => foe);

        (await game.CastAsync(you, game.Place(you, "Ajani's Anguish", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        foe.LifeTotal.Should().Be(20 - x);
    }

    [Fact]
    public async Task PutOntoTheBattlefieldWithoutBeingCastXIsZero()
    {
        using var game = Table(2);
        var foe = Foe(game);
        Offered(game, game.Alice, _ => foe);

        game.Enter(game.Alice, "Ajani's Anguish");
        await game.ResolveAsync();

        foe.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AttackingAPlaneswalkerItDamagesThatPlaneswalkersController(int seats)
    {
        using var game = Table(seats, alice: new TestSeat(Deck: ["Island", "Island"]));
        var you = game.Alice;
        var defender = game.Players[1];
        var walker = Put(game, defender, "Chandra Nalaar");
        var perforator = (Creature)Put(game, you, "Falkenrath Perforator");
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(perforator, walker)]));

        await game.RunTurnAsync(you, turn: 2);

        defender.LifeTotal.Should().Be(19, "CR 508.5: the defending player is the planeswalker's controller");
        game.Players.Where(seat => seat != defender).Should().OnlyContain(seat => seat.LifeTotal == 20);
        walker.Counters.Count(CounterType.Loyalty).Should().Be(4, "the combat damage went to the planeswalker");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACommandersAbilityDamageIsNotCombatDamage(int seats)
    {
        const string name = "Surtr, Fiery Jötun";
        var others = new TestSeat(Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island"], Commanders: [name]), others, format: GameFormat.Commander,
            carol: seats == 4 ? others : null, dave: seats == 4 ? others : null);
        var you = game.Alice;
        var foe = Foe(game);
        var surtr = (Creature)game.Place(you, game.CommandersOf(you)[0]);
        Offered(game, you, _ => foe);
        game.AddMana(you, "R");

        (await game.CastAsync(you, game.Place(you, "Sol Ring", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        var commanders = you.Game!.Commanders!;
        foe.LifeTotal.Should().Be(37);
        var life = foe.LifeTotal;
        commanders.CombatDamageDealt(surtr.InstanceId, foe.Id).Should().Be(0, "CR 903.10a");

        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(surtr, foe)]));
        await game.RunTurnAsync(you, turn: 2);

        foe.LifeTotal.Should().Be(life - 5);
        commanders.CombatDamageDealt(surtr.InstanceId, foe.Id).Should().Be(5, "only the combat damage is counted");
    }

    // The entry trigger on the stack with its target chosen resolves the same in the live game, a copy of it and the game
    // replayed from a save.
    [Fact]
    public async Task AStackedDamageTriggerSurvivesForkAndSaveAndReplay()
    {
        const int seed = 7311;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: ["Skeleton Archer"], Battlefield: ["Swamp", "Swamp", "Swamp", "Swamp"]), new Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var card = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == "Skeleton Archer");
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(maxTurns: 1, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var prompt = await Read(prompts.Reader);
            while (live.LiveStack.Top is not ITriggeredAbility)
            {
                GameCommand command = prompt.PlayerId == live.Alice.Id
                    && prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true
                    ? new CastSpellCommand(card.InstanceId, [], null, null)
                    : prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                        ? new ChooseTargetsCommand([live.Bob.Id])
                    : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                        ? new ChooseManaCommand([])
                        : SnapshotReplayTests.NextCommand(live, prompt);
                await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Read(prompts.Reader);
            }

            var fork = SandboxGame.From(live.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
                liveStack: live.LiveStack);
            using (fork.Driver.Open())
                await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
            var forked = fork.State.Players.Select(p => p.LifeTotal).ToArray();
            live.Seats.Should().OnlyContain(p => p.LifeTotal == 20, "the copy shares nothing with the live game");

            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);
            var replayPrompt = await Read(replayPrompts.Reader);
            while (replayPrompts.Reader.TryRead(out var later)) replayPrompt = later;

            var actual = await Finish(live, prompts.Reader, prompt);
            (await Finish(replay, replayPrompts.Reader, replayPrompt)).Should().Equal(actual);
            forked.Should().Equal(actual);
            actual.Sum().Should().Be(39, "one player took 1 damage");
        }
        finally
        {
            await stop.CancelAsync();
        }

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) =>
            reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<int[]> Finish(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt)
        {
            while (facade.LiveStack.Count != 0)
            {
                await facade.SubmitAsync(new PassPriorityCommand { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Read(reader);
            }

            return [.. facade.Seats.Select(p => p.LifeTotal)];
        }
    }
}
