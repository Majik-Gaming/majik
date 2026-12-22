using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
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
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Whenever this creature attacks, you may put a (creature type) creature card from your hand onto the battlefield
/// tapped and attacking", with pack tactics' "if" or with none (CR 508.3a, 508.4, 603.4). Games of Minion of the Mighty and
/// Preeminent Captain.</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class AttackingHandEntryInAGameTests
{
    private const string Minion = "Minion of the Mighty";
    private const string Captain = "Preeminent Captain";
    private const string Dreadmaw = "Colossal Dreadmaw";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = AttackingHandEntryPartition.Name;
    private const int ReplaySeed = 348738227;
    private const string Clause = "if you attacked with creatures with total power 6 or greater this combat^ ";

    private static readonly TestSeat Seat = new(Deck: Enumerable.Repeat("Island", 12).ToArray());

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task EveryReadingPutsItsCreatureTypeTappedAndAttacking(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Theory]
    [MemberData(nameof(Readings))]
    public async Task RemovingTheAbilityOrChangingAWordOfItBreaksTheGame(LineReading reading)
    {
        var runner = ProofRunner.For(new TriggeredLineProof());
        Assert.True(await runner.KillsLineRemoval(reading));
        var mutations = runner.Mutations(reading).Cast<LineReading>().ToArray();
        Assert.NotEmpty(mutations);
        foreach (var mutant in mutations)
            Assert.True(await runner.Kills(reading, mutant), mutant.Parameters);
    }

    private sealed class Game : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Creature("Fixture Source", "", 1, 8);
            if (frame is not null) definition.WithAbility(frame);
            var source = game.Place(game.Alice, (Card)DefinitionBuild.Build(definition.Build(), game.Alice));
            ((Creature)source).ClearSummoningSickness();
            var line = printed.Parameters;
            return PlayAttacks(game, game.Alice, game.Bob, (Permanent)source,
                line.Contains("a Dragon creature card", StringComparison.Ordinal), line.Contains("total power", StringComparison.Ordinal));
        }

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            PlayAttacks(game, table.You, table.Foe, table.Put(card), card == Minion, card == Minion);

        internal override IEnumerable<string> Mutations(string line) => new[]
        {
            line.Replace("total power 6", "total power 7", StringComparison.Ordinal),
            line.Replace("total power 6", "total power 5", StringComparison.Ordinal),
            line.Replace("Pack tactics — ", "", StringComparison.Ordinal).Replace(Clause, "", StringComparison.Ordinal),
            line.Replace("a Dragon creature", "a Soldier creature", StringComparison.Ordinal),
            line.Replace("a Soldier creature", "a Dragon creature", StringComparison.Ordinal),
        }.Where(changed => changed != line).Distinct();
    }

    // The source and a helper attack with one power less than six, then with exactly six. With no "if" one attack is enough.
    private static async Task PlayAttacks(TestGame game, Player you, Player foe, Permanent source, bool dragons, bool packTactics)
    {
        var power = source.GetEffectivePower();
        var dragon = game.Place(you, "Shivan Dragon", ZoneType.Hand);
        var soldier = game.Place(you, "Elite Vanguard", ZoneType.Hand);
        var changeling = game.Place(you, "Universal Automaton", ZoneType.Hand);
        var fodder = game.Place(you, "Dragon Fodder", ZoneType.Hand);
        // An instant with changeling has every creature type and is no creature card.
        game.Place(you, "Nameless Inversion", ZoneType.Hand);
        var wanted = dragons ? dragon : soldier;
        var offers = new List<ICard[]>();
        var declared = game.Record<CreatureAttacksEvent>();

        if (packTactics)
        {
            var short_ = Helper(game, you, 5 - power);
            Offer();
            await Attack(game, you, foe, source, short_);
            Assert.Empty(offers);
            game.Leave(short_, ZoneType.Exile);
        }

        var helper = Helper(game, you, 6 - power);
        Offer();
        var (attacking, tapped) = (false, false);
        game.Script(you).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            attacking = CombatStatus.AttackingCreatures(you).Contains(wanted);
            tapped = ((Permanent)wanted).IsTapped;
            return PriorityAction.Pass;
        });
        var before = declared.Count;
        await Attack(game, you, foe, source, helper);

        var offered = Assert.Single(offers);
        Assert.Equal(new[] { wanted, changeling }.OrderBy(card => card.Name), offered.OrderBy(card => card.Name));
        Assert.True(attacking);
        Assert.True(tapped);
        Assert.Equal(ZoneType.Battlefield, wanted.Zone);
        // CR 508.4: the entrant was never declared.
        Assert.Equal(2, declared.Count - before);
        Assert.Equal(ZoneType.Hand, fodder.Zone);

        void Offer() => game.Script(you).QueueFromHand(options =>
        {
            offers.Add([.. options]);
            return options.Contains(wanted) ? wanted : null;
        });
    }

    private static Creature Helper(TestGame game, Player you, int power)
    {
        var helper = game.Place(you, new Creature($"Helper of {power}", "", power, 8));
        helper.ClearSummoningSickness();
        return helper;
    }

    private static async Task Attack(TestGame game, Player you, Player foe, params Permanent[] attackers)
    {
        game.Script(you).QueueAttackers(new CombatPlan([.. attackers.Select(a => new AttackerDeclaration((Creature)a, foe))]));
        game.SetTurn(you);
        await game.RunTurnAsync(you);
    }

    // ── Rules around the shape ──────────────────────────────────────────

    // CR 508.4, 509.1a, 802.2a: the entrant attacks what its controller chooses, and only that defender's side blocks it.
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task TheEntrantAttacksAnotherOpponentsPlaneswalkerAndOnlyThatOpponentBlocksIt(int seats)
    {
        using var game = new TestGame(Seat, Seat, Seat, dave: seats == 4 ? Seat : null);
        var minion = Attacker(game, game.Alice, Minion);
        var helper = Attacker(game, game.Alice, Dreadmaw);
        var walker = (Permanent)game.Place(game.Carol, "Chandra, Torch of Defiance");
        walker.Counters.Add(Counters.CounterType.Loyalty, 4);
        var theirs = Attacker(game, game.Carol, "Serra Angel");
        var dragon = game.Place(game.Alice, "Shivan Dragon", ZoneType.Hand);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(minion, game.Bob), new(helper, game.Bob)]));
        script.QueueFromHand(dragon);
        script.QueueChoice(options => [options.Single(option => ReferenceEquals(option, walker))]);
        var defender = (object?)null;
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            defender = CombatStatus.Of(game.Alice)!.DefendingPlayerOf((Permanent)dragon);
            return PriorityAction.Pass;
        });
        game.Script(game.Carol).QueueBlockers(new BlockPlan([new(theirs, (Creature)dragon)]));
        var bobLife = game.Bob.LifeTotal;

        await game.RunTurnAsync(game.Alice);

        Assert.Same(game.Carol, defender);
        // Carol's Angel blocked the Dragon, so the planeswalker kept its loyalty.
        Assert.Equal(ZoneType.Graveyard, theirs.Zone);
        Assert.Equal(ZoneType.Battlefield, walker.Zone);
        Assert.Equal(bobLife - 6, game.Bob.LifeTotal);
    }

    // CR 508.3a, 603.4: the total is of the creatures declared, across every defender.
    [Fact]
    public async Task SixPowerSplitAcrossTwoOpponentsTriggers()
    {
        using var game = new TestGame(Seat, Seat, Seat);
        var minion = Attacker(game, game.Alice, Minion);
        var helper = Attacker(game, game.Alice, Dreadmaw);
        var dragon = game.Place(game.Alice, "Shivan Dragon", ZoneType.Hand);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(minion, game.Bob), new(helper, game.Carol)]));
        script.QueueFromHand(dragon);
        script.QueueChoice(options => [options.Single(option => ReferenceEquals(option, game.Carol))]);
        var (bob, carol) = (game.Bob.LifeTotal, game.Carol.LifeTotal);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(bob, game.Bob.LifeTotal);
        Assert.Equal(carol - 6 - 5, game.Carol.LifeTotal);
    }

    // CR 614.12a, 707.9: the Dragon enters as a copy, and what entered attacks with the copied characteristics.
    [Fact]
    public async Task ADragonThatEntersAsACopyAttacksAsTheCopy()
    {
        using var game = new TestGame(Seat, Seat);
        var minion = Attacker(game, game.Alice, Minion);
        var helper = Attacker(game, game.Alice, Dreadmaw);
        var copy = (Permanent)game.Place(game.Alice, "Deceptive Frostkite", ZoneType.Hand);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(minion, game.Bob), new(helper, game.Bob)]));
        script.QueueFromHand(copy);
        script.QueueFromPile(options => options.Single(option => ReferenceEquals(option, helper)));
        var life = game.Bob.LifeTotal;

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(Dreadmaw, copy.GetEffectiveName());
        Assert.True(copy.IsTapped);
        Assert.Equal(life - 12, game.Bob.LifeTotal);
    }

    // CR 508.4, 800.4a: the attacked player left before the trigger resolved. The entrant attacks a player who is still in
    // the game, and is never asked about the one who left.
    [Fact]
    public async Task TheEntrantAttacksARemainingOpponentWhenTheAttackedPlayerHasLeft()
    {
        using var game = new TestGame(Seat, Seat, Seat, dave: Seat);
        var minion = Attacker(game, game.Alice, Minion);
        var helper = Attacker(game, game.Alice, Dreadmaw);
        var dragon = game.Place(game.Alice, "Shivan Dragon", ZoneType.Hand);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(minion, game.Bob), new(helper, game.Bob)]));
        script.QueueFromHand(dragon);
        object[] offered = [];
        script.QueueChoice(options =>
        {
            offered = [.. options];
            return [options.Single(option => ReferenceEquals(option, game.Carol))];
        });
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Bob.LoseLife(game.Bob.LifeTotal);
            return PriorityAction.Pass;
        });
        var life = game.Carol.LifeTotal;

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(new object[] { game.Carol, game.Players[3] }, offered);
        Assert.Equal(life - 5, game.Carol.LifeTotal);
    }

    // CR 508.4c: a cost to attack is paid for declared attackers only.
    [Fact]
    public async Task TheEntrantPaysNoCostToAttack()
    {
        using var game = new TestGame(Seat, Seat, Seat);
        var minion = Attacker(game, game.Alice, Minion);
        var helper = Attacker(game, game.Alice, Dreadmaw);
        game.Place(game.Carol, "Propaganda");
        var dragon = game.Place(game.Alice, "Shivan Dragon", ZoneType.Hand);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(minion, game.Bob), new(helper, game.Bob)]));
        script.QueueFromHand(dragon);
        script.QueueChoice(options => [options.Single(option => ReferenceEquals(option, game.Carol))]);
        var life = game.Carol.LifeTotal;

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(life - 5, game.Carol.LifeTotal);
    }

    // CR 508.3a, 603.4: another attack trigger's pump comes after the declaration, so five power declared stays five.
    [Fact]
    public async Task ABattleCryAfterTheDeclarationDoesNotReachSix()
    {
        using var game = new TestGame(Seat, Seat);
        var minion = Attacker(game, game.Alice, Minion);
        var wardriver = Attacker(game, game.Alice, "Goblin Wardriver");
        var helper = Helper(game, game.Alice, 3);
        var dragon = game.Place(game.Alice, "Shivan Dragon", ZoneType.Hand);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(minion, game.Bob), new(wardriver, game.Bob), new(helper, game.Bob)]));
        script.QueueFromHand(dragon);
        var life = game.Bob.LifeTotal;

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Hand, dragon.Zone);
        Assert.Equal(life - 7, game.Bob.LifeTotal);
    }

    // CR 113.7a, 608.2h: the source leaving, or the team shrinking, after the declaration changes nothing.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task TheSourceOrTheHelperLeavingAfterTheDeclarationStillPutsTheDragon(bool sourceLeaves)
    {
        using var game = new TestGame(Seat, Seat);
        var (dragon, attacking) = await Respond(game, (minion, helper) => game.Leave(sourceLeaves ? minion : helper, ZoneType.Exile));

        Assert.True(attacking);
        Assert.Equal(ZoneType.Battlefield, dragon.Zone);
    }

    // CR 614.6, 614.17: a prohibited entry leaves the card in hand and a redirected one moves it elsewhere; neither attacks.
    [Theory]
    [InlineData(null)]
    [InlineData(ZoneType.Exile)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task AReplacedEntryNeverLeavesAGhostAttacker(ZoneType? instead)
    {
        using var game = new TestGame(Seat, Seat);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card.Name == "Shivan Dragon" && move.ToZone == ZoneType.Battlefield,
            (move, _) => instead is { } zone ? move with { ToZone = zone } : null));
        var life = game.Bob.LifeTotal;

        var (dragon, attacking) = await Respond(game, (_, _) => { });

        Assert.False(attacking);
        Assert.Equal(instead ?? ZoneType.Hand, dragon.Zone);
        Assert.Equal(life - 6, game.Bob.LifeTotal);
    }

    // CR 603.5: the put may be declined, and the card stays in hand.
    [Fact]
    public async Task ADeclinedPutLeavesTheCardInHand()
    {
        using var game = new TestGame(Seat, Seat);
        var (dragon, attacking) = await Respond(game, (_, _) => { }, pick: _ => null);

        Assert.False(attacking);
        Assert.Equal(ZoneType.Hand, dragon.Zone);
    }

    // CR 603.3, 603.4: with nothing to put the trigger still uses the stack, and nobody is asked.
    [Fact]
    public async Task WithNoDragonInHandTheTriggerStillStacks()
    {
        using var game = new TestGame(Seat, Seat);
        var minion = Attacker(game, game.Alice, Minion);
        var helper = Attacker(game, game.Alice, Dreadmaw);
        var log = new DecisionLog();
        log.Attach(game.Game);
        var stacked = 0;
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(minion, game.Bob), new(helper, game.Bob)]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            stacked = game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count();
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(1, stacked);
        Assert.DoesNotContain(log.Entries, entry => entry.Decision is ChooseOne<ICard>);
    }

    // CR 603.2c, 707.2: a token copy of the source has its own trigger, and each puts one card.
    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ATokenCopyOfTheSourcePutsItsOwnDragon()
    {
        using var game = new TestGame(Seat, Seat);
        var minion = Attacker(game, game.Alice, Minion);
        var copy = CopyOf(game, minion);
        var helper = Attacker(game, game.Alice, Dreadmaw);
        var first = game.Place(game.Alice, "Shivan Dragon", ZoneType.Hand);
        var second = game.Place(game.Alice, "Shivan Dragon", ZoneType.Hand);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(minion, game.Bob), new(copy, game.Bob), new(helper, game.Bob)]));
        script.QueueFromHand(options => options[0]);
        script.QueueFromHand(options => options[0]);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.Equal(ZoneType.Battlefield, second.Zone);
    }

    // CR 108.3, 109.5: under another player's control the ability reads that player's hand, and the card stays its owner's.
    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task AStolenSourcePutsFromItsNewControllersHand()
    {
        using var game = new TestGame(Seat, Seat);
        var minion = Attacker(game, game.Bob, Minion);
        game.Services.Effects.Register(ControlEffects.Gain(minion, game.Alice));
        var helper = Attacker(game, game.Alice, Dreadmaw);
        var dragon = game.Place(game.Alice, "Shivan Dragon", ZoneType.Hand);
        var owners = game.Place(game.Bob, "Shivan Dragon", ZoneType.Hand);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(minion, game.Bob), new(helper, game.Bob)]));
        script.QueueFromHand(options => options.Single());

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Battlefield, dragon.Zone);
        Assert.Equal(ZoneType.Hand, owners.Zone);
    }

    // CR 508.4a: with no combat to join, the card still enters tapped, and is not attacking.
    [Fact]
    public async Task WithNoCombatTheCardEntersTappedAndNotAttacking()
    {
        using var game = new TestGame(Seat, Seat);
        var effect = new EffectDef.MayPutFromHand(CostSpellFilter.CreatureOfSubtype(CardSubtype.Dragon))
            { EntersTappedAndAttacking = true };
        var definition = CardDefinition.Creature("Fixture Source", "", 2, 2)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf("this creature"), effect));
        var card = game.Place(game.Alice, "Shivan Dragon", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(card);
        game.Enter(game.Alice, (Card)DefinitionBuild.Build(definition.Build(), game.Alice));

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, card.Zone);
        Assert.True(((Permanent)card).IsTapped);
        Assert.Null(CombatStatus.Of((Permanent)card));
    }

    // CR 707.10, 603.3: a copy of the game taken with the trigger on the stack still puts the card and has it attack.
    [Fact]
    public async Task ACopyOfTheGamePutsTheDragonAttacking()
    {
        using var game = new TestGame(Seat, Seat);
        var minion = Attacker(game, game.Alice, Minion);
        var helper = Attacker(game, game.Alice, Dreadmaw);
        game.Place(game.Alice, "Shivan Dragon", ZoneType.Hand);
        SandboxGame? fork = null;
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(minion, game.Bob), new(helper, game.Bob)]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            fork = SandboxGame.From(game.Game.Players, new GameRandom(1),
                _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.True(fork!.State.IsComplete);
        var you = fork.Game.Players[0];
        using (fork.UncheckedDriver.Open())
            await fork.UncheckedDriver.PriorityRoundAsync();

        var dragon = Assert.Single(you.Zones.Battlefield.GetCards(), card => card.Name == "Shivan Dragon");
        Assert.Contains((Permanent)dragon, CombatStatus.AttackingCreatures(you));
    }

    // The bot answers the card and what it attacks.
    [Fact]
    public async Task TheBotPutsItsCardTappedAndAttacking()
    {
        using var game = new TestGame(Seat, Seat);
        Attacker(game, game.Alice, Captain);
        var soldier = game.Place(game.Alice, "Elite Vanguard", ZoneType.Hand);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, BotSeat.ConfigFor("Default", seed: 1, "heuristic")));
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Single(attacks);
        Assert.Equal(ZoneType.Battlefield, soldier.Zone);
    }

    // CR 400.2, 608.2d, 800.4a: through the facade at four seats, nobody else learns the hand before the card is put, and a
    // chooser who concedes at the prompt puts nothing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OtherSeatsAndSpectatorsLearnNothingOfTheHandAndAConcessionPutsNothing(bool concede)
    {
        var table = LiveTable.Create(
            new DeckCardBehaviour.Seat(Hand: ["Shivan Dragon", "Lightning Bolt"], Battlefield: [Minion, Dreadmaw]),
            new DeckCardBehaviour.Seat(), new DeckCardBehaviour.Seat(), new DeckCardBehaviour.Seat());
        var facade = table.Facade;
        var minion = table.In(table.Alice, ZoneType.Battlefield, Minion);
        var dreadmaw = table.In(table.Alice, ZoneType.Battlefield, Dreadmaw);
        var card = table.In(table.Alice, ZoneType.Hand, "Shivan Dragon");
        var secrets = table.Alice.Zones.Hand.CardsView.Select(c => c.InstanceId.ToString())
            .Concat(["Shivan Dragon", "Lightning Bolt"]).ToArray();
        table.Attack.Add(minion.InstanceId);
        table.Attack.Add(dreadmaw.InstanceId);
        Player[] outsiders = [table.Bob, facade.Seats[2], facade.Seats[3], facade.Game.Spectator!];
        var seen = new List<string>();
        var recording = true;
        void See(string text) { lock (seen) if (recording) seen.Add(text); }
        using var events = facade.SubscribeEnvelopes(envelope =>
        {
            foreach (var viewer in outsiders)
                See(JsonSerializer.Serialize((viewer == facade.Game.Spectator
                    ? envelope.Spectator : envelope.PerPlayer?.GetValueOrDefault(viewer.Id)) ?? envelope.Public));
        });
        var asked = 0;
        Task? concession = null;
        table.ChoiceAnswer = prompt =>
        {
            if (prompt.ChoiceOptions?.Any(option => option.Id == card.InstanceId) != true) return null;
            asked++;
            Assert.Equal(table.Alice.Id, prompt.PlayerId);
            foreach (var viewer in outsiders)
                See(JsonSerializer.Serialize(StateSnapshotter.Snapshot(facade.GameId, 1, facade.CurrentPhase,
                    table.Alice, facade.Seats, facade.Services.Stack, viewer)));
            if (concede) return null;
            recording = false;
            return new ChoiceCommand(prompt.ChoiceView!.Kind, []);
        };
        table.CancelPrompt = prompt =>
        {
            if (!concede || concession is not null || prompt.ChoiceOptions?.Any(option => option.Id == card.InstanceId) != true)
                return false;
            concession = facade.ConcedeAsync(table.Alice.Id);
            return true;
        };

        await table.RunAsync(_ => null, maxTurns: 1);
        if (concession is not null) await concession.WaitAsync(HangGuard.Bound);

        Assert.Empty(table.Problems);
        Assert.Equal(concede, table.Alice.HasLost);
        Assert.NotEqual(ZoneType.Battlefield, card.Zone);
        Assert.NotEmpty(seen);
        foreach (var secret in secrets)
            Assert.DoesNotContain(seen, text => text.Contains(secret, StringComparison.OrdinalIgnoreCase));
        Assert.True(concede || asked == 1);
    }

    // A saved game restored at the hand choice and at the defender choice plays on to the same state (CR 608.2d, 508.4).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASaveAtEitherChoiceReplaysAtFourSeats(bool atDefender)
    {
        static GameFacade Table() => LiveTable.Create(
            new DeckCardBehaviour.Seat(Hand: ["Shivan Dragon"], Battlefield: [Minion, Dreadmaw]),
            new DeckCardBehaviour.Seat(), new DeckCardBehaviour.Seat(), new DeckCardBehaviour.Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        using var live = Table();
        foreach (var seat in live.Seats) live.GetStateFor(seat.Id);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(maxTurns: 1, rng: new GameRandom(ReplaySeed));

        var attackers = live.Alice.Zones.Battlefield.CardsView.OfType<Card>().ToArray();
        var card = live.Alice.Zones.Hand.CardsView.Single(c => c.Name == "Shivan Dragon");
        var offer = await Next(prompts);
        while (offer.ChoiceView?.Kind != "PickOne")
        {
            var command = offer.AttackOptions is { Count: > 0 }
                ? new DeclareAttackersCommand([.. attackers.Select(a => new AttackerDeclarationDto(a.InstanceId, live.Seats[1].Id))])
                : SnapshotReplayTests.NextCommand(live, offer);
            offer = await Answer(live, prompts, offer, command);
        }

        var pick = new ChoiceCommand(offer.ChoiceView.Kind, [card.InstanceId]);
        if (atDefender) offer = await Answer(live, prompts, offer, pick);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        using var replay = await GameFacade.FromSnapshot(saved, Table, facade =>
        {
            foreach (var seat in facade.Seats) facade.GetStateFor(seat.Id);
            facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt));
        }).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;

        Assert.Equal(await Finish(live, prompts, offer), await Finish(replay, replayPrompts, restored));

        async Task<string> Finish(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt)
        {
            if (!atDefender) prompt = await Answer(facade, queue, prompt, pick);
            var third = facade.Seats[2];
            var option = Assert.Single(prompt.ChoiceOptions!, o => o.Id == third.Id);
            await Answer(facade, queue, prompt, new ChoiceCommand(prompt.ChoiceView!.Kind, [option.Id]));
            Assert.Contains(facade.Alice.Zones.Battlefield.CardsView, c => c.InstanceId == card.InstanceId);
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    // CR 903.6, 903.8: a Dragon commander is offered from the hand only, and putting it is not a cast from the command zone.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADragonCommanderIsOfferedOnlyFromTheHandAtFourSeats(bool inHand)
    {
        const string Commander = "Niv-Mizzet, Parun";
        var seat = new TestSeat(Deck: Seat.Deck, Commanders: [Commander]);
        using var game = new TestGame(seat, seat, seat, dave: seat, format: GameFormat.Commander);
        var minion = Attacker(game, game.Alice, Minion);
        var helper = Attacker(game, game.Alice, Dreadmaw);
        var commander = game.CommandersOf(game.Alice)[0];
        if (inHand)
        {
            game.Script(game.Alice).QueueYesNo(false); // it stays in the hand (CR 903.9b)
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(commander, ZoneType.Command, ZoneType.Hand);
        }
        var dragon = game.Place(game.Alice, "Shivan Dragon", ZoneType.Hand);
        var offers = new List<ICard[]>();
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(minion, game.Bob), new(helper, game.Bob)]));
        script.QueueFromHand(options =>
        {
            offers.Add([.. options]);
            return inHand ? commander : dragon;
        });
        script.QueueChoice(options => [options.Single(option => ReferenceEquals(option, game.Carol))]);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(inHand ? [commander.Name, dragon.Name] : [dragon.Name],
            Assert.Single(offers).Select(card => card.Name).Order());
        Assert.Equal(inHand ? ZoneType.Battlefield : ZoneType.Command, commander.Zone);
        Assert.Equal(0, game.Game.Commanders.CastsFromCommandZone(commander.InstanceId, game.Alice.Id));
        // CR 903.10a: a commander put attacking deals commander damage as any other does.
        Assert.Equal(inHand ? 5 : 0, game.Game.Commanders.CombatDamageDealt(commander.InstanceId, game.Carol.Id));
    }

    private static async Task<(Card Dragon, bool Attacking)> Respond(
        TestGame game, Action<Permanent, Permanent> respond, Func<IReadOnlyList<ICard>, ICard?>? pick = null)
    {
        var minion = Attacker(game, game.Alice, Minion);
        var helper = Attacker(game, game.Alice, Dreadmaw);
        var dragon = game.Place(game.Alice, "Shivan Dragon", ZoneType.Hand);
        var attacking = false;
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(minion, game.Bob), new(helper, game.Bob)]));
        script.QueueFromHand(pick ?? (options => options.Single()));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            respond(minion, helper);
            return PriorityAction.Pass;
        });
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            attacking = CombatStatus.AttackingCreatures(game.Alice).Contains(dragon);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        return (dragon, attacking);
    }

    private static Creature Attacker(TestGame game, Player you, string name)
    {
        var card = (Creature)game.Place(you, name);
        card.ClearSummoningSickness();
        return card;
    }

    private static Creature CopyOf(TestGame game, Permanent original)
    {
        using var scope = game.Game.EnterScope();
        var mark = game.Services.Triggers.PendingCount;
        var copy = (Creature)TokenFactory.CreateCopies(original, (Player)original.Controller!, 1, game.Services.Zones).Single();
        game.Services.Triggers.Withdraw(game.Services.Triggers.QueuedSince(mark));
        copy.ClearSummoningSickness();
        return copy;
    }
}
