using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using Table = Majik.Core.Api.Tests.NodePilot.Table;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="FlashbackKeywordFamily"/> (CR 702.34a): a sorcery whose flashback line is the reading is cast
/// from the graveyard. The whole cost is paid, mana and every other part, and the card is exiled as it leaves the stack.
/// </summary>
public sealed class FlashbackProof : WholeLineProof<FlashbackKeywordFamily>
{
    private const string Fixture = "Flashback Fixture";
    internal const int X = 2;

    public override string PartitionOf(LineReading node) => FlashbackKeywordFamily.PartitionOf(node);

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Sorcery", Layout = "normal", ManaCost = "{U}", OracleText = Family.TryRender(node) ?? "",
    };

    private static Seq<CostDef> CostsOf(LineReading node) =>
        FlashbackKeywordFamily.ReadCosts(node.Parameters, new CardEntity { Name = Fixture, TypeLine = "Sorcery", Layout = "normal" })
        ?? throw new NotSupportedException($"{node.Parameters} is no flashback cost.");

    /// <summary>The permanent a sacrificed or tapped part asks for.</summary>
    internal static string Fodder(CostDef part) => part switch
    {
        CostDef.Sacrifice { Noun: var noun } when noun.Contains("Mountain", StringComparison.Ordinal) => "Mountain",
        CostDef.Sacrifice => "Grizzly Bears",
        _ => "Savannah Lions",
    };

    /// <summary>The permanents and hand cards each part of a cost needs, one more than it takes so a choice is made.</summary>
    internal static List<Permanent> Provide(TestGame game, Player caster, Seq<CostDef> costs)
    {
        var fodder = new List<Permanent>();
        foreach (var part in costs)
        {
            var count = part switch
            {
                CostDef.Sacrifice sacrifice => sacrifice.Count,
                CostDef.TapPermanents tap => tap.Count,
                _ => 0,
            };
            for (var i = 0; i < count; i++) fodder.Add((Permanent)game.Place(caster, Fodder(part)));
            if (part is CostDef.Discard) game.Place(caster, "Grizzly Bears", ZoneType.Hand);
        }

        return fodder;
    }

    // A hybrid symbol is paid with its first color (CR 107.4e).
    internal static string Plain(string cost) => System.Text.RegularExpressions.Regex.Replace(cost, @"/[WUBRG]\}", "}");

    public override void Arrange(LineReading node, Scene scene)
    {
        var costs = CostsOf(node);
        scene.Facts["fodder"] = Provide(scene.Game, scene.You, costs);
        if (costs[0] is CostDef.Mana mana)
        {
            var cost = ManaCost.Parse(Plain(mana.Cost));
            scene.Game.AddMana(scene.You, (cost.HasX ? cost.WithX(X) : cost).ToBraceString());
        }
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var you = scene.You;
        game.SetTurn(you);
        var definition = CardDefinition.Sorcery(Fixture, "{U}");
        if (!omitLine)
            foreach (var ability in Family.Define(node)!.Value)
                definition.WithAbility(ability);
        definition.Spell(static _ => { }, new EffectDef.Draw(new QuantityDef.Fixed(1)));
        var card = game.Place(you, DefinitionBuild.Build(definition.Build(), you), ZoneType.Graveyard);
        var costs = CostsOf(node);
        var mana = costs[0] is CostDef.Mana part ? ManaCost.Parse(part.Cost) : ManaCost.Zero;
        if (mana.HasX) game.Script(you).QueueX(X);

        (await game.ActAsync(you, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new FlashbackAlternativeCost(mana)))).Should().Be(!omitLine, "{0}", node.Parameters);
        if (!omitLine) await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var you = scene.You;
        var costs = CostsOf(node);
        you.ManaPool.IsEmpty.Should().BeTrue("the mana of the cost was paid");
        you.Zones.Exile.GetCards().Should().ContainSingle(c => c.Name == Fixture,
            "a flashback spell is exiled as it leaves the stack (CR 702.34a)");
        var life = costs.OfType<CostDef.Life>().Sum(c => c.Amount);
        after[0].Life.Should().Be(before[0].Life - life);
        var fodder = (List<Permanent>)scene.Facts["fodder"]!;
        var sacrificed = costs.OfType<CostDef.Sacrifice>().Sum(c => c.Count);
        var tapped = costs.OfType<CostDef.TapPermanents>().Sum(c => c.Count);
        fodder.Count(p => p.Zone == ZoneType.Graveyard).Should().Be(sacrificed);
        fodder.Count(p => p.Zone == ZoneType.Battlefield && p.IsTapped).Should().Be(tapped);
        var discarded = costs.OfType<CostDef.Discard>().Sum(c => c.Count);
        after[0].Hand.Should().HaveCount(before[0].Hand.Count + 1 - discarded);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "" };
        yield return node with { Parameters = "{9}{9}{9}" };
        yield return node with { Parameters = node.Parameters + ", Behold three Elementals" };
        var costs = CostsOf(node);
        var changed = costs.Select(cost => cost switch
        {
            CostDef.Mana mana => new CostDef.Mana("{7}" + mana.Cost),
            CostDef.Life life => new CostDef.Life(life.Amount + 1),
            _ => cost,
        }).ToArray();
        if (FlashbackKeywordFamily.Print(new Seq<CostDef>(changed)) is { } other && other != node.Parameters)
            yield return node with { Parameters = other };
        // Each part that is not mana left out: the cost is not paid whole.
        for (var i = 0; i < costs.Count; i++)
            if (costs[i] is not CostDef.Mana && costs.Count > 1)
                yield return node with
                {
                    Parameters = FlashbackKeywordFamily.Print(new Seq<CostDef>([.. costs.Where((_, at) => at != i)]))!,
                };
    }
}

[Trait("Category", "Guard")]
[PlaysFamily(FlashbackKeywordFamily.FamilyName)]
public sealed class FlashbackProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + FlashbackKeywordFamily.FamilyName;
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(FlashbackKeywordFamily.FamilyName);

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Cards() => Family.Cards();

    /// <summary>The flashback line of a card played whole: cast from the graveyard for its flashback cost.</summary>
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => CastByName(name, Variant.Plain));

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = FlashbackKeywordFamily.ManaOnly)]
    public Task Baseline_ManaAlone() => Baseline(FlashbackKeywordFamily.ManaOnly);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = FlashbackKeywordFamily.ManaAndMore)]
    public Task Baseline_WithOtherParts() => Baseline(FlashbackKeywordFamily.ManaAndMore);

    private async Task Baseline(string partition)
    {
        var proof = ProofRunner.For(new FlashbackProof());
        var readings = proof.PoolReadings.Where(r => proof.PartitionOf(r) == partition).ToArray();
        readings.Should().NotBeEmpty();
        foreach (var reading in readings)
        {
            await proof.Baseline(reading);
            (await proof.KillsLineRemoval(reading)).Should().BeTrue();
            var mutants = proof.Mutations(reading);
            foreach (var mutant in mutants)
                (await proof.Kills(reading, mutant)).Should().BeTrue($"{mutant} changes the reading {reading}");
            output.WriteLine($"{((LineReading)reading).Parameters}: {mutants.Count} reading mutants and the omitted line killed");
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimedCard_IsCastForItsFlashbackCost(string name) => CastByName(name, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = FlashbackKeywordFamily.ManaOnly)]
    public Task ControlChange_ManaAlone() => Sweep(FlashbackKeywordFamily.ManaOnly, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = FlashbackKeywordFamily.ManaAndMore)]
    public Task ControlChange_WithOtherParts() => Sweep(FlashbackKeywordFamily.ManaAndMore, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = FlashbackKeywordFamily.ManaOnly)]
    public Task Copy_ManaAlone() => Sweep(FlashbackKeywordFamily.ManaOnly, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = FlashbackKeywordFamily.ManaAndMore)]
    public Task Copy_WithOtherParts() => Sweep(FlashbackKeywordFamily.ManaAndMore, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = FlashbackKeywordFamily.ManaOnly)]
    public Task ThreeSeats_ManaAlone() => Sweep(FlashbackKeywordFamily.ManaOnly, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = FlashbackKeywordFamily.ManaAndMore)]
    public Task ThreeSeats_WithOtherParts() => Sweep(FlashbackKeywordFamily.ManaAndMore, Variant.ThreeSeats);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = FlashbackKeywordFamily.ManaOnly)]
    public Task RestInPeace_ManaAlone() => ExiledOnceUnderAReplacement("Think Twice", "{2}{U}");

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = FlashbackKeywordFamily.ManaAndMore)]
    public Task RestInPeace_WithOtherParts() => ExiledOnceUnderAReplacement("Crippling Fatigue", "{1}{B}");

    [Theory]
    [InlineData(FlashbackKeywordFamily.ManaOnly, "leave")]
    [InlineData(FlashbackKeywordFamily.ManaAndMore, "leave")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = FlashbackKeywordFamily.ManaOnly)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = FlashbackKeywordFamily.ManaAndMore)]
    public async Task TheSpellIsExiledWhenItsTargetIsGone(string partition, string change)
    {
        using var game = new TestGame();
        var (name, cost) = partition == FlashbackKeywordFamily.ManaOnly ? ("Sylvan Might", "{2}{G}{G}") : ("Crippling Fatigue", "{1}{B}");
        var card = game.Place(game.Alice, name, ZoneType.Graveyard);
        var target = (Permanent)game.Place(game.Alice, "Hill Giant");
        game.AddMana(game.Alice, cost);
        game.Script(game.Alice).QueueTargets([target]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new FlashbackAlternativeCost(ManaCost.Parse(cost))))).Should().BeTrue();
        change.Should().Be("leave");
        ScenarioKit.Leave(game, target, ZoneType.Exile);
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Exile, "a spell whose target is gone is exiled all the same (CR 702.34a, 608.2b)");
    }

    private static async Task ExiledOnceUnderAReplacement(string name, string cost)
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var card = game.Place(game.Alice, name, ZoneType.Graveyard);
        game.Place(game.Alice, "Island", ZoneType.Library);
        var target = game.Place(game.Alice, "Hill Giant");
        game.AddMana(game.Alice, cost);
        if (name != "Think Twice") game.Script(game.Alice).QueueTargets([target]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new FlashbackAlternativeCost(ManaCost.Parse(cost))))).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Exile);
        game.Alice.Zones.Exile.GetCards().Should().ContainSingle(c => c.Name == name);
    }

    private Task Sweep(string partition, Variant variant) =>
        new FlashbackProof().Sweep(partition, variant, CastByName, output);

    private static async Task CastByName(string name, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var caster = table.You;
        game.SetTurn(caster);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var printed = FlashbackOracleParser.TryParse(row.OracleText)!;
        var card = (Card)game.Place(caster, name, ZoneType.Graveyard);

        // Something for every spell to target.
        foreach (var other in new[] { "Grizzly Bears", "Serra Angel", "Sol Ring", "Glorious Anthem", "Forest" })
            game.Place(table.Foe, other);
        game.Place(caster, "Grizzly Bears");
        game.Place(caster, "Sol Ring"); // a spell may name two permanents of its caster's
        foreach (var dead in new[] { "Craw Wurm", "Lightning Bolt", "Island" })
            game.Place(caster, dead, ZoneType.Graveyard);
        if (card.HasType(CardType.Instant))
            LiveAttack.Declare(table.Foe, caster, (Permanent)game.Place(table.Foe, "Hill Giant"));

        CounterSpellGame.Offer(game, caster, table.Foe, row.OracleText);
        var fodder = FlashbackProof.Provide(game, caster, printed.Parts);
        ScenarioKit.SupplyPrintedCastCosts(game, caster, row);
        var mana = printed.ManaCost.IsZero ? printed.ManaCost : ManaCost.Parse(FlashbackProof.Plain(printed.ManaCost.ToBraceString()));
        if (mana.HasX) mana = mana.WithX(FlashbackProof.X);
        if (!mana.IsZero) game.AddMana(caster, mana.ToBraceString());
        var life = caster.LifeTotal;
        var script = game.Script(caster);
        game.SetAgent(caster, new CastingAgent(script, fodder));
        (await game.ActAsync(caster, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new FlashbackAlternativeCost(printed.ManaCost)))).Should().BeTrue($"{name} is cast for its flashback cost");
        game.SetAgent(caster, script);

        caster.ManaPool.IsEmpty.Should().BeTrue();
        caster.LifeTotal.Should().Be(life - printed.Parts.OfType<CostDef.Life>().Sum(p => p.Amount));
        card.Zone.Should().Be(ZoneType.Stack);
        if (variant == Variant.Copy)
        {
            var original = game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single(s => s.Card == card);
            using var scope = game.Game.EnterScope();
            Majik.Core.Services.SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, table.Foe);
        }

        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Exile, "CR 702.34a");
    }

    /// <summary>Takes the first legal answer to everything, and pays a cost's permanents from the fodder.</summary>
    private sealed class CastingAgent(ScriptedAgent script, List<Permanent> fodder) : StubAgent, IPlayerAgent
    {
        public Task<IReadOnlyList<object>> ChooseAsync(GameContext context, ChoiceRequest request, CancellationToken ct)
        {
            var own = request.Candidates.Where(c => fodder.Any(f => ReferenceEquals(f, c))).ToList();
            var from = own.Count >= Math.Max(request.Min, 1) ? own : [.. request.Candidates];
            return Task.FromResult<IReadOnlyList<object>>([.. from.Take(Math.Max(request.Min, 1))]);
        }

        public Task<IReadOnlyList<object>> ChooseTargetsAsync(GameContext context, TargetRequest request, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<object>>([.. request.LegalCandidates.Take(Math.Max(request.MinTargets, 1))]);

        public Task<int> ChooseXAsync(GameContext context, ICard source, CancellationToken ct) =>
            Task.FromResult(FlashbackProof.X);

        public Task<IReadOnlyList<int>> ChooseDamageDivisionAsync(GameContext? context, ICard source, int totalDamage,
            IReadOnlyList<object> targets, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<int>>([totalDamage]);

        public Task<Majik.Core.Payments.PaymentAnswer> ChoosePaymentAsync(
            GameContext context, Majik.Core.Payments.PaymentRequest request, CancellationToken ct) =>
            script.ChoosePaymentAsync(context, request, ct);
    }
}
