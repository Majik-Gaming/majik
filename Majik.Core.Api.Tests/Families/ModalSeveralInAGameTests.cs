using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.CardData;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class ModalSeveralInAGameTests
{
    private const string Austere = "Austere Command";
    private const string Probe = "Wrath of God";
    private const int Artifacts = 0, Enchantments = 1, Small = 2, Large = 3;

    private static TestGame Table(int seats, CardDefinition? definition = null)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        var game = new TestGame(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null,
            definitions: definition is null ? null : new Dictionary<string, CardDefinition> { [definition.Name] = definition });
        game.SetTurn(game.Alice);
        return game;
    }

    private static async Task<ICard> Cast(TestGame game, string name, string mana, int[] modes, params object[][] targets)
    {
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueModes(modes);
        foreach (var slot in targets) game.Script(game.Alice).QueueTargets(slot);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        return card;
    }

    // CR 202.3, 608.2c, 701.19: copy effects change mana value and each destruction mode respects regeneration.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCreatureModesUseCurrentManaValueAndLeaveNoncreatureArtifacts(int seats)
    {
        using var game = Table(seats);
        foreach (var rival in game.Players.Skip(1))
        {
            var bears = (Permanent)game.Place(rival, "Grizzly Bears");
            var wurm = (Permanent)game.Place(rival, "Craw Wurm");
            var copy = (Permanent)game.Place(rival, "Craw Wurm");
            using (game.Game.EnterScope()) CopyEffects.RegisterCopy(game.Services.Effects, copy, bears);
            copy.GetEffectiveManaValue().Should().Be(2);
            var ring = game.Place(rival, "Sol Ring");
            var shield = (Permanent)game.Place(rival, "Hill Giant");
            shield.AddRegenerationShield();
            var indestructible = game.Place(rival, "Darksteel Myr");
            var spell = await Cast(game, Austere, "4WW", [Large, Small]);
            await game.ResolveAsync();
            new[] { bears, wurm, copy }.Should().OnlyContain(c => c.Zone == ZoneType.Graveyard);
            new[] { ring, shield, indestructible }.Should().OnlyContain(c => c.Zone == ZoneType.Battlefield);
            shield.HasRegenerationShield.Should().BeFalse();
            spell.Zone.Should().Be(ZoneType.Graveyard);
        }
    }

    // CR 608.2c, 611.3b: the first mode destroys the artifact animating the land. The creature sweeper must reread types.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSecondModeSeesWhatTheFirstLeavesRegardlessOfAnnouncementOrder(int seats)
    {
        using var game = Table(seats);
        var bell = (Permanent)game.Place(game.Bob, "Sol Ring");
        var land = game.Place(game.Bob, "Swamp");
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var enchantment = game.Place(game.Bob, "Glorious Anthem");
        game.Services.Effects.Register(new DefinedStaticEffect(ContinuousEffectDef.Of(
            Selector.Permanents(ObjectFilter.Is(CardSubtype.Swamp)),
            new LayerPart.Type(TypeChange.Add(types: [CardType.Creature])), new LayerPart.PtSet(PtFormula.Of(2, 2))),
            Layer.Type, bell));
        CurrentCharacteristics.IsCreature(land).Should().BeTrue();

        await Cast(game, Austere, "4WW", [Small, Artifacts]);
        await game.ResolveAsync();

        (bell.Zone, land.Zone, bears.Zone, enchantment.Zone).Should()
            .Be((ZoneType.Graveyard, ZoneType.Battlefield, ZoneType.Graveyard, ZoneType.Battlefield));
        CurrentCharacteristics.IsCreature(land).Should().BeFalse();
    }

    // CR 601.2f, 701.8a: a tax is paid once for the complete spell, including both modes.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ArtifactAndEnchantmentModesRemoveTheirGroupsThroughACostTax(int seats)
    {
        using var game = Table(seats);
        var tax = game.Place(game.Bob, "Thalia, Guardian of Thraben");
        var artifact = game.Place(game.Bob, "Sol Ring");
        var copied = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        var enchantment = (Permanent)game.Place(game.Bob, "Glorious Anthem");
        CopyEffects.RegisterCopy(game.Services.Effects, copied, enchantment);

        var spell = await Cast(game, Austere, "5WW", [Enchantments, Artifacts]);
        await game.ResolveAsync();

        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        new[] { artifact, enchantment, copied, spell }.Should().OnlyContain(c => c.Zone == ZoneType.Graveyard);
        tax.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static CardDefinition TwoTargets(int minimum, bool gain = false)
    {
        var modes = new List<ModeDef>
        {
            new("Destroy target creature.", Seq.Of(TargetSpec.Creature()), new EffectDef.Destroy(new Affected.Target(0))),
            new("Exile target creature.", Seq.Of(TargetSpec.Creature()), new EffectDef.Exile(new Affected.Target(0))),
        };
        if (gain) modes.Add(new("You gain 4 life.", default, new EffectDef.GainLife(QuantityDef.Of(4))));
        return CardDefinition.Sorcery(Probe, "{W}").WithSpell(
            new SpellDef(default, new EffectDef.Modal(minimum, modes.Count, Seq.Of(modes.ToArray())))).Build();
    }

    // CR 601.2c: the same object can be the target of both modes. Once destroyed, it is a new object (CR 400.7).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSameCreatureCanBeTargetedByTwoModes(int seats)
    {
        using var game = Table(seats, TwoTargets(2));
        var creature = game.Place(game.Bob, "Grizzly Bears");

        var spell = await Cast(game, Probe, "W", [1, 0], [creature], [creature]);
        var onStack = game.Services.Stack.GetAll().Single().Should().BeOfType<Spell>().Subject;
        onStack.ChosenTargets.Should().Equal(creature, creature);
        await game.ResolveAsync();

        (creature.Zone, spell.Zone).Should().Be((ZoneType.Graveyard, ZoneType.Graveyard));
    }

    // CR 608.2b: one illegal target leaves other modes live. All illegal targets stop even a targetless mode.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task TargetsAreCheckedAcrossTheWholeSpell(int seats, bool allIllegal)
    {
        using var game = Table(seats, TwoTargets(1, gain: true));
        var first = game.Place(game.Bob, "Grizzly Bears");
        var second = game.Place(game.Bob, "Hill Giant");
        var life = game.Alice.LifeTotal;
        var spell = await Cast(game, Probe, "W", [2, 1, 0], [first], [second]);

        game.Leave(first, ZoneType.Hand);
        if (allIllegal) game.Leave(second, ZoneType.Hand);
        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Graveyard);
        second.Zone.Should().Be(allIllegal ? ZoneType.Hand : ZoneType.Exile);
        game.Alice.LifeTotal.Should().Be(life + (allIllegal ? 0 : 4));
    }

    // CR 601.2c, 700.2a: one legal mode suffices only when the printed minimum is one.
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public async Task OneAvailableModeSatisfiesOnlyTheLowerMinimum(int min, bool castable)
    {
        var modal = new EffectDef.Modal(min, 2, Seq.Of(
            new ModeDef("Destroy target artifact.", Seq.Of(TargetSpec.Artifact()), new EffectDef.Destroy(new Affected.Target(0))),
            new ModeDef("Destroy target enchantment.", Seq.Of(TargetSpec.Enchantment()), new EffectDef.Destroy(new Affected.Target(0)))));
        var definition = CardDefinition.Sorcery(Probe, "{W}").WithSpell(new SpellDef(default, modal)).Build();
        using var game = Table(2, definition);
        var ring = game.Place(game.Bob, "Sol Ring");
        var card = game.Place(game.Alice, Probe, ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        game.Script(game.Alice).QueueModes(0);
        game.Script(game.Alice).QueueTargets([ring]);

        (await game.CastAsync(game.Alice, card)).Should().Be(castable);
        await game.ResolveAsync();

        ring.Zone.Should().Be(castable ? ZoneType.Graveyard : ZoneType.Battlefield);
        game.Alice.ManaPool.IsEmpty.Should().Be(castable);
    }

    [Fact]
    public async Task OneOrMoreCanTakeAllFiveModes()
    {
        using var game = Table(4);
        var artifact = game.Place(game.Bob, "Sol Ring");
        var creature = game.Place(game.Bob, "Grizzly Bears");
        var enchantment = game.Place(game.Bob, "Glorious Anthem");
        var land = game.Place(game.Players[^1], "Forest");
        var walker = (Permanent)game.Place(game.Players[^1], "Jace Beleren");
        walker.Counters.Add(Majik.Core.Counters.CounterType.Loyalty, 3);

        await Cast(game, "Casualties of War", "2BBGG", [4, 3, 2, 1, 0],
            [artifact], [creature], [enchantment], [land], [walker]);
        await game.ResolveAsync();

        new[] { artifact, creature, enchantment, land, walker }.Should().OnlyContain(card => card.Zone == ZoneType.Graveyard);
    }

    // CR 603.3b, 704.3: small dies first, but the active player's large creature's trigger is put on first.
    [Fact]
    public async Task DiesTriggersFromBothModesArePutOnTheStackAfterResolutionInApnapOrder()
    {
        using var game = Table(4);
        var active = game.Place(game.Alice, "Solemn Simulacrum");
        var nonactive = game.Place(game.Bob, "Doomed Traveler");
        var spell = await Cast(game, Austere, "4WW", [Large, Small]);
        game.Script(game.Alice).QueueYesNo(false);
        var added = new List<(string? Source, ZoneType SpellZone, ZoneType OtherZone)>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
            added.Add((((e.StackObject as TriggeredAbility)?.Source as ICard)?.Name, spell.Zone, active.Zone)));

        await game.ResolveAsync();

        nonactive.Zone.Should().Be(ZoneType.Graveyard);
        added.Should().Equal(("Solemn Simulacrum", ZoneType.Graveyard, ZoneType.Graveyard),
            ("Doomed Traveler", ZoneType.Graveyard, ZoneType.Graveyard));
    }

    // CR 707.10: a copy keeps both selected modes. A different legal combination would leave a different board.
    [Fact]
    public async Task ACopyKeepsBothModes()
    {
        using var game = Table(4);
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var wurm = game.Place(game.Bob, "Craw Wurm");
        var relic = game.Place(game.Bob, "Sol Ring");
        await Cast(game, Austere, "4WW", [Large, Small]);
        var original = game.Services.Stack.GetAll().Single();
        var copies = game.Record<SpellCopiedEvent>();
        var copier = game.Place(game.Bob, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        (await game.CastAsync(game.Bob, copier, original)).Should().BeTrue();

        await game.ResolveAsync();

        copies.Should().ContainSingle().Which.Spell.Should().BeOfType<Spell>().Which.Program!.Modes
            .Should().BeEquivalentTo(new[] { Small, Large });
        (bears.Zone, wurm.Zone, relic.Zone).Should().Be((ZoneType.Graveyard, ZoneType.Graveyard, ZoneType.Battlefield));
    }

    // CR 702.51a: convoke pays colored pips after the Sphere increases the generic cost of the same modal cast.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Artistic Refusal", 1)]
    public async Task ConvokePaysForArtisticRefusalUnderTheTax(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Bob, "Sphere of Resistance");
        var drake = (Permanent)game.Place(game.Alice, "Wind Drake");
        var secondDrake = (Permanent)game.Place(game.Alice, "Wind Drake");
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.Script(game.Alice).QueueChoice(creatures => creatures);
        var library = game.Alice.Zones.Library.Count;

        await Cast(game, "Artistic Refusal", "5", [1]);
        await game.ResolveAsync();

        (drake.IsTapped, secondDrake.IsTapped).Should().Be((true, true));
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        game.Alice.Zones.Library.Count.Should().Be(library - 2);
        game.Alice.Zones.Hand.Count.Should().Be(2);
    }

    // CR 601.2b, 700.2a: the human prompt displays the printed bounds and accepts its existing PickN answer.
    [Theory]
    [InlineData(Austere, 2, 2, 4)]
    [InlineData("Crush Contraband", 1, 2, 2)]
    public async Task HumanPromptUsesThePrintedBounds(string name, int min, int max, int count)
    {
        var table = LiveTable.Create(new Seat(Hand: [name], Battlefield: [.. Enumerable.Repeat("Plains", 6)]),
            new Seat(Battlefield: ["Sol Ring", "Grizzly Bears", "Hill Giant"]));
        table.KeepOpeningHands = true;
        using var game = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, name);
        table.ChoiceAnswer = prompt =>
        {
            if (prompt.ModeOptions is not { } modes) return null;
            modes.Should().HaveCount(count);
            (prompt.MinModes, prompt.MaxModes).Should().Be((min, max));
            (prompt.ChoiceView!.Min, prompt.ChoiceView.Max).Should().Be((min, max));
            if (min == 1)
                modes.Last().Should().Match<Majik.Core.Api.Dtos.ModeOptionDto>(mode => !mode.IsChoosable && mode.UnavailableReason != null);
            var options = prompt.ChoiceOptions!;
            var selected = min == 2 ? new[] { options[3].Id, options[2].Id } : [options[0].Id];
            return new ChoiceCommand(prompt.ChoiceView.Kind, selected);
        };

        await table.RunAsync(prompt => prompt.LegalActions?.CastOptions?.FirstOrDefault(o => o.CardInstanceId == card.InstanceId) is { } cast
            ? new CastSpellCommand(card.InstanceId, [], null, null, cast.Id) : null);

        table.Problems.Should().BeEmpty();
        table.Prompts.Count(prompt => prompt.ModeOptions is { Count: > 0 }).Should().Be(1);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task TheSpellKeepsBothModesInAForkAndItsFork()
    {
        using var game = Table(4);
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var giant = game.Place(game.Players[^1], "Hill Giant");
        var ring = game.Place(game.Bob, "Sol Ring");
        await Cast(game, Austere, "4WW", [Large, Small]);
        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var again = SandboxGame.From(fork.State.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            fork.State.Stack, fork.State.TurnState, EmbeddedCardRepository.Shared);

        foreach (var card in new[] { bears, giant, ring })
            card.Zone.Should().Be(ZoneType.Battlefield);
        foreach (var (sandbox, first, second, artifact) in new[]
                 {
                     (fork, bears, giant, ring),
                     (again, fork.State.CardMap[bears.InstanceId], fork.State.CardMap[giant.InstanceId], fork.State.CardMap[ring.InstanceId]),
                 })
        {
            sandbox.State.IsComplete.Should().BeTrue();
            using (sandbox.Driver.Open()) await sandbox.Driver.PriorityRoundAsync();
            sandbox.State.CardMap[first.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
            sandbox.State.CardMap[second.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
            sandbox.State.CardMap[artifact.InstanceId].Zone.Should().Be(ZoneType.Battlefield);
        }
    }

    // CR 800.4a: the caster's spell leaves the stack with them.
    [Fact]
    public async Task ADepartingCasterTakesTheirSpellOffTheStack()
    {
        using var game = Table(4);
        var bears = game.Place(game.Bob, "Grizzly Bears");
        await Cast(game, Austere, "4WW", [Small, Large]);
        _ = game.Game.ConcedeWhenNextChecked(game.Alice);

        await game.ResolveAsync();

        game.Alice.HasLost.Should().BeTrue();
        game.Services.Stack.GetAll().Should().BeEmpty();
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }
}
