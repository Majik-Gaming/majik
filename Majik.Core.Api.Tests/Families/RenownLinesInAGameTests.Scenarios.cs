using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class RenownLinesInAGameTests
{
    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 3)]
    public async Task DoubleStrikeCanOnlyTriggerOnTheSecondHitIfTheFirstWasCountered(bool counterFirst, int secondDamage)
    {
        using var game = NewGame();
        var knight = (Permanent)game.Place(game.Alice, Knight);
        game.Services.Effects.Register(AbilityEffects.Grant(knight, "Double strike"));
        var transitions = game.Record<BecameRenownedEvent>();
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        var counter = counterFirst ? game.Place(game.Bob, "Tale's End", ZoneType.Hand) : null;

        game.Script(game.Bob).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var trigger = Firings(game).Should().ContainSingle().Which;
            knight.IsRenowned.Should().BeFalse();
            Counters(knight).Should().Be(0);
            if (counter is null) return PriorityAction.Pass;
            game.AddMana(game.Bob, "1U");
            game.Script(game.Bob).QueueTargets([trigger]);
            return new PriorityAction.CastSpell(counter, []);
        });

        var combat = await KeywordLines.Fight(game, game.Alice, [knight]);

        combat.Damage.Where(hit => hit.Source == knight).Select(hit => (hit.IsFirstStrike, hit.Amount))
            .Should().Equal((true, 3), (false, secondDamage));
        firings.Count(e => e.Ability is TriggeredAbility { KeywordName: Keyword }).Should().Be(counterFirst ? 2 : 1);
        transitions.Should().ContainSingle();
        knight.IsRenowned.Should().BeTrue();
        Counters(knight).Should().Be(1);
    }

    [Theory]
    [InlineData("creature")]
    [InlineData("planeswalker")]
    [InlineData("prevented")]
    [InlineData("noncombat")]
    public async Task RequiresPositiveCombatDamageToAPlayer(string nearMiss)
    {
        using var game = NewGame();
        var knight = (Permanent)game.Place(game.Alice, Knight);
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        var hits = game.Record<CombatDamageDealtEvent>();

        switch (nearMiss)
        {
            case "creature":
                var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
                var combat = await KeywordLines.Fight(game, game.Alice, [knight], (blocker, knight));
                combat.DealtBy(knight, blocker).Should().Be(3);
                break;
            case "planeswalker":
                var walker = game.Place(game.Bob, "Jace Beleren");
                game.Script(game.Alice).QueueAttackers(new CombatPlan([new(knight, walker)]));
                await game.RunTurnAsync(game.Alice);
                hits.Should().ContainSingle(hit => hit.Source == knight && hit.Target == walker && hit.Amount == 3);
                break;
            case "prevented":
                game.Services.Replacements.Register(new PreventAllCombatDamageShield());
                (await KeywordLines.Fight(game, game.Alice, [knight])).Attacked(knight).Should().BeTrue();
                hits.Should().BeEmpty();
                break;
            case "noncombat":
                using (game.Game.EnterScope()) Fx.DealDamageFrom(knight, game.Bob, 3);
                await game.ResolveAsync();
                game.Bob.LifeTotal.Should().Be(17);
                break;
        }

        firings.Select(e => e.Ability).OfType<TriggeredAbility>().Should().NotContain(t => t.KeywordName == Keyword);
        knight.IsRenowned.Should().BeFalse();
        Counters(knight).Should().Be(0);
    }

    [Fact]
    public async Task OnePointOfTrampleDamagePlacesThePrintedTwoCounters()
    {
        using var game = NewGame();
        var rhino = (Permanent)game.Place(game.Alice, "Rhox Maulers");
        var blocker = (Permanent)game.Place(game.Bob, "Hill Giant");
        var combat = await KeywordLines.Fight(game, game.Alice, [rhino], (blocker, rhino));
        combat.DealtBy(rhino, blocker).Should().Be(3);
        combat.DealtBy(rhino, game.Bob).Should().Be(1);
        Counters(rhino).Should().Be(2);
        rhino.IsRenowned.Should().BeTrue();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task TwoInstancesTriggerAndTheControllerChoosesWhichResolvesFirst(int firstValue)
    {
        using var game = NewGame();
        var definition = CardDefinition.Creature("Two Renown instances", "{2}", 3, 3)
            .WithKeyword(Keyword, 1).WithKeyword(Keyword, 2);
        var knight = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        var abilities = knight.Abilities.OfType<TriggeredAbility>().Where(t => t.KeywordName == Keyword).ToArray();
        game.Script(game.Alice).QueueTriggerOrder(abilities.OrderBy(ability => ability.KeywordValue == firstValue).ToArray());
        AtDamage(game, () =>
        {
            Firings(game).Should().HaveCount(2);
            ((TriggeredAbility?)game.Services.Stack.Top)?.KeywordValue.Should().Be(firstValue);
        });
        var placements = game.Record<CounterAddedEvent>();
        var transitions = game.Record<BecameRenownedEvent>();

        await KeywordLines.Fight(game, game.Alice, [knight]);

        Counters(knight).Should().Be(firstValue);
        placements.Should().ContainSingle(e => e.Target == knight && e.Amount == firstValue);
        transitions.Should().ContainSingle();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SeparateCreaturesBecomeRenownedWhenTheyConnectAtTheSameTimeWithTheThirdSeat(bool concede)
    {
        using var game = NewGame(threeSeats: true);
        var knight = (Permanent)game.Place(game.Alice, Knight);
        var rhino = (Permanent)game.Place(game.Alice, "Rhox Maulers");
        var hits = game.Record<CombatDamageDealtEvent>();
        var transitions = game.Record<BecameRenownedEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(knight, game.Carol), new(rhino, game.Carol)]));
        if (concede)
            AtDamage(game, () => { _ = game.Game.ConcedeWhenNextChecked(game.Carol); });

        await game.RunTurnAsync(game.Alice);

        hits.Select(hit => (hit.TargetPlayer, hit.Amount)).Should().BeEquivalentTo([(game.Carol, 3), (game.Carol, 4)]);
        game.Carol.HasLost.Should().Be(concede);
        game.Bob.LifeTotal.Should().Be(20);
        transitions.Select(e => e.Permanent).Should().BeEquivalentTo([knight, rhino]);
        Counters(knight).Should().Be(1);
        Counters(rhino).Should().Be(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LosingAbilitiesStopsAProspectiveTriggerButKeepsAStackedOne(bool stacked)
    {
        using var game = NewGame();
        var knight = (Permanent)game.Place(game.Alice, Knight);
        void RemoveAbilities() => game.Services.Effects.Register(AbilityEffects.LoseAll(knight));
        if (stacked) AtDamage(game, RemoveAbilities);
        else RemoveAbilities();

        (await KeywordLines.Fight(game, game.Alice, [knight])).DealtBy(knight, game.Bob).Should().Be(3);

        knight.IsRenowned.Should().Be(stacked);
        Counters(knight).Should().Be(stacked ? 1 : 0);
    }

    [Fact]
    public async Task ControlChangeKeepsTheStackedControllerAndTheObjectKeepsRenown()
    {
        using var game = NewGame();
        var knight = (Permanent)game.Place(game.Alice, Knight);
        var transitions = game.Record<BecameRenownedEvent>();
        Player? putBy = null;
        game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
            (intent, _) => intent.Target == knight,
            (intent, _) => { putBy = intent.PutBy; return intent; }));
        AtDamage(game, () => knight.ChangeController(game.Bob));

        await KeywordLines.Fight(game, game.Alice, [knight]);

        putBy.Should().BeSameAs(game.Alice);
        transitions.Should().ContainSingle(e => e.Controller == game.Bob);
        knight.IsRenowned.Should().BeTrue();
        knight.ChangeController(game.Alice);
        knight.IsRenowned.Should().BeTrue();
        Counters(knight).Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeavingBeforeResolutionNeverChangesTheNewObject(bool returns)
    {
        using var game = NewGame();
        var knight = (Permanent)game.Place(game.Alice, Knight);
        var transitions = game.Record<BecameRenownedEvent>();
        var original = knight.Ref;
        AtDamage(game, () =>
        {
            game.Leave(knight, returns ? ZoneType.Exile : ZoneType.Graveyard);
            if (returns)
                game.Services.Zones.MoveCard(knight, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        });

        await KeywordLines.Fight(game, game.Alice, [knight]);

        knight.Ref.Should().NotBe(original);
        knight.IsRenowned.Should().BeFalse();
        Counters(knight).Should().Be(0);
        transitions.Should().BeEmpty();
    }

    [Fact]
    public async Task TokenCopyGetsItsOwnRenownAndTheOriginalKeepsItsDesignationWhenItCopies()
    {
        using var game = NewGame();
        var knight = (Permanent)game.Place(game.Alice, Knight);
        await KeywordLines.Fight(game, game.Alice, [knight]);
        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Rite of Replication", "2UU", knight);
        await game.ResolveAsync();

        var copy = game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Should().ContainSingle(card => card.IsToken && card.Name == Knight).Which;
        copy.IsRenowned.Should().BeFalse();
        Counters(copy).Should().Be(0);

        var rock = (Permanent)game.Place(game.Alice, "Sol Ring");
        CopyEffects.RegisterCopy(game.Services.Effects, knight, rock);
        CurrentCharacteristics.HasType(knight, CardType.Creature).Should().BeFalse();
        knight.IsRenowned.Should().BeTrue();

        await KeywordLines.Fight(game, game.Bob, [copy]);
        copy.IsRenowned.Should().BeTrue();
        Counters(copy).Should().Be(1);
    }

    [Theory]
    [InlineData("Solemnity", -1, 0)]
    [InlineData("Doubling Season", -1, 2)]
    [InlineData("Doubling Season", 0, 4)]
    [InlineData("Doubling Season", 1, 3)]
    public async Task CounterReplacementsStillYieldExactlyOneDesignation(string enchantment, int order, int placed)
    {
        using var game = NewGame();
        var knight = (Permanent)game.Place(game.Alice, Knight);
        if (order >= 0)
        {
            game.Place(game.Alice, "Hardened Scales");
            game.Script(game.Alice).QueueReplacementOrder(order);
        }
        game.Place(game.Alice, enchantment);
        var placements = game.Record<CounterAddedEvent>();
        var transitions = game.Record<BecameRenownedEvent>();

        await KeywordLines.Fight(game, game.Alice, [knight]);

        Counters(knight).Should().Be(placed);
        placements.Where(e => e.Target == knight).Select(e => e.Amount)
            .Should().Equal(placed == 0 ? [] : [placed]);
        transitions.Should().ContainSingle();
        knight.IsRenowned.Should().BeTrue();
    }

    private static IEnumerable<TriggeredAbility> Firings(TestGame game) =>
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Where(t => t.KeywordName == Keyword);

    private static void AtDamage(TestGame game, Action onStack) =>
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            onStack();
            return PriorityAction.Pass;
        });
}
