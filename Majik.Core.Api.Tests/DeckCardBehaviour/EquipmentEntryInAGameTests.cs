using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("when an Equipment's entry trigger is put on the stack, and which printed text makes none")]
public sealed class EquipmentEntryInAGameTests
{
    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, "Barbed Batterfist", "For Mirrodin!")]
    public Task ForMirrodin_CreatesAndAttachesARedRebel() =>
        SiblingEntry("Barbed Batterfist", "For Mirrodin!", "Rebel Token", CardSubtype.Rebel, 2, [ManaColor.Red]);

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, "Blue Mage's Cane", "Job select")]
    public Task JobSelect_CreatesAndAttachesAColorlessHero() =>
        SiblingEntry("Blue Mage's Cane", "Job select", "Hero Token", CardSubtype.Hero, 1, []);

    [Fact]
    public Task JobSelect_WithReminderText_UsesTheSameTrigger() =>
        SiblingEntry("Astrologian's Planisphere", "Job select", "Hero Token", CardSubtype.Hero, 1, []);

    private static async Task SiblingEntry(string name, string keyword, string tokenName, CardSubtype subtype,
        int size, ManaColor[] colors)
    {
        using var faults = EngineDiagnostics.Collect();
        using var game = new TestGame();
        var moves = game.Record<CardMovedEvent>();
        var targetQuestions = new List<ChooseTargets>();
        game.Services.Decisions.Decided += entry =>
        {
            if (entry.Decision is ChooseTargets targets) targetQuestions.Add(targets);
        };
        var equipment = (Permanent)await game.EnterAsync(game.Alice, name);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        Assert.DoesNotContain(moves, move => move.Card is Permanent { IsToken: true });
        await StackWaiting(game);
        Assert.Equal(keyword, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).KeywordName);
        await game.ResolveAsync();

        var entry = Assert.Single(moves, move => move.Card is Permanent { IsToken: true });
        Assert.Equal(ZoneType.Battlefield, entry.ToZone);
        var token = Assert.IsType<Creature>(entry.Card);
        Assert.Same(game.Alice, token.Controller);
        Assert.Equal(tokenName, token.Name);
        Assert.Equal(subtype, Assert.Single(token.Subtypes));
        Assert.Equal((size, size), (token.BasePower, token.BaseToughness));
        Assert.Equal(colors, CardColors.GetColors(token));
        AssertAttached(equipment, token);
        Assert.Empty(targetQuestions);
        Assert.Empty(faults.Faults);
    }

    [Theory]
    [InlineData("Bonesplitter")]
    [InlineData("Ekthi, Contaminator Priest")]
    public async Task OtherPrintedText_DoesNotCreateAnEquipmentEntryTrigger(string name)
    {
        using var game = new TestGame();
        var moves = game.Record<CardMovedEvent>();
        await game.EnterAsync(game.Alice, name);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.DoesNotContain(moves, move => move.Card is Permanent { IsToken: true });
    }

    [Fact]
    public async Task JobSelect_CreationCanBePrevented_AndStillWorksAfterTheEquipmentLeaves()
    {
        using var game = new TestGame();
        var moves = game.Record<CardMovedEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (_, _) => true, (_, _) => null, oneShot: true));
        var prevented = (Permanent)await game.EnterAsync(game.Alice, "Blue Mage's Cane");
        await game.ResolveAsync();
        Assert.Null(prevented.AttachedTo);
        Assert.DoesNotContain(moves, move => move.Card is Permanent { IsToken: true });

        var removed = (Permanent)await game.EnterAsync(game.Alice, "Blue Mage's Cane");
        await StackWaiting(game);
        await game.Services.Zones.MoveCardAsync(removed, ZoneType.Battlefield, ZoneType.Exile, Context(game));
        await game.ResolveAsync();
        var hero = Assert.IsType<Creature>(Assert.Single(moves, move => move.Card.HasSubtype(CardSubtype.Hero)).Card);
        Assert.Same(game.Alice, hero.Controller);
        Assert.Equal(ZoneType.Battlefield, hero.Zone);
        Assert.Empty(hero.Attachments);
        Assert.Null(removed.AttachedTo);
    }

    [Fact]
    public async Task TokenEntry_ResumesOnceAfterAnOpponentLeavesDuringPreparation()
    {
        using var faults = EngineDiagnostics.Collect();
        var table = LiveTable.Create(new Seat(Hand: ["Barbed Batterfist"], Battlefield: ["Mountain", "Wastes"]),
            new Seat(Battlefield: ["Grizzly Bears"]), new Seat());
        var equipment = (Permanent)table.In(table.Alice, ZoneType.Hand, "Barbed Batterfist");
        var bear = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var moves = new List<CardMovedEvent>();
        table.Facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card is Permanent { IsToken: true }) moves.Add(move);
        });
        const string question = "Prepare the Rebel?";
        var attempts = 0;
        table.Facade.Game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => intent.ToZone == ZoneType.Battlefield && intent.Card.HasSubtype(CardSubtype.Rebel),
            (intent, _) => intent,
            async (intent, _, ctx) =>
            {
                attempts++;
                var chooser = table.Bob.HasLost ? table.Alice : table.Bob;
                var untapped = await ctx.Decisions.MayAsync(chooser, ctx.Game, question, BotIntent.None, null, ctx.Ct);
                return intent with { EntersTapped = !untapped };
            }));

        Task? concession = null;
        table.CancelPrompt = prompt =>
        {
            if (prompt.Label != question || prompt.PlayerId != table.Bob.Id) return false;
            Assert.Null(concession);
            Assert.Empty(moves);
            concession = table.Facade.ConcedeAsync(table.Bob.Id);
            return true;
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(equipment)));
        await Assert.IsAssignableFrom<Task>(concession).WaitAsync(HangGuard.Bound);

        Assert.Empty(table.Problems);
        Assert.Empty(table.ChoiceSkips);
        Assert.Empty(faults.Faults);
        Assert.Equal(2, attempts);
        Assert.Equal(new[] { table.Bob.Id, table.Alice.Id }, table.Prompts.Where(p => p.Label == question).Select(p => p.PlayerId));
        var departure = Assert.Single(table.Facade.SaveSnapshot().Log.Select(row => row.Command).OfType<LoggedDeparture>());
        Assert.Equal(DepartureBoundary.Entry, departure.Input.Point.Boundary);
        Assert.True(bear.HasLeftTheGame);
        Assert.True(table.Bob.HasLost);
        Assert.False(table.Carol.HasLost);
        var rebel = Assert.IsType<Creature>(Assert.Single(moves).Card);
        Assert.Same(table.Alice, rebel.Controller);
        Assert.False(rebel.IsTapped);
        AssertAttached(equipment, rebel);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStackedFiring_OnlySurvivesIfItsControllerStays(bool ownerLeaves)
    {
        var table = LiveTable.Create(new Seat(Hand: ["Batterskull"], Battlefield: Enumerable.Repeat("Wastes", 5).ToArray()),
            new Seat(), new Seat());
        var equipment = (Permanent)table.In(table.Alice, ZoneType.Hand, "Batterskull");
        table.Facade.Game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => intent.ToZone == ZoneType.Battlefield && intent.Card == equipment,
            (intent, _) => intent with { Controller = table.Bob }, step: ReplacementStep.IncomingControl));
        var moves = new List<CardMovedEvent>();
        table.Facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card is Permanent { IsToken: true }) moves.Add(move);
        });

        Task? concession = null;
        table.CancelPrompt = prompt =>
        {
            if (concession is not null || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                || table.Facade.LiveStack.Top is not TriggeredAbility firing) return false;
            Assert.Equal("Living weapon", firing.KeywordName);
            Assert.Same(table.Alice, equipment.Owner);
            Assert.Same(table.Bob, firing.Controller);
            var leaver = ownerLeaves ? table.Alice : table.Bob;
            concession = table.Facade.ConcedeAsync(leaver.Id);
            return true;
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(equipment)));
        Assert.Empty(table.Problems);
        await Assert.IsAssignableFrom<Task>(concession).WaitAsync(HangGuard.Bound);
        Assert.False(table.Carol.HasLost);
        if (ownerLeaves)
        {
            Assert.True(equipment.HasLeftTheGame);
            var germ = Assert.IsType<Creature>(Assert.Single(GermEntries(moves)).Card);
            Assert.Same(table.Bob, germ.Owner);
            Assert.Empty(germ.Attachments);
            AssertGermDeath(moves, germ);
        }
        else
        {
            Assert.Empty(moves);
            Assert.Equal(0, table.StackCount);
        }
    }

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, "Batterskull", "Living weapon")]
    [Validates("Batterskull", 1)]
    [Validates("Batterskull", 2)]
    public async Task Batterskull_LivingWeaponAndTheEquippedBoost() =>
        await CastEquipment_StacksOneTriggerBeforeCreatingAndAttaching("Batterskull", ManaCost.Zero.WithGeneric(5), 4);

    [Fact]
    [Validates("Nettlecyst", 1)]
    [Validates("Nettlecyst", 2)]
    public async Task Nettlecyst_LivingWeaponAndTheEquippedBoost()
    {
        using var game = new TestGame();
        var moves = game.Record<CardMovedEvent>();
        var equipment = (Permanent)await game.EnterAsync(game.Alice, "Nettlecyst");
        await game.ResolveAsync();
        var germ = Assert.IsType<Creature>(Assert.Single(GermEntries(moves)).Card);
        AssertGerm(germ);
        AssertAttached(equipment, germ);
        Assert.Equal((1, 1), (germ.GetPower(), germ.GetToughness()));

        // CR 613.4c. A permanent that's both types contributes only once.
        var both = (Permanent)await game.EnterAsync(game.Alice, "Whip of Erebos");
        Assert.True(CurrentCharacteristics.HasType(both, CardType.Artifact));
        Assert.True(CurrentCharacteristics.HasType(both, CardType.Enchantment));
        await game.ResolveAsync();
        Assert.Equal((2, 2), (germ.GetPower(), germ.GetToughness()));
        await game.Services.Zones.MoveCardAsync(both, ZoneType.Battlefield, ZoneType.Exile, Context(game));
        await game.ResolveAsync();
        Assert.Equal((1, 1), (germ.GetPower(), germ.GetToughness()));
    }

    [Fact]
    public void Nettlecyst_PassesModernDeckValidation() =>
        Assert.Empty(DeckCheck.Problems([new("Nettlecyst", 4), new("Forest", 56)], [], GameFormat.Modern,
            EmbeddedCardRepository.Shared));

    [Theory]
    [InlineData("Flayer Husk", 1, 1)]
    public Task CastFlayerHusk_StacksOneTriggerBeforeCreatingAndAttaching(string name, int cost, int size) =>
        CastEquipment_StacksOneTriggerBeforeCreatingAndAttaching(name, ManaCost.Zero.WithGeneric(cost), size);

    internal static async Task CastEquipment_StacksOneTriggerBeforeCreatingAndAttaching(string name, ManaCost cost, int? size)
    {
        using var faults = EngineDiagnostics.Collect();
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        string[] countedLand = LivingWeaponInAGameTests.BasicLandBonus(row) is { } bonus ? [bonus.Land] : [];
        var table = LiveTable.Create(new Seat(Hand: [name],
            Battlefield:
            [
                .. Enumerable.Repeat("Wastes", cost.Generic),
                .. Enumerable.Repeat("Plains", cost.White),
                .. Enumerable.Repeat("Island", cost.Blue),
                .. Enumerable.Repeat("Swamp", cost.Black),
                .. Enumerable.Repeat("Mountain", cost.Red),
                .. Enumerable.Repeat("Forest", cost.Green),
                .. countedLand,
            ]), new Seat());
        var equipment = (Permanent)table.In(table.Alice, ZoneType.Hand, name);

        var moves = new List<CardMovedEvent>();
        table.Facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (IsGerm(move.Card)) moves.Add(move);
        });
        var sawTrigger = false;
        var cast = table.InMain(() => LiveTable.Cast(equipment));
        await table.RunAsync(prompt =>
        {
            if (equipment.Zone == ZoneType.Battlefield && !sawTrigger)
            {
                Assert.Equal(1, table.StackCount);
                Assert.IsType<TriggeredAbility>(table.Facade.LiveStack.Top);
                Assert.Empty(moves);
                sawTrigger = true;
            }
            return cast(prompt);
        });

        Assert.Empty(table.Problems);
        Assert.Empty(table.ChoiceSkips);
        Assert.Empty(faults.Faults);
        Assert.True(sawTrigger);
        var entry = Assert.Single(moves);
        Assert.Equal(ZoneType.Battlefield, entry.ToZone);
        var germ = Assert.IsType<Creature>(entry.Card);
        Assert.Same(table.Alice, germ.Controller);
        AssertGerm(germ);
        AssertAttached(equipment, germ);
        if (size is { } expected)
            Assert.Equal((expected, expected), (germ.GetPower(), germ.GetToughness()));
        if (name == "Batterskull")
        {
            Assert.True(CombatAbilities.HasVigilance(germ));
            Assert.True(CombatAbilities.HasLifelink(germ));
        }
        if (name == "Kaldra Compleat")
        {
            Assert.True(CombatAbilities.HasFirstStrike(germ));
            Assert.True(CombatAbilities.HasTrample(germ));
            Assert.True(CombatAbilities.HasIndestructible(germ));
            Assert.True(CombatAbilities.HasHaste(germ));
        }
        Assert.DoesNotContain(table.Prompts, p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)));
        Assert.DoesNotContain(table.Prompts, p => p.ExpectedKinds.Contains(nameof(ChoiceCommand)));
    }

    [Theory]
    [InlineData("Flayer Husk", 1)]
    [InlineData("Kaldra Compleat", 5)]
    public async Task NoncastEntry_StacksTheSameTrigger(string name, int size)
    {
        using var game = new TestGame();
        var moves = game.Record<CardMovedEvent>();
        var equipment = (Permanent)await game.EnterAsync(game.Alice, name);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        Assert.DoesNotContain(moves, move => IsGerm(move.Card));

        await game.ResolveAsync();

        var germ = Assert.IsType<Creature>(Assert.Single(moves, move => IsGerm(move.Card)).Card);
        AssertGerm(germ);
        AssertAttached(equipment, germ);
        Assert.Equal((size, size), (germ.GetPower(), germ.GetToughness()));
    }

    [Fact]
    public async Task LivingWeaponWithoutAToughnessBonus_StillCreatesAGermThatDies()
    {
        using var game = new TestGame();
        var moves = game.Record<CardMovedEvent>();
        var definition = CardDefinition.Artifact("Unboosted equipment", "{1}")
            .WithSubtypes(CardSubtype.Equipment).WithKeyword("Living weapon").Build();
        var equipment = (Permanent)DefinitionBuild.Build(definition, game.Alice);
        await game.EnterAsync(game.Alice, equipment);

        await game.ResolveAsync();

        var germ = Assert.IsType<Creature>(Assert.Single(GermEntries(moves)).Card);
        AssertGerm(germ);
        AssertGermDeath(moves, germ);
        Assert.Null(equipment.AttachedTo);
    }

    [Fact]
    public async Task Blink_TheOldFiringMakesATokenButCannotAttachTheNewEquipment()
    {
        using var game = new TestGame();
        var moves = game.Record<CardMovedEvent>();
        var equipment = (Permanent)await game.EnterAsync(game.Alice, "Batterskull");
        await StackWaiting(game);
        Assert.Equal(1, game.Services.Stack.Count);

        var ctx = Context(game);
        await game.Services.Zones.MoveCardAsync(equipment, ZoneType.Battlefield, ZoneType.Exile, ctx);
        await game.Services.Zones.MoveCardAsync(equipment, ZoneType.Exile, ZoneType.Battlefield, ctx, game.Alice);
        await StackWaiting(game);
        Assert.Equal(2, game.Services.Stack.Count);
        await game.ResolveAsync();

        var germs = GermEntries(moves);
        Assert.Equal(2, germs.Length);
        AssertAttached(equipment, (Permanent)germs[0].Card);
        AssertGermDeath(moves, germs[1].Card);
    }

    [Fact]
    public async Task Removal_TheFiringStillMakesATokenThatDiesUnattached()
    {
        using var game = new TestGame();
        var moves = game.Record<CardMovedEvent>();
        var equipment = (Permanent)await game.EnterAsync(game.Alice, "Kaldra Compleat");
        await StackWaiting(game);
        Assert.Equal(1, game.Services.Stack.Count);
        await game.Services.Zones.MoveCardAsync(equipment, ZoneType.Battlefield, ZoneType.Exile, Context(game));

        await game.ResolveAsync();

        Assert.Null(equipment.AttachedTo);
        AssertGermDeath(moves, Assert.Single(GermEntries(moves)).Card);
    }

    [Fact]
    public async Task Reequip_TheFormerIndestructibleGermDies()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var moves = game.Record<CardMovedEvent>();
        var bearer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var equipment = (Permanent)await game.EnterAsync(game.Alice, "Kaldra Compleat");
        await game.ResolveAsync();
        var germ = Assert.IsType<Creature>(Assert.Single(GermEntries(moves)).Card);
        Assert.True(Majik.Core.Combat.CombatAbilities.HasIndestructible(germ));
        game.AddMana(game.Alice, "7");

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(equipment.Abilities.OfType<EquipActivatedAbility>()), bearer));
        await game.ResolveAsync();

        AssertAttached(equipment, bearer);
        AssertGermDeath(moves, germ);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DoubledGerms_EnterTogetherAndTheResolvingAbilitysControllerChooses(bool changeControl)
    {
        using var game = new TestGame(carol: new TestSeat());
        var moves = game.Record<CardMovedEvent>();
        game.Services.Replacements.Register(TokenDoublerReplacement.ForController(game.Alice));
        var equipment = (Permanent)await game.EnterAsync(game.Alice, "Batterskull");
        await StackWaiting(game);
        if (changeControl) equipment.ChangeController(game.Bob);
        var choices = 0;
        var bobChoices = 0;
        game.Script(game.Bob).QueueFromBattlefield(candidates =>
        {
            bobChoices++;
            return candidates[0];
        });
        game.Script(game.Alice).QueueFromBattlefield(candidates =>
        {
            choices++;
            Assert.Equal(2, candidates.Count);
            var entered = GermEntries(moves);
            Assert.Equal(2, entered.Length);
            Assert.Equal(entered.Select(move => move.Card), candidates);
            Assert.Null(equipment.AttachedTo);
            return candidates[1];
        });

        await game.ResolveAsync();

        Assert.Equal(1, choices);
        Assert.Equal(0, bobChoices);
        var germs = GermEntries(moves);
        Assert.Equal(2, germs.Length);
        Assert.NotNull(germs[0].Simultaneous);
        Assert.Same(germs[0].Simultaneous, germs[1].Simultaneous);
        Assert.All(germs, move => Assert.Same(game.Alice, move.Card.Owner));
        Assert.Same(changeControl ? game.Bob : game.Alice, equipment.Controller);
        AssertAttached(equipment, (Permanent)germs[1].Card);
        AssertGermDeath(moves, germs[0].Card);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReplacementThatMakesNoGerm_IsConsumedOnce(bool zero)
    {
        using var game = new TestGame();
        var moves = game.Record<CardMovedEvent>();
        var replacements = 0;
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (_, _) => true, (intent, _) =>
            {
                replacements++;
                return zero ? intent with { Count = 0 } : null;
            }, oneShot: true));
        var first = (Permanent)await game.EnterAsync(game.Alice, "Batterskull");
        await game.ResolveAsync();
        Assert.Empty(GermEntries(moves));
        Assert.Null(first.AttachedTo);

        var second = (Permanent)await game.EnterAsync(game.Alice, "Batterskull");
        await game.ResolveAsync();

        Assert.Equal(1, replacements);
        AssertAttached(second, (Permanent)Assert.Single(GermEntries(moves)).Card);
    }

    [Fact]
    public async Task CreationWaitsForReplacementChoice_AndUsesItsNewSpecAndController()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Batterskull"],
            Battlefield: Enumerable.Repeat("Wastes", 5).ToArray()), new Seat());
        var equipment = (Permanent)table.In(table.Alice, ZoneType.Hand, "Batterskull");
        var replacedMoves = new List<CardMovedEvent>();
        table.Facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (IsGerm(move.Card)) replacedMoves.Add(move);
        });
        var choices = 0;
        table.YesNoAnswer = true;
        table.Observe = prompt =>
        {
            if (!prompt.ExpectedKinds.Contains(nameof(ChooseYesNoCommand))) return;
            Assert.Empty(replacedMoves);
            Assert.Null(equipment.AttachedTo);
            choices++;
        };
        var applications = 0;
        table.Facade.Game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (_, _) => true, (_, _) => throw new InvalidOperationException("Creation must await its replacement."),
            async (intent, _, ctx) =>
            {
                applications++;
                var yes = await ctx.Decisions.MayAsync(intent.Controller, ctx.Game, "Change the token?",
                    BotIntent.None, null, ctx.Ct);
                Assert.True(yes);
                return intent with { Spec = intent.Spec with { Named = "Changed Germ", Power = 2, Toughness = 3 },
                    Controller = table.Bob };
            }, oneShot: true));

        await table.RunAsync(table.InMain(() => LiveTable.Cast(equipment)));

        Assert.Empty(table.Problems);
        Assert.Equal(1, choices);
        Assert.Equal(1, applications);
        var changed = Assert.IsType<Creature>(Assert.Single(replacedMoves).Card);
        Assert.Same(table.Bob, changed.Owner);
        Assert.Equal("Changed Germ", changed.Name);
        Assert.Equal((2, 3), (changed.BasePower, changed.BaseToughness));
        AssertAttached(equipment, changed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IneligibleEntrant_PreservesThePreviousHost(bool redirect)
    {
        using var game = new TestGame();
        var moves = game.Record<CardMovedEvent>();
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var equipment = (Permanent)await game.EnterAsync(game.Alice, "Batterskull");
        equipment.AttachTo(host);
        if (redirect)
        {
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (intent, _) => intent.ToZone == ZoneType.Battlefield && IsGerm(intent.Card),
                (intent, _) => intent with { ToZone = ZoneType.Exile }, oneShot: true));
        }
        else
        {
            game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
                (_, _) => true, (intent, _) => intent with
                {
                    Spec = intent.Spec with { Abilities = (_, _) => [new ProtectionAbility("artifacts")] },
                }, oneShot: true));
        }

        await game.ResolveAsync();

        AssertAttached(equipment, host);
        if (redirect)
        {
            Assert.Empty(GermEntries(moves));
            Assert.Single(moves, move => IsGerm(move.Card) && move.ToZone == ZoneType.Exile);
        }
        else
        {
            AssertGermDeath(moves, Assert.Single(GermEntries(moves)).Card);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SimultaneousEntries_EachEquipmentFiresOnceWithNoLookBackForArrivals(bool reverse)
    {
        using var game = new TestGame();
        var moves = game.Record<CardMovedEvent>();
        var lord = (Permanent)game.Place(game.Alice, "Wastes");
        game.Services.Effects.Register(PtEffects.Lord(lord, (CardSubtype?)null));
        var observer = new Creature("Observer", "", 1, 1) { Owner = game.Alice, Controller = game.Alice };
        var departures = 0;
        var arrivals = 0;
        observer.AddAbility(new TriggeredAbility(observer, game.Alice,
            Triggers.OnLeavesBattlefield((move, _) => ReferenceEquals(move.Card, observer)),
            effects: [new Effect("Observe departure", () => departures++)], activeZones: [ZoneType.Battlefield]));
        observer.AddAbility(new TriggeredAbility(observer, game.Alice,
            Triggers.AfterZoneChange((move, _) => move.ToZone == ZoneType.Battlefield),
            effects: [new Effect("Observe arrival", () => arrivals++)], activeZones: [ZoneType.Battlefield]));
        game.Place(game.Alice, observer);
        var husk = (Permanent)game.Place(game.Alice, "Flayer Husk", ZoneType.Hand);
        var skull = (Permanent)game.Place(game.Alice, "Batterskull", ZoneType.Hand);
        var first = reverse ? skull : husk;
        var second = reverse ? husk : skull;

        await game.Services.Zones.MoveCardsToAsync(
            [new(first, ZoneType.Battlefield, game.Alice), new(observer, ZoneType.Exile), new(second, ZoneType.Battlefield, game.Alice)],
            Context(game));
        Assert.Equal(3, game.Services.Triggers.PendingCount);
        Assert.Empty(GermEntries(moves));
        await game.ResolveAsync();

        Assert.Equal(1, departures);
        Assert.Equal(0, arrivals);
        var germs = GermEntries(moves);
        Assert.Equal(2, germs.Length);
        AssertAttached(husk, Assert.IsAssignableFrom<Permanent>(husk.AttachedTo));
        AssertAttached(skull, Assert.IsAssignableFrom<Permanent>(skull.AttachedTo));
        Assert.NotSame(husk.AttachedTo, skull.AttachedTo);
        Assert.All(germs, move => Assert.Contains(move.Card, new[] { husk.AttachedTo, skull.AttachedTo }));
    }

    [Fact]
    public async Task TokenCopy_TriggersForItsOwnEntryAndAttachesItself()
    {
        using var game = new TestGame();
        var moves = game.Record<CardMovedEvent>();
        var original = (Permanent)await game.EnterAsync(game.Alice, "Batterskull");
        await game.ResolveAsync();
        var originalBearer = (Permanent)Assert.Single(GermEntries(moves)).Card;
        AssertAttached(original, originalBearer);

        var copy = Assert.Single(await TokenFactory.CreateCopiesAsync(original, game.Alice, Context(game)));
        Assert.Null(copy.AttachedTo);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        var copyBearer = (Permanent)Assert.Single(GermEntries(moves), move => move.Card != originalBearer).Card;
        AssertAttached(copy, copyBearer);
        AssertAttached(original, originalBearer);
    }

    [Fact]
    public async Task GrantedSecondInstance_FiresSeparatelyAndMovesTheEquipment()
    {
        using var game = new TestGame();
        var moves = game.Record<CardMovedEvent>();
        var equipment = (Permanent)game.Game.CreateCard(game.Alice, "Batterskull");
        equipment.AddAbility(EquipmentEntry.Build(equipment, game.Alice,
            EquipmentEntry.LivingWeapon, EquipmentEntry.PhyrexianGerm));

        await game.EnterAsync(game.Alice, equipment);
        Assert.Equal(2, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        var germs = GermEntries(moves);
        Assert.Equal(2, germs.Length);
        AssertAttached(equipment, (Permanent)germs[1].Card);
        AssertGermDeath(moves, germs[0].Card);
    }

    private static ResolutionContext Context(TestGame game) => new(game.Alice, null, game.Context(), []);

    private static Task<bool> StackWaiting(TestGame game) => game.Services.Triggers.PutPendingTriggersOnStackAsync(
        game.Alice, game.Players.ToDictionary(player => player, player => (Majik.Core.Players.Agents.IPlayerAgent)game.Script(player)),
        game.Context());

    internal static CardMovedEvent[] GermEntries(IEnumerable<CardMovedEvent> moves) =>
        moves.Where(move => IsGerm(move.Card) && move.ToZone == ZoneType.Battlefield).ToArray();

    private static void AssertGermDeath(List<CardMovedEvent> moves, ICard germ) =>
        Assert.Single(moves, move => ReferenceEquals(move.Card, germ)
            && move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Graveyard);

    private static bool IsGerm(ICard card) =>
        card is Permanent { IsToken: true } && card.HasSubtype(CardSubtype.Germ);

    internal static void AssertGerm(Creature germ)
    {
        Assert.Equal("Phyrexian Germ Token", germ.Name);
        Assert.True(germ.HasSubtype(CardSubtype.Phyrexian));
        Assert.Equal((0, 0), (germ.BasePower, germ.BaseToughness));
        Assert.Equal([Majik.Core.ValueObjects.ManaColor.Black], CardColors.GetColors(germ));
    }

    internal static void AssertAttached(Permanent equipment, Permanent bearer)
    {
        Assert.Same(bearer, equipment.AttachedTo);
        Assert.Contains(equipment, bearer.Attachments);
    }
}
