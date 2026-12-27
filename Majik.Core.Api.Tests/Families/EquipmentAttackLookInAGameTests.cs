using Majik.Bot;
using Majik.Bot.Probes;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EquipmentAttackLookInAGameTests
{
    private const string Sword = "The Sword of Kahless";
    private const string Reward = "Goblin Piker";
    private const int Seed = 352461197;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void StrictCommanderAdmissionAcceptsTheSword(int seats)
    {
        var deck = new CommanderGateDeck("Equipment fixture",
            [new("Isamaru, Hound of Konda", 1, IsCommander: true), new(Sword, 1), new("Plains", 98)]);
        Assert.Empty(CommanderAdmission.Problems(deck, EmbeddedCardRepository.Shared, seats));
    }

    // CR 508.3a, 603.3a, 113.7a, 701.20e: the host's attack grants its controller a private
    // look that is independent of both the host and the Equipment after it fires.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheHostAttacksAndItsControllerLooksAfterTheSwordMoves(int seats)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Sword)!;
        var line = PrintedLines.Of(card)[1];
        var family = new StaticGrantFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, line));
        Assert.Equal(line.Text, family.TryRender(reading));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), card));
        var definition = Assert.IsType<GeneratedCard>(DefinitionGenerator.Generate(card).Card).Definition;

        using var game = NewGame(seats);
        var host = Ready(game, game.Alice);
        var other = Ready(game, game.Bob);
        var sword = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "4");
        Assert.True(await game.CastAsync(game.Alice, sword));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, sword.Zone);
        Assert.Equal((2, 2), StaticBonusProof.Stats(host));
        await Equip(game, sword, host);
        Assert.Equal((4, 4), StaticBonusProof.Stats(host));
        host.ChangeController(game.Bob);
        host.ClearSummoningSickness();
        var mine = game.Place(game.Alice, "Ambassador Oak", ZoneType.Library);
        var picked = game.Place(game.Bob, Reward, ZoneType.Library);
        var leftovers = new[] { "Island", "Mountain", "Plains", "Swamp", "Wastes" }
            .Select(name => game.Place(game.Bob, name, ZoneType.Library)).ToArray();
        var reveals = game.Record<CardRevealedEvent>();
        var attacks = game.Record<CreatureAttacksEvent>();
        SandboxGame? fork = null;
        game.Script(game.Bob).QueueLibraryPick(options =>
        {
            Assert.Same(picked, Assert.Single(options));
            Assert.True(SeatCardView.Of(game.Bob, picked).MayKnowFace);
            Assert.All(game.Players.Where(seat => seat != game.Bob),
                seat => Assert.False(SeatCardView.Of(seat, picked).MayKnowFace));
            return picked;
        });
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(host, game.Alice), new(other, game.Alice)]));
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var trigger = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.GetAll()));
            Assert.Same(host, trigger.Source);
            Assert.Same(game.Bob, trigger.Controller);
            sword.AttachTo(other);
            Assert.Equal((2, 2), StaticBonusProof.Stats(host));
            Assert.Equal((4, 4), StaticBonusProof.Stats(other));
            GameRandomRegistry.Set(game.Bob, new GameRandom(Seed));
            fork = SandboxGame.From(game.Players, new GameRandom(Seed), _ =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                script.QueueLibraryPick(_ => null);
                return script;
            }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(game.Bob, 2, 2);

        Assert.Equal(ZoneType.Library, mine.Zone);
        Assert.Empty(reveals);
        Assert.Equal(2, attacks.Count);
        Assert.DoesNotContain(attacks, attack => attack.Attacker == picked);
        Assert.Contains(picked, game.Bob.Zones.Battlefield.CardsView);
        Assert.Single(game.Script(game.Bob).LibraryPicksSeen);
        Assert.Empty(game.Script(game.Alice).LibraryPicksSeen);
        var bottom = leftovers[..^1].ToList();
        new GameRandom(Seed).Shuffle(bottom);
        Assert.Equal<ICard>([leftovers[^1], .. bottom], game.Bob.Zones.Library.CardsView);

        Assert.NotNull(fork);
        Assert.Empty(fork.State.StackCopyIssues);
        var copied = Assert.IsType<TriggeredAbility>(fork.Game.Services.Stack.Top);
        Assert.Same(fork.State.CardMap[host.InstanceId], copied.Source);
        Assert.Same(fork.Game.Players[1], copied.Controller);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(ZoneType.Library, fork.State.CardMap[picked.InstanceId].Zone);
        Assert.Equal(ZoneType.Battlefield, picked.Zone);
    }

    [Theory]
    [InlineData("Whenever this creature blocks", "in a random order.")]
    [InlineData("Whenever this creature attacks", "in any order.")]
    public void TheWholePrintedLineIsRefusedWhenItsQuoteIsUnread(string head, string end)
    {
        const string name = "Fixture Blade";
        var quote = SliceInfo.Sentence(AttackLookForSubtypeCreatureInstructionGame.Example)
            .Replace("in a random order", end, StringComparison.Ordinal);
        var line = $"Equipped creature gets +3/+1 and has \"{head}, {SliceInfo.Lower(quote)}\"";
        var card = new CardEntity
        {
            Name = name, TypeLine = "Artifact — Equipment", Layout = "normal", ManaCost = "{4}",
            OracleText = line + "\nEquip {2}",
        };
        Assert.Null(new StaticGrantFamily().Read(card, line));
        Assert.Contains(DefinitionGenerator.Generate(card).Refusals, refusal => refusal.Contains(line, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyGrantsItsOwnTriggerAndALaterLossCannotStopEitherFiring(int seats)
    {
        using var game = NewGame(seats);
        var host = Ready(game, game.Alice);
        var sword = PlaceSword(game);
        using var scope = game.Game.EnterScope();
        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(host));
        await Equip(game, sword, host);
        Assert.Single(host.Abilities.OfType<TriggeredAbility>());
        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(host));
        Assert.Empty(host.Abilities.OfType<TriggeredAbility>());
        Assert.Equal((4, 4), StaticBonusProof.Stats(host));

        sword.Unattach();
        await Equip(game, sword, host);
        var copiedSword = Assert.Single(TokenFactory.CreateCopies(sword, game.Bob, zones: game.Services.Zones));
        copiedSword.AttachTo(host);
        var copiedHost = Assert.Single(TokenFactory.CreateCopies(host, game.Alice, zones: game.Services.Zones));
        Assert.Equal((2, 2), StaticBonusProof.Stats(copiedHost));
        Assert.Empty(copiedHost.Abilities.OfType<TriggeredAbility>());
        Assert.Equal((6, 6), StaticBonusProof.Stats(host));
        Assert.Equal(2, host.Abilities.OfType<TriggeredAbility>().Count());

        var first = game.Place(game.Alice, Reward, ZoneType.Library);
        var second = game.Place(game.Alice, "Universal Automaton", ZoneType.Library);
        game.Script(game.Alice).QueueLibraryPick(eligible => eligible.Single(card => card == first));
        game.Script(game.Alice).QueueLibraryPick(eligible => eligible.Single(card => card == second));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(host, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var triggers = game.Services.Stack.GetAll().OfType<TriggeredAbility>().ToArray();
            Assert.Equal(2, triggers.Length);
            Assert.All(triggers, trigger =>
            {
                Assert.Same(host, trigger.Source);
                Assert.Same(game.Alice, trigger.Controller);
            });
            game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(host));
            Assert.Empty(host.Abilities.OfType<TriggeredAbility>());
            game.Leave(sword, ZoneType.Graveyard);
            game.Leave(host, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(game.Alice, 2, 2);

        Assert.Contains(first, game.Alice.Zones.Battlefield.CardsView);
        Assert.Contains(second, game.Alice.Zones.Battlefield.CardsView);
    }

    [Fact]
    public async Task ACreaturePutOntoTheBattlefieldAttackingDoesNotFire()
    {
        using var game = NewGame(2);
        var sword = PlaceSword(game);
        var declared = Ready(game, game.Alice);
        var late = (Permanent)game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.Place(game.Alice, Reward, ZoneType.Library);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(declared, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.PushSpell(game.Alice, new Majik.Core.Cards.Instant("Late arrival", "{0}"),
                new Effect("Put the creature onto the battlefield attacking", async context =>
                {
                    await EntersAttacking.PutAsync(context, late,
                        () => game.Services.Zones.MoveCard(late, ZoneType.Hand, ZoneType.Battlefield), defender: game.Bob);
                    sword.AttachTo(late);
                    Assert.True(late.IsAttacking());
                }));
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(game.Alice, 2, 2);

        Assert.Same(late, sword.AttachedTo);
        Assert.Single(late.Abilities.OfType<TriggeredAbility>());
        Assert.Empty(game.Script(game.Alice).LibraryPicksSeen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsEquipAnAttackerAndPickTheStrongerCreature(bool client)
    {
        using var game = NewGame(2);
        var sword = PlaceSword(game);
        var ready = Ready(game, game.Alice);
        var tapped = Ready(game, game.Alice, "Hill Giant");
        tapped.Tap();
        var weaker = game.Place(game.Alice, Reward, ZoneType.Library);
        var stronger = game.Place(game.Alice, "Ambassador Oak", ZoneType.Library);
        game.AddMana(game.Alice, "2");
        IPlayerAgent bot = client ? BotSeat.Create(game.Alice, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context()));
        Assert.Same(sword, action.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();
        Assert.Same(ready, sword.AttachedTo);

        await game.PlayOnAsync(game.Alice, 2, 2);

        Assert.Contains(stronger, game.Alice.Zones.Battlefield.CardsView);
        Assert.Equal(ZoneType.Library, weaker.Zone);
    }

    private static TestGame NewGame(int seats) => new(seed: Seed,
        carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);

    private static Permanent PlaceSword(TestGame game) => game.Place(game.Alice,
        (Permanent)DefinitionBuild.Build(Majik.Core.CardData.Defined.Generated.TheSwordOfKahless.Definition, game.Alice));

    private static Permanent Ready(TestGame game, Player owner, string name = "Grizzly Bears")
    {
        var creature = (Permanent)game.Place(owner, name);
        creature.ClearSummoningSickness();
        return creature;
    }

    private static async Task Equip(TestGame game, Permanent sword, Permanent host)
    {
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(sword.Abilities.OfType<EquipActivatedAbility>()), host));
        await game.ResolveAsync();
        Assert.Same(host, sword.AttachedTo);
    }
}
