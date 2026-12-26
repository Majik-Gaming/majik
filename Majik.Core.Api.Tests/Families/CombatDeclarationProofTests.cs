using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using static Majik.Core.Api.Tests.Families.AllAbleBlockersInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class CombatDeclarationProof : WholeLineProof<CombatDeclarationFamily>
{
    protected override CardEntity Host(LineReading node) => new()
    {
        Name = string.Equals(node.Self, "this creature", StringComparison.OrdinalIgnoreCase) ? "Fixture Elf" : node.Self!,
        TypeLine = "Creature — Elf",
    };

    public override void Arrange(LineReading node, Scene scene) { }

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var definition = CardDefinition.Creature(Host(node).Name, "{G}", 1, 1);
        if (!omitLine)
            foreach (var ability in Family.Define(node)!) definition.WithAbility(ability);
        var card = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        scene.Facts["card"] = card;
        if (node.Parameters != "all-able") return Task.CompletedTask;
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var request = Request(game, game.Bob, card);
        scene.Facts["maximum"] = request.RequirementsToObey;
        scene.Facts["omission"] = request.Check(BlockPlan.None);
        scene.Facts["declaration"] = request.Check(Block(card, bears));
        scene.Facts["repaired"] = request.Repair(BlockPlan.None).Blockers;
        scene.Facts["bears"] = bears;
        return Task.CompletedTask;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        if (node.Parameters != "all-able")
        {
            CompanionDeclarationTests.CheckRestriction(scene.Game, (Permanent)scene.Facts["card"]!,
                scene.Game.Alice, scene.Game.Bob, node.Parameters == "cant-attack-or-block-alone");
            return;
        }

        Assert.Equal(1, scene.Facts["maximum"]);
        Assert.NotNull(scene.Facts["omission"]);
        Assert.Null(scene.Facts["declaration"]);
        var repaired = Assert.IsAssignableFrom<IReadOnlyList<BlockerDeclaration>>(scene.Facts["repaired"]);
        Assert.Equal(new BlockerDeclaration((Permanent)scene.Facts["bears"]!, (Permanent)scene.Facts["card"]!),
            Assert.Single(repaired));
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node) =>
        [node with { Parameters = node.Parameters switch
        {
            "cant-block-alone" => "cant-attack-or-block-alone",
            "cant-attack-or-block-alone" => "cant-block-alone",
            _ => "walls",
        } }];
}

[Trait("Category", "Guard")]
public sealed class CombatDeclarationProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + CombatDeclarationFamily.FamilyName;
    private const string Sentence = "All creatures able to block this creature do so.";
    private const string Citation = "family:combat-declaration(all-able)";
    private static readonly CombatDeclarationFamily Family = new();

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public async Task Baseline_TheDefinitionRequiresTheBlock()
    {
        var proof = new CombatDeclarationProof();
        var runner = ProofRunner.For(proof);
        var readings = proof.PoolReadings.ToArray();
        Assert.Equal(3, readings.Length);
        foreach (var reading in readings)
            await runner.Baseline(reading);

        var block = Assert.Single(readings, reading => reading.Parameters == "cant-block-alone");
        var combined = Assert.Single(readings, reading => reading.Parameters == "cant-attack-or-block-alone");
        Assert.True(await runner.KillsLineRemoval(block));
        Assert.True(await runner.KillsLineRemoval(combined));
        Assert.True(await runner.Kills(block, combined));
        Assert.True(await runner.Kills(combined, block));
        Assert.True(await runner.Kills(combined, combined with { Parameters = "cant-attack-alone" }));
    }

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task ThePrintedCardRequiresTheBlock(string name) => Plays(name, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange() => Sweep(Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats() => Sweep(Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy() => Sweep(Variant.Copy);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public void LastKnownInformation() => new AllAbleBlockersInAGameTests().ACreatureThatLeavesAndReturnsHasOneRequirementAgain();

    private Task Sweep(Variant variant) =>
        new CombatDeclarationProof().Sweep("", variant, (card, cell) => Plays(card, cell), output,
            (card, cell) => Plays(card, cell, omitLine: true));

    private static Task Plays(string name, Variant variant, bool omitLine = false)
    {
        using var game = Table.New(variant);
        var table = Table.Of(game);
        var card = table.Put(name);
        var shape = Assert.Single(Family.LinesOf(name)).Parameters;
        if (shape != "all-able")
        {
            if (omitLine) FamilyAudit.RemoveKeyword(game, card, CombatDeclarationRules.CantBlockAloneKeyword);
            CompanionDeclarationTests.CheckRestriction(game, card, table.You, table.Foe,
                shape == "cant-attack-or-block-alone");
            return Task.CompletedTask;
        }

        if (omitLine) FamilyAudit.RemoveKeyword(game, card, CombatAbilities.AllAbleBlockers);
        else Assert.Single(card.Abilities.OfType<KeywordAbility>(), a => a.Keyword == CombatAbilities.AllAbleBlockers);
        var bears = Put(game, table.Foe, "Grizzly Bears");
        var bystanding = table.Bystanders.Select(p => Put(game, p, "Grizzly Bears")).ToArray();
        var request = Request(game, table.Foe, card);
        Assert.Equal(1, request.RequirementsToObey);
        Assert.NotNull(request.Check(BlockPlan.None));
        Assert.Null(request.Check(Block(card, bears)));
        Assert.Equal(Block(card, bears).Blockers, request.Repair(BlockPlan.None).Blockers);
        Assert.All(bystanding, other => Assert.DoesNotContain(other, request.Eligible));
        return Task.CompletedTask;
    }

    [Fact]
    public void ReaderRoundTripsExactlyTheSingleFaceCreatureLine()
    {
        var pool = FamilyCards.PoolLines();
        var hits = pool.SelectMany(row => row.Lines.Select(line => (row.Card, Reading: Family.Read(row.Card, line.RecordText))))
            .Where(hit => hit.Reading?.Parameters == "all-able").ToArray();
        Assert.Equal(
            ["Breaker of Armies", "Elvish Bard", "Golgari Decoy", "Nath's Elite", "Nessian Boar", "Ochran Assassin",
                "Prized Unicorn", "Shinen of Life's Roar", "Taunting Elf", "Treeshaker Chimera"],
            hits.Select(hit => hit.Card.Name).Order(StringComparer.Ordinal));
        var reading = Assert.Single(hits.Select(hit => hit.Reading!).Distinct());
        Assert.Equal(new LineReading(Family.Name, "all-able", Self: "this creature"), reading);
        Assert.Equal(Sentence, Family.TryRender(reading));
        Assert.Equal(Citation, Family.Cite(reading));
        Assert.Equal(reading, Family.Uncite(Citation));
        Assert.Null(Family.Uncite("family:combat-declaration(walls)"));
        Assert.Null(Family.Define(reading with { Parameters = "walls" }));
        Assert.False(KeywordNames.TryCanonical(CombatAbilities.AllAbleBlockers, out _));
        foreach (var self in new[] { "Brutus, the Loud", "Brutus" })
        {
            var text = $"All creatures able to block {self} do so.";
            var named = new CardEntity { Name = "Brutus, the Loud", TypeLine = "Legendary Creature — Ogre", OracleText = text };
            var found = Family.Read(named, text);
            Assert.Equal(self, found?.Self);
            Assert.Equal(text, Family.TryRender(found!));
        }
        Assert.Equal(reading, Family.Read(EmbeddedCardRepository.Shared.GetByName("Taunting Elf"),
            $"  {Sentence} (Reminder text.)  "));
    }

    [Theory]
    [InlineData("Creature", "All Walls able to block this creature do so.")]
    [InlineData("Creature", "All creatures with flying able to block this creature do so.")]
    [InlineData("Creature", "All creatures able to block target creature this turn do so.")]
    [InlineData("Creature", "All creatures able to block enchanted creature do so.")]
    [InlineData("Creature", "All creatures able to block equipped creature do so.")]
    [InlineData("Creature", "All creatures able to block this creature this turn do so.")]
    [InlineData("Creature", "All creatures able to block this creature or enchanted creature do so.")]
    [InlineData("Creature", Sentence + " Draw a card.")]
    [InlineData("Creature", "All creatures able to block this creature do so unless their controller pays {1}.")]
    [InlineData("Creature", "Threshold — As long as there are seven or more cards in your graveyard, all creatures able to block this creature do so.")]
    [InlineData("Creature", "As long as this creature is tapped, all creatures able to block this creature do so.")]
    [InlineData("Creature", "Create a token with \"All creatures able to block this creature do so.\"")]
    [InlineData("Creature", "All creatures able to block Fixture do so!")]
    [InlineData("Creature", "All creatures able to block ~ do so.")]
    [InlineData("Enchantment", Sentence)]
    [InlineData("Creature // Creature", Sentence)]
    public void OtherSentencesAreOutsideTheFamily(string type, string text) =>
        Assert.Null(Family.Read(new CardEntity { Name = "Fixture", TypeLine = type }, text));

    [Theory]
    [InlineData("Breaker of Armies")]
    [InlineData("Taunting Elf")]
    [InlineData("Golgari Decoy")]
    public void RebindingEitherBuildRouteLeavesOneIntrinsicMarker(string name)
    {
        using var game = new TestGame();
        var card = Put(game, game.Alice, name);
        if (card.Definition is null)
            KeywordBinder.Bind(card, EmbeddedCardRepository.Shared.GetByName(name)!, game.Alice, game.Services.Effects);
        Assert.Single(card.Abilities.OfType<KeywordAbility>(), a => a.Keyword == CombatAbilities.AllAbleBlockers);
    }

    // ── What every printed line of each newly playable card does (#6312) ─────────────

    [Theory]
    [InlineData("Breaker of Armies", "Eldrazi", "{8}", 10, 8)]
    [InlineData("Elvish Bard", "Elf", "{3}{G}{G}", 2, 4)]
    [InlineData("Golgari Decoy", "Elf", "{3}{G}", 2, 2)]
    [InlineData("Ochran Assassin", "Elf", "{1}{B}{G}", 1, 1)]
    [InlineData("Prized Unicorn", "Unicorn", "{3}{G}", 2, 2)]
    [InlineData("Taunting Elf", "Elf", "{G}", 0, 1)]
    [InlineData("Treeshaker Chimera", "Chimera", "{5}{G}{G}", 8, 5)]
    public void TheBuiltCardHasItsPrintedCharacteristicsAndOneRequirement(
        string name, string subtype, string cost, int power, int toughness)
    {
        using var game = new TestGame();
        var card = Assert.IsType<Creature>(Put(game, game.Alice, name));
        var chars = game.Services.Effects.Compute((Permanent)card);
        Assert.Contains(chars.Subtypes, s => s.ToString() == subtype);
        Assert.Equal(cost, card.ManaCost);
        Assert.Equal((power, toughness), (card.Power, card.Toughness));
        Assert.Equal(1, game.Services.Effects.CountKeywordInstances(card, CombatAbilities.AllAbleBlockers));
    }

    [Fact]
    public async Task OchranAssassinsDeathtouchAndRequirementBothWorkInCombat()
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ScenarioKit.Library), bob: new TestSeat(Deck: ScenarioKit.Library));
        var assassin = Put(game, game.Alice, "Ochran Assassin");
        assassin.ClearSummoningSickness();
        var giant = Put(game, game.Bob, "Craw Wurm");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(assassin, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(Block(assassin, giant));
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(ZoneType.Graveyard, giant.Zone);
        Assert.Equal(ZoneType.Graveyard, assassin.Zone);
    }

    [Fact]
    public async Task TreeshakerChimeraRequiresTheBlockAndDrawsThreeWhenItDies()
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ScenarioKit.Library), bob: new TestSeat(Deck: ScenarioKit.Library));
        var chimera = Put(game, game.Alice, "Treeshaker Chimera");
        chimera.ClearSummoningSickness();
        var blockers = new[] { "Craw Wurm", "Craw Wurm" }.Select(n => Put(game, game.Bob, n)).ToArray();
        var hand = game.Alice.Zones.Hand.GetCards().Count();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(chimera, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(Block(chimera, blockers));
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(ZoneType.Graveyard, chimera.Zone);
        // The turn's draw, and three from the death trigger (CR 603.6c).
        Assert.Equal(hand + 4, game.Alice.Zones.Hand.GetCards().Count());
    }

    [Fact]
    public async Task GolgariDecoyScavengesItsPowerOntoACreature()
    {
        using var game = new TestGame();
        var decoy = (Card)game.Place(game.Alice, "Golgari Decoy", ZoneType.Graveyard);
        var bears = Put(game, game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "{3}{G}{G}");
        var scavenge = decoy.Abilities.OfType<IActivatedAbility>().Single();
        await game.ActivateAsync(game.Alice, scavenge, bears);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, decoy.Zone);
        // CR 702.97a — counters equal to the Decoy's power (2).
        Assert.Equal((4, 4), (((Creature)bears).Power, ((Creature)bears).Toughness));
    }

    // ── The offer and the judge through the facade ─────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheOfferCarriesTheWeightWhenTheFlagCantSayIt(bool stacked)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Taunting Elf", "Prized Unicorn"]),
            new Seat(Battlefield: ["Grizzly Bears"]));
        using var game = table.Facade;
        var elf = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Taunting Elf");
        if (stacked) game.Game.Services.Effects.Register(AbilityEffects.Grant(elf, CombatAbilities.AllAbleBlockers));

        var queue = System.Threading.Channels.Channel.CreateUnbounded<PromptDto>();
        game.SubscribePrompts(p => queue.Writer.TryWrite(p));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(1));
        PromptDto prompt;
        while (true)
        {
            prompt = await queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (prompt.BlockOptions is not null) break;
            GameCommand next = prompt.AttackOptions is { } attack
                ? new DeclareAttackersCommand([.. attack.Select(o => new AttackerDeclarationDto(o.AttackerId, game.Bob.Id))])
                : SnapshotReplayTests.NextCommand(game, prompt);
            await game.SubmitAsync(next with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }

        var option = Assert.Single(prompt.BlockOptions!);
        var unicorn = table.In(table.Alice, ZoneType.Battlefield, "Prized Unicorn").InstanceId;
        if (stacked)
        {
            var weights = option.AttackerIds.Select((id, i) => (id, option.RequirementWeights![i]))
                .ToDictionary(x => x.id, x => x.Item2);
            Assert.Equal(2, weights[elf.InstanceId]);
            Assert.Equal(1, weights[unicorn]);
            Assert.Equal(2, prompt.RequirementsToObey);
        }
        else
        {
            Assert.Null(option.RequirementWeights);
            Assert.Equal(1, prompt.RequirementsToObey);
        }

        var bears = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears").InstanceId;
        var lower = new DeclareBlockersCommand([new(bears, unicorn)]) { PlayerId = prompt.PlayerId };
        if (stacked)
        {
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                game.SubmitAsync(lower).WaitAsync(HangGuard.Bound));
            Assert.Contains("obeys 1 of 2", refusal.Message);
        }
        await game.SubmitAsync(new DeclareBlockersCommand([new(bears, elf.InstanceId)]) { PlayerId = prompt.PlayerId })
            .WaitAsync(HangGuard.Bound);
    }

    [Fact]
    public async Task ThreeSeatsReplayTheWeightedOfferAndCommitOnlyLocalBlocks()
    {
        static LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Battlefield: ["Taunting Elf", "Prized Unicorn", "Elvish Bard"]),
                new Seat(Battlefield: ["Grizzly Bears"]), new Seat(Battlefield: ["Hill Giant"]));
            var elf = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Taunting Elf");
            table.Facade.Game.Services.Effects.Register(AbilityEffects.Grant(elf, CombatAbilities.AllAbleBlockers));
            return table;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(6261));
        var table = Position();
        using var game = table.Facade;
        var carol = game.Seats[2];
        var elf = table.In(table.Alice, ZoneType.Battlefield, "Taunting Elf").InstanceId;
        var unicorn = table.In(table.Alice, ZoneType.Battlefield, "Prized Unicorn").InstanceId;
        var bard = table.In(table.Alice, ZoneType.Battlefield, "Elvish Bard").InstanceId;
        var bear = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears").InstanceId;
        var giant = table.In(carol, ZoneType.Battlefield, "Hill Giant").InstanceId;
        table.AttackAnswer = _ => new([new(elf, table.Bob.Id), new(unicorn, table.Bob.Id), new(bard, carol.Id)]);
        table.Blocks.AddRange([(bear, elf), (giant, bard)]);
        GameSnapshot? saved = null;
        table.Observe = p =>
        {
            if (p.BlockOptions is not null && p.PlayerId == table.Bob.Id) saved = game.SaveSnapshot();
        };
        await table.RunAsync(_ => null, maxTurns: 1);
        Assert.Empty(table.Problems);
        var offers = table.Prompts.Where(p => p.BlockOptions is not null).ToArray();
        Assert.Equal([2, 1], offers.Select(p => p.RequirementsToObey));
        Assert.Equal(bard, Assert.Single(offers[1].AttackerIds!));
        Assert.Equal(new BlockerDeclarationDto(giant, bard), Assert.Single(offers[1].DefaultBlocks!));

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(6261));
        var prompts = System.Threading.Channels.Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved!, () => Position().Facade,
            onFacadeCreated: f => f.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        PromptDto prompt;
        do { prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
        while (prompt.BlockOptions is null);
        Assert.Equal(offers[0].AttackerIds, prompt.AttackerIds);
        Assert.Equal(offers[0].DefaultBlocks, prompt.DefaultBlocks);
        Assert.Equal([2, 1], Assert.Single(prompt.BlockOptions).RequirementWeights);
        var lower = new DeclareBlockersCommand([new(bear, unicorn)]) { PlayerId = prompt.PlayerId };
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => replay.SubmitAsync(lower).WaitAsync(HangGuard.Bound));
        Assert.Contains("obeys 1 of 2", refusal.Message);
        await replay.SubmitAsync(new DeclareBlockersCommand([new(bear, elf)]) { PlayerId = prompt.PlayerId })
            .WaitAsync(HangGuard.Bound);
    }

    public static TheoryData<string> Unlocks() => new()
    {
        "Breaker of Armies", "Elvish Bard", "Golgari Decoy", "Ochran Assassin", "Prized Unicorn", "Taunting Elf",
        "Treeshaker Chimera",
    };

    [Theory]
    [MemberData(nameof(Unlocks))]
    public void EveryExpectedUnlockIsPlayableWithACompleteRecord(string name)
    {
        var record = CardRecords.All[name];
        Assert.Contains(record.Lines, line => line.Line == 0 && line.IsProved);
        Assert.All(record.Lines, line => Assert.True(line.IsProved, $"{name} line {line.Line}"));
        var lure = Assert.Single(record.Lines, line => line.Text == Sentence);
        Assert.Equal(Citation, Assert.Single(lure.ProvedBy));
        Assert.Empty(CardPlayability.RefusedIn([name], EmbeddedCardRepository.Shared));
    }

    [Theory]
    [InlineData("Nath's Elite")]
    [InlineData("Nessian Boar")]
    [InlineData("Shinen of Life's Roar")]
    public void ACardWithAnUnprovedLineStaysRefused(string name) =>
        Assert.NotEmpty(CardPlayability.RefusedIn([name], EmbeddedCardRepository.Shared));
}
