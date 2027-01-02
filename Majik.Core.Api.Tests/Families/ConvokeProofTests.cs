using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using Spell = Majik.Core.Spells.Spell;
using Table = Majik.Core.Api.Tests.NodePilot.Table;

namespace Majik.Core.Api.Tests.Families;

public sealed class ConvokeProof : WholeLineProof<ConvokeKeywordFamily>
{
    private const string Name = "Convoke proof creature";
    private const string WhitePayer = "Savannah Lions";
    private const string GenericPayer = "Memnite";

    protected override CardEntity Host(LineReading node) => new() { Name = Name, TypeLine = "Creature" };

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Game.Place(scene.You, WhitePayer);
        scene.Game.Place(scene.You, GenericPayer);
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        if (node.Parameters != "convoke")
        {
            await TotalCostKeywordsInAGameTests.PlayFixtureAsync(node, scene, omitLine, Name, Family);
            return;
        }
        var definition = CardDefinition.Creature(Name, "{1}{W}", 2, 2);
        if (!omitLine)
            foreach (var ability in Family.Define(node)!.Value)
                definition.WithAbility(ability);
        await CastFixture(scene.Game, definition.Build(), succeeds: !omitLine);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        after[0].Battlefield.Should().Contain(Name, "the {1}{W} creature resolves with no mana (CR 702.51a)");

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "" };
        yield return node with { Parameters = node.Parameters + "{1}" };
        yield return node with { Parameters = node.Parameters + ";unknown" };
    }

    internal static async Task MissingWhite()
    {
        using var game = new TestGame();
        game.Place(game.Alice, GenericPayer);
        game.Place(game.Alice, GenericPayer);
        await CastFixture(game, CardDefinition.Creature(Name, "{1}{W}", 2, 2).WithKeyword("Convoke").Build(), succeeds: false);
    }

    private static async Task CastFixture(TestGame game, CardDefinition definition, bool succeeds)
    {
        var caster = game.Alice;
        var payers = caster.Zones.Battlefield.GetCards().OfType<Permanent>().ToArray();
        var card = game.Place(caster, DefinitionBuild.Build(definition, caster), ZoneType.Hand);
        var taps = game.Record<PermanentTappedEvent>();
        game.Script(caster).QueueChoice(options =>
        {
            options.Should().BeEquivalentTo(payers);
            return succeeds ? options : [options[0]];
        });

        (await game.CastAsync(caster, card)).Should().Be(succeeds);
        caster.ManaPool.IsEmpty.Should().BeTrue();
        if (!succeeds)
        {
            card.Zone.Should().Be(ZoneType.Hand);
            game.Services.Stack.GetAll().Should().BeEmpty();
            taps.Should().BeEmpty();
            payers.Should().OnlyContain(payer => !payer.IsTapped);
            return;
        }

        card.Zone.Should().Be(ZoneType.Stack);
        var spell = game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle(s => s.Card == card).Subject;
        spell.TotalManaSpentThisCast.Should().Be(0);
        taps.Select(tap => tap.Permanent).Should().BeEquivalentTo(payers);
        payers.Should().OnlyContain(payer => payer.IsTapped);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Battlefield);
    }
}

[Trait("Category", "Guard")]
[CatalogOwner(typeof(ConvokeKeywordFamily))]
[PlaysFamily("convoke")]
public sealed class ConvokeProofTests(ITestOutputHelper output)
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(async name =>
    {
        await CastByName(name, Variant.Plain);
        var cost = ManaCost.Parse(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost!);
        if (cost.HybridResolutions()[0] is { } price && price.TotalValue > price.PlainGeneric + price.Colorless)
            await CastByName(name, Variant.Plain, coloredPip: true);
        await CastByName(name, Variant.Plain, fullMana: true);
    });

    private const string FamilyId = "line.convoke";
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("convoke");

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Cards() => Family.Cards();

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public async Task BaselineAndMutations_ExerciseEveryPrintedReading()
    {
        var proof = ProofRunner.For(new ConvokeProof());
        proof.PoolReadings.OfType<LineReading>().Select(reading => reading.Parameters).Should()
            .Contain(["assist", "convoke", "delve", "improvise"]);
        foreach (var reading in proof.PoolReadings)
        {
            await proof.Baseline(reading);
            (await proof.KillsLineRemoval(reading)).Should().BeTrue();
            var mutants = proof.Mutations(reading);
            foreach (var mutant in mutants)
                (await proof.Kills(reading, mutant)).Should().BeTrue($"{mutant} changes the reading");
            output.WriteLine($"Baseline: {mutants.Count} reading mutants and the omitted line killed");
        }
        await ConvokeProof.MissingWhite();
    }

    [ReleaseCardTheory]
    [MemberData(nameof(Cards))]
    [Trait("ReleaseCohortFiltered", "check")]
    public async Task EveryClaimedCard_PaysWithTheChosenObjectsOrHelper(string name)
    {
        await CastByName(name, Variant.Plain);
        if (Family.LinesOf(name).All(line => line.Parameters == "convoke")) return;
        using var fourSeats = Table.SeatAtLeast(4);
        await CastByName(name, Variant.Plain);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task ControlChange_EveryClaimedCard() => Sweep(Variant.ControlChange);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task Copy_EveryClaimedCard() => Sweep(Variant.Copy);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task ThreeSeats_EveryClaimedCard() => Sweep(Variant.ThreeSeats);

    private Task Sweep(Variant variant) =>
        new ConvokeProof().Sweep("", variant, (card, cell) => CastByName(card, cell), output,
            (card, cell) => CastByName(card, cell, omitLine: true));

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.TotalCostPayment, "Ledev Guardian", "Convoke")]
    public async Task APrintedMarkerIsEnforcedAndAnUnmarkedCardCannotConvoke()
    {
        await CastByName("Ledev Guardian", Variant.Plain);
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var payer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "{1}");
        StateSnapshotter.SplitKeywords(card).Enforced.Should().NotContain("Convoke");
        KeywordEnforcement.EnforcedBy(card, "Convoke").Should().BeNull();
        (await game.CastAsync(game.Alice, card)).Should().BeFalse();
        payer.IsTapped.Should().BeFalse();
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public async Task CarolConvokesOnAlicesTurn()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var target = (Permanent)game.Place(game.Bob, "Memnite");
        var (spell, payer) = await GatherCourage(game, game.Carol, target);
        game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle(s => s.Card == spell && s.Controller == game.Carol);
        await game.ResolveAsync();
        payer.IsTapped.Should().BeTrue();
        target.GetEffectivePower().Should().Be(3);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement)]
    public async Task RestInPeaceReplacesTheMoveAfterConvokeIsPaid()
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var target = (Permanent)game.Place(game.Bob, "Memnite");
        var (spell, payer) = await GatherCourage(game, game.Alice, target);
        await game.ResolveAsync();
        spell.Zone.Should().Be(ZoneType.Exile);
        payer.IsTapped.Should().BeTrue();
        target.GetEffectivePower().Should().Be(3);
    }

    [Theory]
    [InlineData("leave")]
    [InlineData("blink")]
    [InlineData("controller")]
    [InlineData("color")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public async Task ThePaidSpellKeepsItsPaymentAfterItsPayerChanges(string change)
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, "Memnite");
        var (spell, payer) = await GatherCourage(game, game.Alice, target);
        var oldObject = payer.ZoneChangeCount;
        switch (change)
        {
            case "leave":
                ScenarioKit.Leave(game, payer, ZoneType.Exile);
                break;
            case "blink":
                await ScenarioKit.Cast(game, game.Alice, "Ephemerate", "W", payer);
                break;
            case "controller":
                game.Services.Effects.Register(ControlEffects.Gain(payer, game.Bob));
                payer.Controller.Should().Be(game.Bob);
                break;
            case "color":
                game.Services.Effects.Register(ColorEffects.BecomesColors(payer, [ManaColor.White]));
                break;
        }
        await game.ResolveAsync();
        if (change is "leave" or "blink") payer.ZoneChangeCount.Should().BeGreaterThan(oldObject);
        payer.Zone.Should().Be(change == "leave" ? ZoneType.Exile : ZoneType.Battlefield);
        if (change != "leave") payer.IsTapped.Should().Be(change != "blink");
        spell.Zone.Should().Be(ZoneType.Graveyard);
        target.GetEffectivePower().Should().Be(3);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public async Task ReverberateCopiesAConvokedSpellWithoutPayingAgain()
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, "Memnite");
        var spare = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var taps = game.Record<PermanentTappedEvent>();
        var casts = game.Record<SpellCastEvent>();
        var (spell, payer) = await GatherCourage(game, game.Alice, target);
        var original = game.Services.Stack.GetAll().Single();
        await ScenarioKit.Cast(game, game.Bob, ScenarioKit.SpellCopier, "RR", original);
        game.Script(game.Bob).QueueTargets([target]);
        await game.ResolveAsync();

        casts.Should().HaveCount(2, "only Gather Courage and Reverberate were cast (CR 707.10)");
        taps.Select(tap => tap.Permanent).Should().Equal(payer);
        spare.IsTapped.Should().BeFalse();
        target.GetEffectivePower().Should().Be(5);
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task CounteringAConvokedSpellLeavesItsCostPaid()
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, "Memnite");
        var (spell, payer) = await GatherCourage(game, game.Alice, target);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", game.Services.Stack.GetAll().Single());
        await game.ResolveAsync();

        payer.IsTapped.Should().BeTrue();
        spell.Zone.Should().Be(ZoneType.Graveyard);
        target.GetEffectivePower().Should().Be(1);
    }

    [Fact]
    public async Task AngelOfSalvationUsesFlashAndConvokeFromItsCompoundLine()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob, StepStateType.Upkeep);
        var angel = game.Place(game.Alice, "Angel of Salvation", ZoneType.Hand);
        var payer = (Permanent)game.Place(game.Alice, "Savannah Lions");
        game.AddMana(game.Alice, "{6}{W}");
        game.Script(game.Alice).QueueChoice(options =>
        {
            options.Should().ContainSingle().Which.Should().BeSameAs(payer);
            return [payer];
        });
        (await game.CastAsync(game.Alice, angel)).Should().BeTrue();
        angel.Zone.Should().Be(ZoneType.Stack);
        payer.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task DelveAndConvokeEachPayTheirPartOfAHybridTotal()
    {
        using var game = new TestGame();
        var caster = game.Alice;
        var spell = DefinitionBuild.Build(CardDefinition.Creature("Hybrid creature", "{5}{B/G}{B/G}", 2, 2)
            .WithKeyword("Convoke").WithKeyword("Delve").Build(), caster);
        game.Place(caster, spell, ZoneType.Hand);
        var black = (Permanent)game.Place(caster, "Vampire Lacerator");
        var green = (Permanent)game.Place(caster, "Grizzly Bears");
        var fuel = Enumerable.Range(0, 5).Select(_ => game.Place(caster, "Forest", ZoneType.Graveyard)).ToArray();
        game.Script(caster).QueueChoice(options =>
        {
            options.Should().BeEquivalentTo(fuel);
            return options;
        });
        game.Script(caster).QueueChoice(options =>
        {
            options.Should().BeEquivalentTo(new[] { black, green });
            return options;
        });
        (await game.CastAsync(caster, spell)).Should().BeTrue();
        fuel.Should().OnlyContain(card => card.Zone == ZoneType.Exile);
        (black.IsTapped, green.IsTapped).Should().Be((true, true));
        caster.ManaPool.IsEmpty.Should().BeTrue();
        await game.ResolveAsync();
        spell.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ATopOfLibraryPermissionUsesConvokeAtThePrintedPrice()
    {
        using var game = new TestGame();
        var caster = game.Alice;
        var card = game.Place(caster, "Gather Courage", ZoneType.Library);
        var payer = (Permanent)game.Place(caster, "Grizzly Bears");
        var target = (Permanent)game.Place(game.Bob, "Memnite");
        var grant = new object();
        ZonePlayPermissions.Add(grant, caster, LibraryTopPlayPermissions.Permission(TopPlayFilter.Any));
        KeywordLines.Offer(game, caster).CastableCardIds.Should().Contain(card.InstanceId);
        ZonePlayPermissions.Remove(grant);
        KeywordLines.Offer(game, caster).CastableCardIds.Should().NotContain(card.InstanceId);
        ZonePlayPermissions.Add(grant, caster, LibraryTopPlayPermissions.Permission(TopPlayFilter.Any));

        game.Script(caster).QueueChoice(_ => [payer]);
        (await game.CastAsync(caster, card, target)).Should().BeTrue();
        payer.IsTapped.Should().BeTrue();
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Graveyard);
        target.GetEffectivePower().Should().Be(3);
    }

    [Fact]
    public async Task TheCasterCanConvokeASpellFromAnotherPlayersExile()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears"]),
            new Seat(Graveyard: ["Gather Courage"]), new Seat(Battlefield: ["Memnite"]));
        using var facade = table.Facade;
        var card = (Card)table.In(table.Bob, ZoneType.Graveyard, "Gather Courage");
        var payer = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var target = table.In(table.Carol, ZoneType.Battlefield, "Memnite");
        facade.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Exile);
        card.GrantRuntimeExileCast(table.Alice, PermittedCastPrice.ItsManaCost);
        table.PreferTargets.Add(target.InstanceId);
        table.ChoiceAnswer = prompt =>
        {
            if (prompt.Label?.StartsWith("Convoke:", StringComparison.Ordinal) != true) return null;
            prompt.PlayerId.Should().Be(table.Alice.Id);
            prompt.ChoiceOptions.Should().ContainSingle().Which.Id.Should().Be(payer.InstanceId);
            return new ChoiceCommand(prompt.ChoiceView!.Kind, [payer.InstanceId]);
        };
        var casts = new List<SpellCastEvent>();
        facade.EventBus.Subscribe<SpellCastEvent>(casts.Add);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(card) with { CastOptionId = "exile" }));

        table.Problems.Should().BeEmpty();
        payer.IsTapped.Should().BeTrue();
        casts.Should().ContainSingle(e => e.Spell.Card == card && e.Spell.Controller == table.Alice);
        table.Bob.Zones.Graveyard.GetCards().Should().Contain(card);
    }

    private static async Task<(Card Spell, Permanent Payer)> GatherCourage(TestGame game, Player caster, Permanent target)
    {
        var payer = (Permanent)game.Place(caster, "Grizzly Bears");
        var card = game.Place(caster, "Gather Courage", ZoneType.Hand);
        game.Script(caster).QueueChoice(options =>
        {
            options.Should().Contain(payer);
            options.Should().NotContain(target);
            return [payer];
        });
        var before = Snapshot.Of(game);
        (await game.CastAsync(caster, card, target)).Should().BeTrue();
        payer.IsTapped.Should().BeTrue();
        caster.ManaPool.IsEmpty.Should().BeTrue();
        ScenarioKit.Unchanged(before, Snapshot.Of(game), [.. game.Players.Select((player, seat) => (player, seat))
            .Where(pair => pair.player != caster).Select(pair => pair.seat)]);
        return (card, payer);
    }

    internal static async Task CastByName(string name, Variant variant, bool omitLine = false, bool coloredPip = false,
        bool fullMana = false)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var caster = table.You;
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        if (variant != Variant.ThreeSeats || !LineText.IsA(row, "Instant")) game.SetTurn(caster);
        var card = game.Place(caster, name, ZoneType.Hand);
        var cost = ManaCost.Parse(row.ManaCost!);
        var reading = Family.LinesOf(name).SelectMany(line => line.Parameters.Split(';')).Distinct().ToArray();
        if (reading.Any(keyword => keyword != "convoke"))
        {
            await TotalCostKeywordsInAGameTests.PlayCardAsync(game, table, card, cost, reading, omitLine);
            return;
        }
        if (omitLine)
            card.RemoveAbility(card.Abilities.OfType<KeywordAbility>().Single(marker => marker.Keyword == "Convoke"));
        else
            StateSnapshotter.SplitKeywords(card).Enforced.Should().Contain("Convoke");

        var total = cost.WithX(1).HybridResolutions()[0];
        var rest = OnePipWithCreature(total, out var payerName, coloredPip);
        var payer = fullMana ? null : coloredPip ? (Permanent)await game.EnterAsync(caster, payerName) : table.Put(payerName);
        if (fullMana) rest = total;
        if (coloredPip) payer!.HasSummoningSickness.Should().BeTrue("CR 702.51b lets a newly arrived creature convoke");
        if (variant == Variant.ControlChange)
        {
            payer!.Owner.Should().Be(table.Owner);
            payer.Controller.Should().Be(caster);
        }
        if (variant == Variant.Copy) payer!.IsToken.Should().BeTrue();

        game.Place(table.Foe, "Hill Giant");
        game.Place(table.Foe, "Memnite");
        game.Place(table.Foe, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(caster, "Grizzly Bears", ZoneType.Graveyard);
        var countedReturn = CountedGraveyardReturn(row);
        AimAtAnAttacker(game, table, row);
        game.AddMana(caster, rest.ToBraceString());
        var taps = game.Record<PermanentTappedEvent>();
        var casts = game.Record<SpellCastEvent>();
        var before = Snapshot.Of(game);
        var script = game.Script(caster);
        var agent = new CastingAgent(script, payer, countedReturn && omitLine ? 0 : 1);
        game.SetAgent(caster, agent);
        (await game.CastAsync(caster, card)).Should().BeTrue($"{name} must cast with {rest.ToBraceString()} and {payer?.Name ?? "no convoker"}");
        game.SetAgent(caster, script);

        agent.ConvokePrompts.Should().Be(payer is null ? 0 : 1);
        card.Zone.Should().Be(ZoneType.Stack);
        caster.ManaPool.IsEmpty.Should().BeTrue();
        if (payer is null) taps.Should().BeEmpty();
        else
        {
            taps.Select(tap => tap.Permanent).Should().Equal(payer);
            payer.IsTapped.Should().BeTrue();
        }
        var original = game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle(s => s.Card == card).Subject;
        original.TotalManaSpentThisCast.Should().Be(rest.TotalValue);
        original.ChosenX.Should().Be(cost.HasX ? 1 : null);
        if (variant == Variant.ThreeSeats) ScenarioKit.Unchanged(before, Snapshot.Of(game), 0, 1);
        if (variant == Variant.Copy)
        {
            using var scope = game.Game.EnterScope();
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, table.Foe);
            game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle(s => s.IsCopy && s.Controller == table.Foe);
            taps.Select(tap => tap.Permanent).Should().Equal(payer!);
        }
        casts.Should().ContainSingle(cast => cast.Spell.Card == card);
        casts.Should().ContainSingle("a spell copy is not cast (CR 707.10)");
    }

    internal static bool CountedGraveyardReturn(CardEntity row)
    {
        var family = FamilyRegistry.Reader<GraveyardReturnSpellFamily>();
        return PrintedLines.Of(row).Any(line => family.Read(row, line.RecordText) is { } reading
            && family.DefineSpell(reading) is { Targets: [{ CountIsX: true }] });
    }

    // CR 508.1k, 601.2c: a spell aimed at an attacking or blocking creature is cast while one attacks its caster.
    private static void AimAtAnAttacker(TestGame game, Table table, CardEntity row)
    {
        if (!(row.OracleText ?? "").Contains("target attacking or blocking creature", StringComparison.Ordinal)) return;
        game.SetTurn(table.Foe, StepStateType.DeclareBlockers);
        var attacker = (Permanent)game.Place(table.Foe, "Craw Wurm");
        using (game.Game.EnterScope()) LiveAttack.Declare(table.Foe, table.You, attacker);
        game.Script(table.You).QueueTargets([attacker]);
    }

    private static ManaCost OnePipWithCreature(ManaCost cost, out string creature, bool coloredPip = false)
    {
        creature = "Memnite";
        if (!coloredPip && cost.PlainGeneric > 0) return cost.WithGeneric(cost.Generic - 1);
        if (cost.White > 0)
        {
            creature = "Savannah Lions";
            return cost.WithPlainPips(cost.PlainGeneric, cost.White - 1, cost.Blue, cost.Black, cost.Red, cost.Green);
        }
        if (cost.Blue > 0)
        {
            creature = "Merfolk Looter";
            return cost.WithPlainPips(cost.PlainGeneric, 0, cost.Blue - 1, cost.Black, cost.Red, cost.Green);
        }
        if (cost.Black > 0)
        {
            creature = "Vampire Lacerator";
            return cost.WithPlainPips(cost.PlainGeneric, 0, 0, cost.Black - 1, cost.Red, cost.Green);
        }
        if (cost.Red > 0)
        {
            creature = "Raging Goblin";
            return cost.WithPlainPips(cost.PlainGeneric, 0, 0, 0, cost.Red - 1, cost.Green);
        }
        creature = "Grizzly Bears";
        return cost.WithPlainPips(cost.PlainGeneric, 0, 0, 0, 0, cost.Green - 1);
    }

    private sealed class CastingAgent(ScriptedAgent script, Permanent? payer, int x = 1) : StubAgent, IPlayerAgent
    {
        public int ConvokePrompts { get; private set; }

        public Task<IReadOnlyList<object>> ChooseAsync(GameContext context, ChoiceRequest request, CancellationToken ct)
        {
            if (request.PaysPartOfTotal?.Kind.Keyword == "Convoke")
            {
                ConvokePrompts++;
                request.Candidates.Should().ContainSingle().Which.Should().BeSameAs(payer);
                return Task.FromResult<IReadOnlyList<object>>([payer!]);
            }
            return Task.FromResult<IReadOnlyList<object>>([.. request.Candidates.Take(request.Min)]);
        }

        public Task<IReadOnlyList<object>> ChooseTargetsAsync(GameContext context, TargetRequest request, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<object>>([.. request.LegalCandidates.Take(request.MinTargets)]);

        public Task<int> ChooseXAsync(GameContext context, ICard source, CancellationToken ct) => Task.FromResult(x);

        public Task<int> ChooseModeAsync(GameContext context, IReadOnlyList<string> modes, IReadOnlyList<BotIntent>? intents, CancellationToken ct) =>
            Task.FromResult(0);

        public Task<int> ChooseModeAmongAsync(GameContext context, IReadOnlyList<string> modes,
            IReadOnlyList<string?> unavailableReasons, IReadOnlyList<BotIntent>? intents, CancellationToken ct) =>
            Task.FromResult(BotModeChoice.Choosable(modes.Count, unavailableReasons).First());

        public Task<IReadOnlyList<int>> ChooseModesAmongAsync(GameContext context, IReadOnlyList<string> modes,
            int minModes, int maxModes, IReadOnlyList<string?> unavailableReasons, IReadOnlyList<BotIntent>? intents, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<int>>([.. BotModeChoice.Choosable(modes.Count, unavailableReasons).Take(minModes)]);

        public Task<PaymentAnswer> ChoosePaymentAsync(GameContext context, PaymentRequest request, CancellationToken ct) =>
            script.ChoosePaymentAsync(context, request, ct);
    }
}
