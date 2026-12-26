using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttackedRecipientInAGameTests
{
    private const string Name = "Scorch Spitter";
    private const string Head = "Whenever this creature attacks";
    private const string Damage = "it deals 1 damage to the player or planeswalker it's attacking";

    [Theory]
    [InlineData(2, "walker")]
    [InlineData(4, "walker")]
    [InlineData(2, "player")]
    [InlineData(4, "player")]
    [InlineData(2, "battle")]
    [InlineData(4, "battle")]
    public async Task ThePrintedAbilityDamagesOnlyTheAttackedPlayerOrPlaneswalker(int seats, string kind)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, Name);
        var foe = game.Players[^1];
        var defender = kind switch
        {
            "walker" => (object)game.Place(foe, "Karn, the Great Creator"),
            "battle" => await Battle(game, foe),
            _ => foe,
        };
        var hits = game.Record<DamageDealtEvent>();
        var vitality = Vitality(defender);

        await Attack(game, source, defender);

        if (kind == "battle")
            Assert.DoesNotContain(hits, hit => hit.DamageType == DamageType.Ability);
        else
            Hit(hits, source, defender);
        Assert.Equal(vitality - (kind == "battle" ? 1 : 2), Vitality(defender));
        Assert.All(game.Players.Where(seat => seat != defender), seat => Assert.Equal(20, seat.LifeTotal));
        Assert.Empty(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Null(CardImplementation.RefusalOf(source));
        Assert.Null(CardImplementation.RefusalOf(Name));
    }

    [Theory]
    [InlineData("When this creature enters", Damage)]
    [InlineData("Whenever this creature becomes blocked", Damage)]
    [InlineData("Whenever a creature you control attacks", "this creature deals 1 damage to the player or planeswalker it's attacking")]
    [InlineData(Head, Damage + " this turn")]
    [InlineData(Head, "it deals 1 damage to any target and deals 1 damage to the player or planeswalker it's attacking")]
    [InlineData(Head, "it deals 1 damage to the player, planeswalker, or battle it's attacking")]
    [InlineData(Head, "it deals 1 damage to the player or planeswalker it attacked")]
    [InlineData(Head, "it deals X damage to the player or planeswalker it's attacking")]
    [InlineData(Head, "you may have it deal 1 damage to the player or planeswalker it's attacking")]
    public void WordingsWithoutAGameAreRefused(string head, string words)
    {
        if (TriggerProductGame.TryFrame(head, words) is { } frame)
            Assert.Null(TriggeredLineFamily.ProofOf(frame));
    }

    [Theory]
    [InlineData("removed")]
    [InlineData("removed, then left")]
    [InlineData("stolen")]
    [InlineData("stops being a creature")]
    [InlineData("left")]
    [InlineData("blinked")]
    [InlineData("prevented")]
    public async Task TheSourceUsesCurrentCombatWhilePresentAndLastKnownInformationAfterLeaving(string response)
    {
        using var game = Table(4);
        var source = (Permanent)game.Place(game.Alice, Name);
        var hits = game.Record<DamageDealtEvent>();
        var collar = (Permanent)game.Place(game.Alice, "Basilisk Collar");
        collar.AttachTo(source);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            switch (response)
            {
                case "removed": source.RemoveFromCombat(); break;
                case "removed, then left":
                    source.RemoveFromCombat();
                    game.Leave(source, ZoneType.Graveyard);
                    break;
                case "stolen": source.ChangeController(game.Carol); break;
                case "stops being a creature":
                    game.Services.Effects.Register(TypeEffects.AddType(source, CardType.Artifact));
                    game.Services.Effects.Register(TypeEffects.NotACreature(source));
                    break;
                case "left": game.Leave(source, ZoneType.Graveyard); break;
                case "blinked":
                    game.Leave(source, ZoneType.Exile);
                    game.MoveOntoBattlefield(game.Alice, source);
                    break;
            }
            return PriorityAction.Pass;
        });
        if (response == "prevented")
            game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
                (intent, _) => intent.Source == source, (_, _) => null, tag: "prevent this creature's damage"));

        await Attack(game, source, game.Bob);

        if (response is "left" or "blinked")
        {
            Hit(hits, source, game.Bob);
            Assert.Equal(21, game.Alice.LifeTotal);
        }
        else
        {
            Assert.Empty(hits);
            Assert.Equal(20, game.Alice.LifeTotal);
        }
    }

    [Theory]
    [InlineData("leaves")]
    [InlineData("changes control")]
    [InlineData("leaves combat")]
    [InlineData("stops being a planeswalker")]
    [InlineData("removed and returned")]
    public async Task APlaneswalkerRemovedFromCombatTakesNoDamage(string response)
    {
        using var game = Table(4);
        var source = (Permanent)game.Place(game.Alice, Name);
        var walker = (Permanent)game.Place(game.Bob, "Karn, the Great Creator");
        var hits = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            switch (response)
            {
                case "leaves": game.Leave(walker, ZoneType.Exile); break;
                case "changes control": walker.ChangeController(game.Carol); break;
                case "leaves combat": walker.RemoveFromCombat(); break;
                case "stops being a planeswalker":
                    game.Services.Effects.Register(new DefinedEffect(
                        new ContinuousEffectDef(Selector.Source,
                            [new LayerPart.Type(TypeChange.Remove(types: [CardType.Planeswalker]))], DurationDef.UntilEndOfTurn),
                        Layer.Type, walker, fromItself: true, whileOnBattlefield: true));
                    break;
                case "removed and returned":
                    game.Leave(walker, ZoneType.Exile);
                    game.MoveOntoBattlefield(game.Bob, walker);
                    break;
            }
            return PriorityAction.Pass;
        });

        await Attack(game, source, walker);

        Assert.Empty(hits);
    }

    // CR 506.4e: a planeswalker that is also a battle is still the planeswalker the creature is attacking.
    [Theory]
    [InlineData("Karn, the Great Creator", CardType.Battle)]
    [InlineData("Invasion of Gobakhan // Lightshield Array", CardType.Planeswalker)]
    public async Task AnAttackedPermanentThatIsBothAPlaneswalkerAndABattleTakesTheDamage(string name, CardType gained)
    {
        using var game = Table(4);
        var source = (Permanent)game.Place(game.Alice, Name);
        var defender = gained == CardType.Battle
            ? (Permanent)game.Place(game.Bob, name)
            : await Battle(game, game.Bob);
        var hits = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            defender.Counters.Add(gained == CardType.Battle ? CounterType.Defense : CounterType.Loyalty, 3);
            game.Services.Effects.Register(TypeEffects.AddType(defender, gained));
            return PriorityAction.Pass;
        });

        await Attack(game, source, defender);

        Hit(hits, source, defender);
    }

    [Fact]
    public async Task APlayerWhoConcedesBeforeResolutionTakesNoDamage()
    {
        using var game = Table(4);
        var source = (Permanent)game.Place(game.Alice, Name);
        var hits = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Game.ConcedeWhenNextChecked(game.Bob);
            return PriorityAction.Pass;
        });

        await Attack(game, source, game.Bob);

        Assert.True(game.Bob.HasLost);
        Assert.Empty(hits);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheTriggerAndAForkOfAForkFollowAReselection(bool attackerLeaves)
    {
        using var game = Table(4);
        var source = (Permanent)game.Place(game.Alice, Name);
        var redirect = game.Place(game.Carol, "Misleading Signpost", ZoneType.Hand);
        var defender = game.Players[^1];
        var changes = game.Record<AttackTargetChangedEvent>();
        var hits = game.Record<DamageDealtEvent>();
        game.Script(game.Carol).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(game.Carol, "2U");
            game.Script(game.Carol).QueueTargets([source]);
            game.Script(game.Carol).QueueChoice(_ => [defender]);
            return new PriorityAction.CastSpell(redirect, []);
        });
        Majik.Core.Simulation.SandboxGame? fork = null;
        for (var i = 0; i < 6; i++)
        {
            game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                if (changes.Count == 1 && fork is null)
                {
                    if (attackerLeaves) game.Leave(source, ZoneType.Graveyard);
                    fork = PutCountersCostInAGameTests.Fork(PutCountersCostInAGameTests.Fork(game.Game).Game);
                }
                return PriorityAction.Pass;
            });
        }

        await Attack(game, source, game.Bob);

        Hit(hits, source, defender);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.NotNull(fork);
        Assert.True(fork.State.IsComplete);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(19, fork.Game.Players[^1].LifeTotal);
        Assert.Equal(20, fork.Game.Players[1].LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AForkKeepsTheExactDefendingPlaneswalkerWhileTheTriggerWaits(bool stacked)
    {
        using var game = Table(4);
        var source = (Permanent)game.Place(game.Alice, Name);
        var walker = (Planeswalker)game.Place(game.Carol, "Karn, the Great Creator");
        source.ClearSummoningSickness();
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Alice, (source, walker));
        if (stacked) await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);

        var fork = PutCountersCostInAGameTests.Fork(game.Game);
        Assert.True(fork.State.IsComplete);
        var copied = (Planeswalker)fork.State.CardMap[walker.InstanceId];
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        Assert.Equal(4, copied.Loyalty);
        Assert.Equal(5, walker.Loyalty);
    }

    [Fact]
    public void BattlesphereStillRequiresTheTapAndBindingSlices() =>
        Assert.NotNull(CardImplementation.RefusalOf("Myr Battlesphere"));

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task AStolenAttackerAndItsCopyHitTheirOwnDefenders(int seats)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, Name);
        source.ChangeController(game.Bob);
        Permanent copy;
        using (game.Game.EnterScope())
            copy = (Permanent)TokenFactory.CreateCopies(source, game.Bob, 1, game.Services.Zones).Single();
        source.ClearSummoningSickness();
        copy.ClearSummoningSickness();
        game.SetTurn(game.Bob, StepStateType.DeclareAttackers);
        var otherDefender = game.Players[^1];
        var hits = game.Record<DamageDealtEvent>();

        await DefendingPlayerDamageInAGameTests.Attack(game, game.Bob, (source, game.Alice), (copy, otherDefender));

        Assert.Equal(2, hits.Count);
        Hit(hits.Where(hit => hit.SourceCard == source), source, game.Alice);
        Hit(hits.Where(hit => hit.SourceCard == copy), copy, otherDefender);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AClientBotAttacksAndTheTriggerResolvesWithoutAChoice(int seats)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, Name);
        var hits = game.Record<DamageDealtEvent>();
        var attacks = game.Record<CreatureAttacksEvent>();
        game.SetAgent(game.Alice, new Majik.Bot.BotPlayerAgent(game.Alice,
            new Majik.Bot.BotConfig("Burn", Strategy: "heuristic", RandomSeed: 7)));
        source.ClearSummoningSickness();
        game.SetTurn(game.Alice, turn: 5);

        await game.PlayOnAsync(game.Alice, 5, 5);

        var attack = Assert.Single(attacks, attack => attack.Attacker == source);
        Hit(hits, source, attack.DefendingPlayerOrPlaneswalker);
    }
    [Fact]
    public async Task AClientGameSavesAndReplaysTheSamePlaneswalkerDamage()
    {
        const int seed = 508;
        static LiveTable Position()
        {
            var made = LiveTable.Create(new Seat(Battlefield: [Name]),
                new Seat(Battlefield: ["Karn, the Great Creator"]));
            made.KeepOpeningHands = true;
            ((Permanent)made.In(made.Alice, ZoneType.Battlefield, Name)).ClearSummoningSickness();
            return made;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var facade = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Name);
        var walker = (Planeswalker)table.In(table.Bob, ZoneType.Battlefield, "Karn, the Great Creator");
        table.AttackAnswer = prompt => prompt.PlayerId == table.Alice.Id
            ? new DeclareAttackersCommand([new(source.InstanceId, walker.InstanceId)]) : null;
        GameSnapshot? checkpoint = null;
        string? fingerprint = null;
        table.Observe = _ =>
        {
            if (checkpoint is not null || walker.Loyalty != 4 || facade.CurrentPhase != StepStateType.DeclareAttackers) return;
            checkpoint = facade.SaveSnapshot();
            fingerprint = Fingerprint(facade);
        };

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.NotNull(checkpoint);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(checkpoint))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var hits = new List<DamageDealtEvent>();
        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade,
            onFacadeCreated: game => game.EventBus.Subscribe<DamageDealtEvent>(hits.Add)).WaitAsync(HangGuard.Bound);
        Assert.Equal(fingerprint, Fingerprint(replay));
        var hit = Assert.Single(hits);
        Assert.Equal(source.InstanceId, hit.SourceInstanceId);
        Assert.Equal(walker.InstanceId, hit.TargetInstanceId);
        Assert.Equal(1, hit.Amount);

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Services.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static TestGame Table(int seats) => seats switch
    {
        2 => new TestGame(),
        3 => new TestGame(carol: new()),
        _ => new TestGame(carol: new(), dave: new()),
    };

    private static async Task<Permanent> Battle(TestGame game, Player protector)
    {
        game.Script(game.Alice).QueueChoice(_ => [protector]);
        var battle = (Permanent)await game.EnterAsync(game.Alice, "Invasion of Gobakhan // Lightshield Array");
        Assert.Equal(protector.Id, battle.BattleProtectorId);
        await game.ResolveAsync();
        return battle;
    }

    private static Task Attack(TestGame game, Permanent source, object defender)
    {
        var you = source.Controller!;
        game.SetTurn(you, turn: 5);
        source.ClearSummoningSickness();
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, defender)]));
        return game.PlayOnAsync(you, 5, 5);
    }

    private static int Vitality(object defender) => defender switch
    {
        Player player => player.LifeTotal,
        Planeswalker walker => walker.Loyalty,
        Permanent battle => battle.Counters.Count(CounterType.Defense),
        _ => throw new ArgumentException("Unexpected defender.", nameof(defender)),
    };

    private static void Hit(IEnumerable<DamageDealtEvent> hits, Permanent source, object defender)
    {
        var hit = Assert.Single(hits, hit => hit.DamageType == DamageType.Ability);
        Assert.Same(source, hit.SourceCard);
        Assert.Same(defender, (object?)hit.TargetCard ?? hit.TargetPlayer);
        Assert.Equal(1, hit.Amount);
    }
}
