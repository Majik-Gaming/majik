using FluentAssertions;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class CounterAbilityInAGameTests
{
    internal const string Epiphany = "Sublime Epiphany";
    internal const string AbilityCounter = "Stifle";
    internal const int CounterSpellMode = 0, CounterAbilityMode = 1, DrawMode = 4;

    [Fact]
    public void AGeneratedSpellUsesItsOwnDefinitionAfterAnUnboundCardWasInspected()
    {
        using var game = Table(2);
        const string name = "Spell support fixture";
        SpellSupport.HasADefinitionInAGame(new Instant(name, "{U}")).Should().BeFalse();
        var definition = CardDefinition.Instant(name, "{U}")
            .WithSpell(new SpellDef(default, new EffectDef.Draw(QuantityDef.Of(1)))).Build();
        var defined = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);

        SpellSupport.HasADefinitionInAGame(defined).Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task StifleCountersAnEntersAbilityAfterItsSourceLeaves(int seats)
    {
        using var game = Table(seats);
        var foe = game.Players[^1];
        game.SetTurn(foe);
        var source = game.Place(foe, "Elvish Visionary", ZoneType.Hand);
        await CannotBeCounteredGames.Cast(game, foe, source, "1G");
        await ResolveTop(game);
        await CounterAbilityGame.PutPending(game, foe);
        var trigger = game.Services.Stack.TargetableOnStack().Should().ContainSingle().Subject;
        StackEntry.Unwrap(trigger).Should().BeAssignableTo<ITriggeredAbility>();

        await ScenarioKit.Cast(game, game.Alice, "Shock", "R", source);
        await ResolveTop(game);
        game.CheckStateBasedActions();
        source.Zone.Should().Be(ZoneType.Graveyard);
        var hand = foe.Zones.Hand.Count;
        var stifle = await ScenarioKit.Cast(game, game.Alice, AbilityCounter, "U", trigger);
        await game.ResolveAsync();

        foe.Zones.Hand.Count.Should().Be(hand);
        source.Zone.Should().Be(ZoneType.Graveyard);
        stifle.Zone.Should().Be(ZoneType.Graveyard);
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    [Theory]
    [InlineData("Bind", "1G", 2)]
    [InlineData("Squelch", "1U", 4)]
    public async Task ACounterForAnActivationNamesOneOccurrenceAndDrawsOnlyOnResolution(string name, string mana, int seats)
    {
        using var game = Table(seats);
        var foe = game.Players[^1];
        var (_, triggered) = await CounterAbilityGame.Draw(game, foe);
        var land = game.Place(foe, "Forest");
        var manaAbility = land.Abilities.OfType<IManaAbility>().Should().ContainSingle().Subject;
        (await game.ActAsync(foe, new PriorityAction.ActivateManaAbility(land, manaAbility))).Should().BeTrue();
        game.Services.Stack.TargetableOnStack().Should().Equal(triggered);

        var counter = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        (await game.CastAsync(game.Alice, counter)).Should().BeFalse("neither the trigger nor the mana ability qualifies");

        var dragon = (Permanent)game.Place(foe, CounterAbilityGame.PumpSource);
        var first = await CounterAbilityGame.Pump(game, foe, dragon);
        var second = await CounterAbilityGame.Pump(game, foe, dragon);
        (await game.CastAsync(game.Alice, counter, first)).Should().BeTrue();
        game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates.Should().Equal(first, second);
        var hand = game.Alice.Zones.Hand.Count;
        await ResolveTop(game);

        game.Services.Stack.TargetableOnStack().Should().Equal(triggered, second);
        game.Alice.Zones.Hand.Count.Should().Be(hand + 1);
        await game.ResolveAsync();
        dragon.GetEffectivePower().Should().Be(6);
        dragon.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task AStaleActivationDoesNotCounterANewActivationOrDrawACard()
    {
        using var game = Table(3);
        var dragon = (Permanent)game.Place(game.Bob, CounterAbilityGame.PumpSource);
        var first = await CounterAbilityGame.Pump(game, game.Bob, dragon);
        var bind = await ScenarioKit.Cast(game, game.Alice, "Bind", "1G", first);
        await ScenarioKit.Cast(game, game.Players[^1], AbilityCounter, "U", first);
        await ResolveTop(game);
        var second = await CounterAbilityGame.Pump(game, game.Bob, dragon);
        var hand = game.Alice.Zones.Hand.Count;
        await game.ResolveAsync();

        first.Id.Should().NotBe(second.Id);
        bind.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Hand.Count.Should().Be(hand);
        dragon.GetEffectivePower().Should().Be(6);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AfterBlinkTheNewTriggerSurvivesCounteringTheOldOne(int seats)
    {
        using var game = Table(seats);
        var foe = game.Players[^1];
        var (visionary, before) = await CounterAbilityGame.Draw(game, foe);
        var initial = visionary.Ref;
        await ScenarioKit.Cast(game, game.Alice, "Flicker of Fate", "1W", visionary);
        await ResolveTop(game);
        await CounterAbilityGame.PutPending(game, foe);
        var after = (StackEntry)game.Services.Stack.TargetableOnStack()[^1];

        visionary.Ref.Should().NotBe(initial);
        after.Id.Should().NotBe(before.Id);
        await ScenarioKit.Cast(game, game.Alice, AbilityCounter, "U", before);
        await ResolveTop(game);
        game.Services.Stack.TargetableOnStack().Should().Equal(after);
        var hand = foe.Zones.Hand.Count;
        await game.ResolveAsync();
        foe.Zones.Hand.Count.Should().Be(hand + 1);
        visionary.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    [SecondEffectCase]
    public async Task ACopyOfAnActivationCanBeCounteredIndependentlyOfItsOriginal()
    {
        using var game = Table(3);
        var dragon = (Permanent)game.Place(game.Bob, CounterAbilityGame.PumpSource);
        var original = await CounterAbilityGame.Pump(game, game.Bob, dragon);
        using (game.Game.EnterScope())
            OntoTheStack.CopyActivation(game.Services.Stack, (StackActivation)original.Object, game.Players[^1], game.Services.EventBus);
        var copy = (StackEntry)game.Services.Stack.TargetableOnStack()[^1];

        await ScenarioKit.Cast(game, game.Alice, AbilityCounter, "U", copy);
        await ResolveTop(game);
        game.Services.Stack.TargetableOnStack().Should().Equal(original);
        await game.ResolveAsync();
        dragon.GetEffectivePower().Should().Be(6);
    }

    [Fact]
    public async Task ACopyOfATriggerCanBeCounteredForADifferentController()
    {
        using var game = Table(4);
        var source = game.Place(game.Bob, "Atsushi, the Blazing Sky");
        game.Script(game.Bob).QueueMode(1);
        await ScenarioKit.Cast(game, game.Alice, "Murder", "1BB", source);
        await ResolveTop(game);
        await CounterAbilityGame.PutPending(game, game.Bob);
        var original = (StackEntry)game.Services.Stack.TargetableOnStack()[^1];
        var copier = game.Players[^1];
        using (game.Game.EnterScope())
            OntoTheStack.CopyTriggeredMode(game.Services.Stack, original, copier, game.Services.EventBus);
        var copy = (StackEntry)game.Services.Stack.TargetableOnStack()[^1];

        await ScenarioKit.Cast(game, game.Alice, AbilityCounter, "U", copy);
        await ResolveTop(game);
        game.Services.Stack.TargetableOnStack().Should().Equal(original);
        await game.ResolveAsync();

        game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Count(c => c.IsToken && c.GetEffectiveSubtypes().Contains(CardSubtype.Treasure)).Should().Be(3);
        copier.Zones.Battlefield.Count.Should().Be(0);
        source.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task StifleCanBeCopiedAndTheCopyRetargetedToAnotherActivation()
    {
        using var game = Table(3);
        var dragon = (Permanent)game.Place(game.Bob, CounterAbilityGame.PumpSource);
        var first = await CounterAbilityGame.Pump(game, game.Bob, dragon);
        var second = await CounterAbilityGame.Pump(game, game.Bob, dragon);
        await ScenarioKit.Cast(game, game.Alice, AbilityCounter, "U", first);
        var stifle = game.Services.Stack.Top!;
        var copier = game.Players[^1];
        game.AddMana(copier, "RR");
        var reverberate = game.Place(copier, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.Script(copier).QueueTargets([stifle]);
        game.Script(copier).QueueTargets([second]);
        (await game.CastAsync(copier, reverberate)).Should().BeTrue();
        await ResolveTop(game);
        await ResolveTop(game);

        game.Services.Stack.TargetableOnStack().Should().Equal(first, stifle);
        await game.ResolveAsync();
        dragon.GetEffectivePower().Should().Be(5);
    }

    [Fact]
    public async Task ChangingControlOfTheSourceDoesNotChangeTheStackEntry()
    {
        using var game = Table(3);
        var thief = game.Players[^1];
        var dragon = (Permanent)game.Place(game.Bob, CounterAbilityGame.PumpSource);
        var activation = await CounterAbilityGame.Pump(game, game.Bob, dragon);
        var keiga = game.Place(thief, "Keiga, the Tide Star");
        game.Script(thief).QueueTargets([dragon]);
        await ScenarioKit.Cast(game, game.Alice, "Murder", "1BB", keiga);
        await ResolveTop(game);
        await CounterAbilityGame.PutPending(game, thief);
        await ResolveTop(game);

        dragon.Controller.Should().BeSameAs(thief);
        activation.Controller.Should().BeSameAs(game.Bob);
        await ScenarioKit.Cast(game, game.Alice, AbilityCounter, "U", activation);
        await game.ResolveAsync();
        dragon.GetEffectivePower().Should().Be(5);
        dragon.Controller.Should().BeSameAs(thief);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [SecondEffectCase]
    public async Task EpiphanyResolvesOnlyForItsRemainingTargets(bool allGone)
    {
        using var game = Table(4);
        var foe = game.Players[^1];
        var (_, trigger) = await CounterAbilityGame.Draw(game, foe);
        var shock = await ScenarioKit.Cast(game, foe, "Shock", "R", game.Alice);
        var targetSpell = game.Services.Stack.Top!;
        var draws = allGone ? foe : game.Alice;
        var events = game.Record<SpellCounteredEvent>();
        var epiphany = await CastEpiphany(game, [CounterSpellMode, CounterAbilityMode, DrawMode], targetSpell, trigger, draws);
        var hand = draws.Zones.Hand.Count;
        if (allGone)
            _ = game.Game.ConcedeWhenNextChecked(foe);
        else
            await ScenarioKit.Cast(game, game.Bob, AbilityCounter, "U", trigger);

        await game.ResolveAsync();

        events.Should().ContainSingle().Which.Reason.Should().Be(
            allGone ? SpellCounterReason.AllTargetsIllegal : SpellCounterReason.CounteredByEffect);
        if (!allGone)
        {
            shock.Zone.Should().Be(ZoneType.Graveyard);
            draws.Zones.Hand.Count.Should().Be(hand + 1);
        }
        else
        {
            foe.HasLost.Should().BeTrue();
            game.Alice.Zones.Hand.Count.Should().Be(0);
        }
        epiphany.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [SecondEffectCase]
    public async Task AnEpiphanyCopyCanChooseAnAbilityCopyAndKeepItsDrawTarget()
    {
        using var game = Table(4);
        var dragon = (Permanent)game.Place(game.Bob, CounterAbilityGame.PumpSource);
        var activation = await CounterAbilityGame.Pump(game, game.Bob, dragon);
        var copyController = game.Players[^1];
        using (game.Game.EnterScope())
            OntoTheStack.CopyActivation(game.Services.Stack, (StackActivation)activation.Object, copyController, game.Services.EventBus);
        var abilityCopy = (StackEntry)game.Services.Stack.TargetableOnStack()[^1];
        await CastEpiphany(game, [CounterAbilityMode, DrawMode], activation, game.Alice);
        var epiphany = game.Services.Stack.Top!;
        game.AddMana(copyController, "RR");
        var reverberate = game.Place(copyController, ScenarioKit.SpellCopier, ZoneType.Hand);
        var script = game.Script(copyController);
        script.QueueTargets([epiphany]);
        script.QueueTargets([abilityCopy]);
        script.QueueTargets([]);
        (await game.CastAsync(copyController, reverberate)).Should().BeTrue();
        await ResolveTop(game);
        await ResolveTop(game);

        game.Services.Stack.TargetableOnStack().Should().Equal(activation, epiphany);
        game.Alice.Zones.Hand.Count.Should().Be(1);
        await game.ResolveAsync();
        game.Alice.Zones.Hand.Count.Should().Be(2);
        dragon.GetEffectivePower().Should().Be(5);
    }

    [Fact]
    public async Task ASpellThatCannotBeCounteredDoesNotProtectAStackedAbility()
    {
        using var game = Table(4);
        var foe = game.Players[^1];
        game.SetTurn(foe);
        var tyrant = game.Place(foe, "Carnage Tyrant", ZoneType.Hand);
        var spell = await CannotBeCounteredGames.Cast(game, foe, tyrant, "4GG");
        var (source, ability) = await CounterAbilityGame.Draw(game, foe);
        var hand = foe.Zones.Hand.Count;

        await CastEpiphany(game, [CounterAbilityMode, CounterSpellMode], spell, ability);
        await game.ResolveAsync();

        foe.Zones.Hand.Count.Should().Be(hand);
        source.Zone.Should().Be(ZoneType.Battlefield);
        tyrant.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task AProtectedAbilityRemainsLegalAndTheProtectionIsReadAtResolution()
    {
        using var game = Table(3);
        var foe = game.Players[^1];
        var protection = CardDefinition.Enchantment("Counter protection fixture", "{1}")
            .WithAbility(new SpellsCannotBeCounteredDef(new CostSpellFilter.Any(), YoursOnly: false)
            {
                IncludesAbilities = true,
            }).Build();
        var enchantment = game.Place(foe, DefinitionBuild.Build(protection, foe));
        var dragon = (Permanent)game.Place(foe, CounterAbilityGame.PumpSource);
        var ability = await CounterAbilityGame.Pump(game, foe, dragon);
        await ScenarioKit.Cast(game, game.Alice, AbilityCounter, "U", ability);
        await ResolveTop(game);
        game.Services.Stack.TargetableOnStack().Should().Equal(ability);

        await ScenarioKit.Cast(game, game.Alice, AbilityCounter, "U", ability);
        await ScenarioKit.Cast(game, game.Bob, "Disenchant", "1W", enchantment);
        await game.ResolveAsync();

        enchantment.Zone.Should().Be(ZoneType.Graveyard);
        game.Services.Stack.IsEmpty.Should().BeTrue();
        dragon.GetEffectivePower().Should().Be(5);
    }

    [Fact]
    public async Task TheTypedPoolKeepsEveryMatchingEntryInAStackOfOneHundred()
    {
        using var game = Table(4);
        var foe = game.Players[^1];
        var dragon = game.Place(foe, CounterAbilityGame.PumpSource);
        var activations = new List<StackEntry>();
        for (var i = 0; i < 25; i++)
        {
            activations.Add(await CounterAbilityGame.Pump(game, foe, dragon));
            await CounterAbilityGame.Draw(game, foe);
            await ScenarioKit.Cast(game, foe, "Opt", "U");
            await ScenarioKit.Cast(game, game.Bob, "Shock", "R", game.Alice);
        }
        var self = game.Services.Stack.Top!;
        var chooser = new TargetChooser(game.Alice) { Self = self };
        var context = game.Context(game.Alice);
        var activated = StackTargetPhrase.Read("target activated ability")! with { Description = "target player" };
        var abilities = StackTargetPhrase.Read("target activated or triggered ability")!;
        var any = StackTargetPhrase.Read("target spell, activated ability, or triggered ability")!;

        TargetEvaluator.Candidates(activated, context, chooser).Should().Equal(activations);
        TargetEvaluator.Candidates(abilities, context, chooser).Should().HaveCount(50).And.OnlyContain(o => o is StackEntry);
        TargetEvaluator.Candidates(any, context, chooser).Should().HaveCount(99).And.NotContain(self);
    }

    internal static async Task<Card> CastEpiphany(TestGame game, int[] modes, params object[] targets)
    {
        game.Script(game.Alice).QueueModes(modes);
        return await ScenarioKit.Cast(game, game.Alice, Epiphany, "4UU", targets);
    }

    internal static TestGame Table(int seats)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        return new TestGame(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null);
    }

    private static Task ResolveTop(TestGame game) => CounterAbilityGame.ResolveTop(game);
}
