using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.CombatKeywordLinesInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Battle cry and the indestructible and hexproof keyword lists of the combat keyword family.</summary>
[OwnCardRows("each card these keyword lines made playable is played whole at two and at four seats")]
[Trait("NotAGuard", "games of the cards these keyword lines made playable")]
public sealed class BattleCryAndListKeywordInAGameTests
{
    /// <summary>The cards these keyword lines made playable.</summary>
    public static readonly string[] NewlyPlayable =
    [
        "Accorder Paladin", "Avacyn, Angel of Hope", "Bassara Tower Archer", "Blor the Impervious", "Goblin Wardriver",
        "Konda, Lord of Eiganjo", "Krang, Utrom Warlord", "Kuldotha Ringleader", "Loxodon Partisan", "Primaris Chaplain",
        "Signal Pest", "Sylvan Caryatid", "Venomthrope", "Zetalpa, Primal Dawn",
    ];

    public static TheoryData<string, int> CardsAndSeats()
    {
        var data = new TheoryData<string, int>();
        foreach (var name in NewlyPlayable)
        {
            data.Add(name, 2);
            data.Add(name, 4);
        }

        return data;
    }

    // Every printed line of each card, by the games of the family that reads it, on the card itself (CR 113.1, 806).
    [Theory]
    [MemberData(nameof(CardsAndSeats))]
    [ExpectsContainedFault]
    public async Task EveryPrintedLineDoesWhatItSays(string name, int seats)
    {
        CardImplementation.IsPlayable(name, out var reason).Should().BeTrue(reason);
        using var table = TestGame.AtLeastSeats(seats);

        await WholeCards.WholeCards.Play(name);
    }

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, "Accorder Paladin", "Battle cry")]
    public async Task BattleCryPumpsEachOtherAttackerAndNotItsSource()
    {
        using var game = NewGame();
        var paladin = Subject(game, "Accorder Paladin");
        var first = Other(game, game.Alice, "Grizzly Bears");
        var second = Other(game, game.Alice, "Grizzly Bears");

        var fought = await Fight(game, game.Alice, [paladin, first, second]);

        fought.Refused.Should().BeEmpty();
        fought.DealtBy(first, game.Bob).Should().Be(3, "each other attacking creature gets +1/+0 (CR 702.91a)");
        fought.DealtBy(second, game.Bob).Should().Be(3);
        fought.DealtBy(paladin, game.Bob).Should().Be(3, "Accorder Paladin's printed power: it does not pump itself");
    }

    // CR 508.1, 702.91a, 802: the other attackers are every other attacking creature, whoever each attacks.
    [Fact]
    public async Task AtFourSeatsBattleCryPumpsAttackersOfEveryDefendingPlayer()
    {
        using var game = Table(4);
        var paladin = Ready(game, game.Alice, "Accorder Paladin");
        var atBob = Ready(game, game.Alice, "Grizzly Bears");
        var atCarol = Ready(game, game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueAttackers(new CombatPlan(
            [new(paladin, game.Bob), new(atBob, game.Bob), new(atCarol, game.Carol)]));

        await game.RunTurnAsync(game.Alice);

        game.Bob.LifeTotal.Should().Be(14, "3 from the Paladin and 3 from the pumped bears (CR 702.91a)");
        game.Carol.LifeTotal.Should().Be(17, "the creature attacking another player gets it too (CR 508.1)");
        game.Players[3].LifeTotal.Should().Be(20);
    }

    // CR 506.4, 702.91a: a creature no longer attacking as the trigger resolves gets nothing.
    [Fact]
    public async Task ACreatureRemovedFromCombatBeforeResolutionGetsNothing()
    {
        using var game = Table(2);
        var paladin = Ready(game, game.Alice, "Accorder Paladin");
        var bears = Ready(game, game.Alice, "Grizzly Bears");
        var stays = Ready(game, game.Alice, "Grizzly Bears");
        (int Removed, int Stays) power = default;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            bears.RemoveFromCombat();
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            power = (bears.GetEffectivePower(), stays.GetEffectivePower());
            return PriorityAction.Pass;
        });

        await Fight(game, game.Alice, [paladin, bears, stays]);

        power.Should().Be((2, 3));
    }

    // CR 508.3a, 702.91a, 707.2: copies that enter attacking get the bonus and do not trigger their own battle cry.
    [Fact]
    public async Task CreaturesThatEnterAttackingGetTheBonusAndDoNotTrigger()
    {
        using var game = Table(4);
        var paladin = Ready(game, game.Alice, "Accorder Paladin");
        game.Services.Effects.Register(AbilityEffects.Gains(paladin, GrantedAbility.Keyword("Myriad")));
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true); // one offer for each other opponent
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(paladin, game.Bob)]));
        var battleCries = 0;
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility { KeywordName: "Battle cry" }) battleCries++;
        });

        await game.RunTurnAsync(game.Alice);

        battleCries.Should().Be(1, "only the declared attacker triggers (CR 508.3a)");
        game.Bob.LifeTotal.Should().Be(17, "the source is not pumped (CR 702.91a)");
        new[] { game.Carol.LifeTotal, game.Players[3].LifeTotal }.Should().Equal([16, 16],
            "each copy entered attacking before battle cry resolved and gets +1/+0 (CR 702.91a, 702.116a)");
    }

    // CR 702.91b
    [Fact]
    public async Task TwoInstancesTriggerTwice()
    {
        using var game = Table(2);
        var paladin = Ready(game, game.Alice, "Accorder Paladin");
        var bears = Ready(game, game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.Gains(paladin, GrantedAbility.Keyword("Battle cry")));

        var fought = await Fight(game, game.Alice, [paladin, bears]);

        fought.DealtBy(bears, game.Bob).Should().Be(4, "each instance triggers separately (CR 702.91b)");
        fought.DealtBy(paladin, game.Bob).Should().Be(3);
    }

    [Fact]
    public async Task ACreatureThatLostItsAbilitiesHasNoBattleCry()
    {
        using var game = Table(2);
        var paladin = Ready(game, game.Alice, "Accorder Paladin");
        var bears = Ready(game, game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.LoseAll(paladin));

        var fought = await Fight(game, game.Alice, [paladin, bears]);

        fought.DealtBy(bears, game.Bob).Should().Be(2, "it has no battle cry to trigger (CR 613.1f)");
    }

    // CR 800.4a: the attacking player's trigger leaves the game with that player.
    [Fact]
    public async Task TheAttackingPlayerConcedingWithTheTriggerOnTheStackRemovesIt()
    {
        using var game = Table(3);
        var paladin = Ready(game, game.Alice, "Accorder Paladin");
        var bears = Ready(game, game.Alice, "Grizzly Bears");
        var resolved = 0;
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ => resolved++);
        Task? conceded = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, context =>
        {
            context.Stack.Count.Should().Be(1, "the battle cry trigger is on the stack");
            conceded = game.Game.ConcedeWhenNextChecked(game.Alice);
            return PriorityAction.Pass;
        });

        var fought = await Fight(game, game.Alice, [paladin, bears]);

        fought.Refused.Should().BeEmpty();
        conceded!.IsCompletedSuccessfully.Should().BeTrue();
        resolved.Should().Be(0);
        fought.Damage.Should().BeEmpty();
        game.Bob.LifeTotal.Should().Be(20);
    }

    // The pending trigger survives a copy of the game taken with it on the stack.
    [Fact]
    public async Task ASimulationForkWithTheTriggerOnTheStackResolvesIt()
    {
        using var game = Table(2);
        var paladin = Ready(game, game.Alice, "Accorder Paladin");
        var bears = Ready(game, game.Alice, "Grizzly Bears");
        SandboxGame? fork = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            fork = SandboxGame.From(game.Game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                game.Game.Services.Stack, game.Game.Services.TurnState, EmbeddedCardRepository.Shared);
            return PriorityAction.Pass;
        });

        await Fight(game, game.Alice, [paladin, bears]);

        using (fork!.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        var copied = (Creature)fork.State.CardMap[bears.InstanceId];
        copied.GetEffectivePower().Should().Be(3);
    }

    // CR 702.12b, 704.5j: what is not destruction still removes it.
    [Fact]
    public async Task AnIndestructibleListCreatureIsExiledSacrificedReturnedAndLegendRuled()
    {
        const string Dawn = "Zetalpa, Primal Dawn";
        foreach (var (spell, mana, zone) in new[]
        {
            ("Swords to Plowshares", "W", ZoneType.Exile),
            ("Diabolic Edict", "1B", ZoneType.Graveyard),
            ("Boomerang", "UU", ZoneType.Hand),
        })
        {
            using var game = new TestGame();
            game.SetTurn(game.Bob, StepStateType.PreCombatMain, turn: 2);
            var card = (Permanent)game.Place(game.Alice, Dawn);
            var cast = game.Place(game.Bob, spell, ZoneType.Hand);
            game.AddMana(game.Bob, mana);
            (await game.CastAsync(game.Bob, cast, spell == "Diabolic Edict" ? game.Alice : card)).Should().BeTrue(spell);
            await game.ResolveAsync();
            card.Zone.Should().Be(zone, $"{spell} does not destroy (CR 702.12b)");
        }

        using var legend = new TestGame();
        legend.SetTurn(legend.Alice);
        var first = legend.Place(legend.Alice, Dawn);
        var second = legend.Place(legend.Alice, Dawn, ZoneType.Hand);
        legend.AddMana(legend.Alice, "6WW");
        (await legend.CastAsync(legend.Alice, second)).Should().BeTrue();
        await legend.ResolveAsync();
        new[] { first, second }.Count(c => c.Zone == ZoneType.Battlefield).Should().Be(1, "the legend rule applies (CR 704.5j)");
    }

    // A library to draw from, so a turn does not end the game (CR 704.5b).
    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: ["Wastes", "Wastes", "Wastes"]);
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    private static Creature Ready(TestGame game, Player player, string name)
    {
        var card = (Creature)game.Place(player, name);
        card.ClearSummoningSickness();
        return card;
    }
}
