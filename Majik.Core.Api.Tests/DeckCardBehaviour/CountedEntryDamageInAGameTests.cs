using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>Production card games for CR 115.4, 603.3d, 603.6a and 608.2h.</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class CountedEntryDamageInAGameTests
{
    private const string Tempest = "Dragon Tempest";
    private const string Scourge = "Scourge of Valkas";
    private const string Egg = "Dragon Egg";
    private const string CountedLine = "Whenever a Dragon you control enters, it deals X damage to any target, "
        + "where X is the number of Dragons you control.";

    [Theory]
    [InlineData("Station\n8+ | Flying", false)]
    [InlineData("STATION 3", false)]
    [InlineData("Station\n8+ | Flying", true)]
    [InlineData("STATION 3", true)]
    public async Task TheOracleBinderRespectsTheStationBoundaryAtZeroCharge(string station, bool aboveStation)
    {
        const string name = "Skyward";
        var row = new CardEntity
        {
            Name = name, TypeLine = "Legendary Artifact — Spacecraft", Layout = "normal",
            OracleText = aboveStation ? $"{CountedLine}\n{station}" : $"{station}\n{CountedLine}",
        };
        using var game = new TestGame(carol: new());
        var source = (Permanent)DefinitionBuild.Build(
            CardDefinition.Artifact(name, "{2}").WithSubtypes(CardSubtype.Spacecraft).Build(), game.Alice);
        var bound = OracleTriggeredAbilityBinder.Bind(source, row, game.Alice, game.Players, game.Services.EventBus).ToArray();
        foreach (var ability in bound) source.AddAbility(ability);
        game.Place(game.Alice, source);
        source.Counters.Count(CounterType.Charge).Should().Be(0);
        var damage = game.Record<DamageDealtEvent>();

        var dragon = (Permanent)game.Enter(game.Alice, Egg);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        await game.ResolveAsync();

        var expected = aboveStation ? 1 : 0;
        damage.Count.Should().Be(expected);
        damage.Count(hit => hit.SourceCard == dragon && hit.Amount == 1 && hit.TargetPlayer == game.Carol).Should().Be(expected);
        bound.Length.Should().Be(expected);
        game.Carol.LifeTotal.Should().Be(20 - expected);
        source.Counters.Count(CounterType.Charge).Should().Be(0);
    }

    [Theory]
    [InlineData("\"", "\"", 0)]
    [InlineData("“", "”", 0)]
    [InlineData("\"", "\"", 1)]
    [InlineData("“", "”", 2)]
    public async Task TheOracleBinderReadsOnlyAnOccurrenceOutsideAQuotedGrant(string open, string close, int placement)
    {
        var quoted = $"Equipped creature has {open}\n{CountedLine}\n{close}";
        var text = placement switch
        {
            1 => $"{CountedLine}\n{quoted}",
            2 => $"{quoted}\n{CountedLine}",
            _ => quoted,
        };
        const string name = "Fixture Equipment";
        var row = new CardEntity { Name = name, TypeLine = "Artifact — Equipment", Layout = "normal", OracleText = text };
        using var game = new TestGame(carol: new());
        var source = (Permanent)DefinitionBuild.Build(
            CardDefinition.Artifact(name, "{2}").WithSubtypes(CardSubtype.Equipment).Build(), game.Alice);
        var bound = OracleTriggeredAbilityBinder.Bind(source, row, game.Alice, game.Players, game.Services.EventBus).ToArray();
        foreach (var ability in bound) source.AddAbility(ability);
        game.Place(game.Alice, source);
        var damage = game.Record<DamageDealtEvent>();

        var dragon = game.Enter(game.Alice, Egg);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        await game.ResolveAsync();

        var expected = placement == 0 ? 0 : 1;
        bound.Should().HaveCount(expected);
        damage.Should().HaveCount(expected);
        damage.Should().OnlyContain(hit => hit.SourceCard == dragon && hit.Amount == 1 && hit.TargetPlayer == game.Carol);
        game.Carol.LifeTotal.Should().Be(20 - expected);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DragonTempestCastsInAPlayersGame_AndItsTwoTriggersActIndependently(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, playersGame: true);
        var tempest = game.Place(game.Alice, Tempest, ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{R}");
        (await game.CastAsync(game.Alice, tempest)).Should().BeTrue();
        await game.ResolveAsync();
        tempest.Zone.Should().Be(ZoneType.Battlefield);

        var damage = game.Record<DamageDealtEvent>();
        var opposing = (Permanent)game.Enter(game.Bob, "Dragon Whelp");
        var flyer = (Permanent)game.Enter(game.Alice, "Wind Drake");
        var egg = (Permanent)game.Enter(game.Alice, Egg);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        await game.ResolveAsync();

        opposing.HasEffectiveKeyword("Haste").Should().BeFalse();
        flyer.HasEffectiveKeyword("Haste").Should().BeTrue();
        egg.HasEffectiveKeyword("Haste").Should().BeFalse();
        damage.Should().ContainSingle(e => e.SourceCard == egg && e.Amount == 1 && e.TargetPlayer == game.Bob);
        game.Bob.LifeTotal.Should().Be(19);

        var dragon = (Permanent)game.Enter(game.Alice, "Dragon Whelp");
        var lastSeat = game.Players[^1];
        game.Script(game.Alice).QueueTargets([lastSeat]);
        await game.ResolveAsync();

        dragon.HasEffectiveKeyword("Haste").Should().BeTrue();
        damage.Should().HaveCount(2);
        damage.Should().ContainSingle(e => e.SourceCard == dragon && e.Amount == 2 && e.TargetPlayer == lastSeat);
    }

    [Fact]
    [Validates(Scourge, 2)]
    public async Task ScourgeTriggersForItselfAndAnotherControlledDragon()
    {
        using var game = new TestGame(carol: new());
        var damage = game.Record<DamageDealtEvent>();
        var scourge = game.Enter(game.Alice, Scourge);
        game.Enter(game.Bob, Egg);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        await game.ResolveAsync();

        var egg = game.Enter(game.Alice, Egg);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        await game.ResolveAsync();

        damage.Select(hit => (hit.ExplicitSource!.Object, hit.Amount, hit.TargetPlayer))
            .Should().Equal((scourge.Ref, 1, game.Bob), (egg.Ref, 2, game.Carol));
        game.Players.Select(player => player.LifeTotal).Should().Equal(20, 19, 18);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Scourge, 1)]
    [Validates(Scourge, 3)]
    public async Task ScourgeFliesAndPaysForEachPumpWithoutChangingTheDragonCount(int seats)
    {
        using var game = new TestGame(bob: new(Deck: ["Island"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        game.SetTurn(game.Alice, turn: 2);
        var ground = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var flyer = (Permanent)game.Place(game.Bob, "Wind Drake");
        var scourge = (Permanent)game.Place(game.Alice, Scourge, ZoneType.Hand);
        var hits = game.Record<DamageDealtEvent>();
        game.AddMana(game.Alice, "{2}{R}{R}{R}");
        game.Script(game.Alice).QueueTargets([game.Bob]);
        (await game.CastAsync(game.Alice, scourge)).Should().BeTrue();
        await game.ResolveAsync();

        var effects = game.Services.Effects;
        BlockLegality.CanBlock(ground, scourge, effects).Should().BeFalse();
        BlockLegality.CanBlock(flyer, scourge, effects).Should().BeTrue();

        var pump = scourge.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Which;
        game.AddMana(game.Alice, "{R}{R}");
        (await game.ActivateAsync(game.Alice, pump)).Should().BeTrue();
        (await game.ActivateAsync(game.Alice, pump)).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();
        (scourge.GetEffectivePower(), scourge.GetEffectiveToughness()).Should().Be((6, 4));

        var egg = game.Enter(game.Alice, Egg);
        game.Script(game.Alice).QueueTargets([game.Players[^1]]);
        await game.ResolveAsync();
        hits.Select(hit => (hit.ExplicitSource!.Object, hit.Amount, hit.TargetPlayer))
            .Should().Equal((scourge.Ref, 1, game.Bob), (egg.Ref, 2, game.Players[^1]));

        await game.RunTurnAsync(game.Bob);
        (scourge.GetEffectivePower(), scourge.GetEffectiveToughness()).Should().Be((4, 4));
    }

    [Fact]
    public async Task SimultaneousDragonTokensEachDealDamage_UsingTheFiringControllerAndTheCurrentCount()
    {
        using var game = new TestGame(carol: new());
        var tempest = (Permanent)game.Place(game.Alice, Tempest);
        game.Place(game.Alice, "Universal Automaton");
        var original = (Permanent)game.Place(game.Bob, Egg);
        IReadOnlyList<Permanent> copies;
        using (game.Game.EnterScope())
            copies = TokenFactory.CreateCopies(original, game.Alice, 2, game.Services.Zones);

        var firings = game.Services.Triggers.QueuedSince(0).OfType<TriggeredAbility>().ToArray();
        firings.Select(firing => firing.TriggeringObject!.Object).Should().Equal(copies.Select(copy => copy.Ref));
        game.Script(game.Alice).QueueTriggerOrder(firings.Reverse().ToArray());
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        game.Services.Effects.Register(ControlEffects.Gain(tempest, game.Bob));
        game.Services.Effects.Register(ControlEffects.Gain(copies[1], game.Carol));
        game.Services.Effects.Register(AbilityEffects.Grant(copies[1], "Lifelink"));
        game.Services.Replacements.Register(new DamageDoubleReplacement(intent => intent.SourceController == game.Carol));
        var damage = game.Record<DamageDealtEvent>();
        var announced = new List<(ObjectRef Dealer, Player? Controller, Player Target)>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility { TriggeringObject: { } entry } firing)
                announced.Add((entry.Object, firing.ControllerWhenTriggered, (Player)firing.ChosenTargets.Single().Single()));
        });

        await game.ResolveAsync();

        announced.Select(firing => firing.Controller).Should().Equal(game.Alice, game.Alice);
        announced.Select(firing => firing.Dealer).Should().Equal(copies[1].Ref, copies[0].Ref);
        announced.Select(firing => firing.Target).Should().Equal(game.Bob, game.Carol);
        damage.Select(hit => (hit.ExplicitSource!.Object, hit.Amount, hit.TargetPlayer))
            .Should().Equal((copies[0].Ref, 2, game.Carol), (copies[1].Ref, 4, game.Bob));
        game.Players.Select(player => player.LifeTotal).Should().Equal(20, 16, 22);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADepartedDragonDealsTheRemainingCount_EvenIfItsCardReturnsUnderAnotherPlayer(bool returns)
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, Tempest);
        var remaining = game.Place(game.Alice, "Universal Automaton");
        var dealer = (Permanent)game.Enter(game.Alice, Egg);
        var oldObject = dealer.Ref;
        game.Services.Effects.Register(AbilityEffects.Grant(dealer, "Lifelink"));
        game.Script(game.Alice).QueueTargets([game.Carol]);
        var damage = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Leave(dealer, ZoneType.Exile);
            if (returns) game.Services.Zones.MoveCard(dealer, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
            else game.Leave(remaining, ZoneType.Exile);
            return PriorityAction.Pass;
        });

        await game.ResolveAsync();

        dealer.Ref.Should().NotBe(oldObject);
        if (returns)
        {
            var hit = damage.Should().ContainSingle().Subject;
            hit.ExplicitSource!.Object.Should().Be(oldObject);
            hit.Amount.Should().Be(1);
            game.Players.Select(player => player.LifeTotal).Should().Equal(21, 20, 19);
        }
        else
        {
            damage.Should().BeEmpty("X is zero when the ability resolves");
            game.Players.Select(player => player.LifeTotal).Should().Equal(20, 20, 20);
        }
    }

    [Theory]
    [InlineData("stays", false, true)]
    [InlineData("transfers", false, true)]
    [InlineData("leaves", false, false)]
    [InlineData("blinks", false, false)]
    [InlineData("stays", true, false)]
    public async Task TheBearerPaysWard_AndDamageChecksTheChosenObjectAndTheDealersColor(
        string targetChange, bool dealerGainsProtectedColor, bool hit)
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, Tempest);
        var target = (Permanent)game.Place(game.Carol, "Tolarian Terror");
        target.AddAbility(new ProtectionAbility("blue"));
        var originalTarget = target.Ref;
        var dealer = (Permanent)game.Enter(game.Alice, Egg);
        game.AddMana(game.Alice, "{2}");
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueueYesNo(true);
        var damage = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            if (dealerGainsProtectedColor) game.Services.Effects.Register(ColorEffects.BecomesColors(dealer, [ManaColor.Blue]));
            if (targetChange == "transfers") game.Services.Effects.Register(ControlEffects.Gain(target, game.Bob));
            if (targetChange is "leaves" or "blinks") game.Leave(target, ZoneType.Exile);
            if (targetChange == "blinks") game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield, game.Carol);
            return PriorityAction.Pass;
        });

        await game.ResolveAsync();

        if (hit)
        {
            damage.Should().ContainSingle(e => e.TargetCard == target && e.SourceCard == dealer && e.Amount == 1);
            target.Ref.Should().Be(originalTarget);
            game.Alice.ManaPool.Total.Should().Be(0);
        }
        else
        {
            damage.Should().BeEmpty();
        }
    }
}
