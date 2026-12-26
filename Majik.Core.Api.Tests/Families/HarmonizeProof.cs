using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using Spell = Majik.Core.Spells.Spell;
using Table = Majik.Core.Api.Tests.NodePilot.Table;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="HarmonizeKeywordFamily"/> (CR 702.180): a sorcery whose harmonize line is the reading is cast
/// from the graveyard with a creature of power 6 tapped. Only the generic mana the creature does not cover is paid, and the
/// card is exiled as it leaves the stack.
/// </summary>
public sealed class HarmonizeProof : WholeLineProof<HarmonizeKeywordFamily>
{
    private const string Fixture = "Harmonize Fixture";
    private const string Payer = "Craw Wurm";
    private const int PayerPower = 6;
    internal const int X = 2;

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Sorcery", Layout = "normal", ManaCost = "{U}", OracleText = Family.TryRender(node) ?? "",
    };

    public override void Arrange(LineReading node, Scene scene) => scene.Game.Place(scene.You, Payer);

    /// <summary>What is left of <paramref name="cost"/> once a creature of <paramref name="power"/> is tapped.</summary>
    internal static ManaCost Rest(ManaCost cost, int power)
    {
        var total = cost.HasX ? cost.WithX(X) : cost;
        return total.WithGeneric(Math.Max(0, total.Generic - power));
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
        var cost = ManaCost.Parse(node.Parameters);
        game.AddMana(you, Rest(cost, PayerPower).ToBraceString());
        var payer = you.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == Payer);
        game.Script(you).QueueChoice(options => [payer]);
        if (cost.HasX) game.Script(you).QueueX(X);

        (await game.ActAsync(you, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new HarmonizeAlternativeCost(cost)))).Should().Be(!omitLine);
        if (omitLine) return;
        payer.IsTapped.Should().BeTrue();
        you.ManaPool.IsEmpty.Should().BeTrue();
        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        after[0].Exile.Should().Be(before[0].Exile + 1, "the card is exiled as it leaves the stack (CR 702.180a)");
        after[0].Hand.Should().HaveCount(before[0].Hand.Count + 1);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "" };
        yield return node with { Parameters = node.Parameters + "{W}{W}{W}{W}{W}{W}{W}{W}" };
        yield return node with { Parameters = "{2}{U}{U} and a card" };
        yield return node with { Parameters = "harmonize {1}" };
    }
}

[Trait("Category", "Guard")]
[PlaysFamily(HarmonizeKeywordFamily.FamilyName)]
public sealed class HarmonizeProofTests(ITestOutputHelper output)
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => CastByName(name, Variant.Plain));

    private const string FamilyId = "line." + HarmonizeKeywordFamily.FamilyName;
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(HarmonizeKeywordFamily.FamilyName);

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Cards() => Family.Cards();

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public async Task BaselineAndMutations_ExerciseEveryPrintedReading()
    {
        var proof = ProofRunner.For(new HarmonizeProof());
        proof.PoolReadings.Should().NotBeEmpty();
        foreach (var reading in proof.PoolReadings)
        {
            await proof.Baseline(reading);
            (await proof.KillsLineRemoval(reading)).Should().BeTrue();
            var mutants = proof.Mutations(reading);
            foreach (var mutant in mutants)
                (await proof.Kills(reading, mutant)).Should().BeTrue($"{mutant} changes the reading");
            output.WriteLine($"{((LineReading)reading).Parameters}: {mutants.Count} reading mutants and the omitted line killed");
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimedCard_IsCastForItsHarmonizeCost(string name) => CastByName(name, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange_EveryClaimedCard() => Sweep(Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy_EveryClaimedCard() => Sweep(Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats_EveryClaimedCard() => Sweep(Variant.ThreeSeats);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement)]
    public async Task RestInPeaceDoesNotChangeTheExile()
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var card = game.Place(game.Alice, "Unending Whisper", ZoneType.Graveyard);
        game.Place(game.Alice, "Island", ZoneType.Library);
        game.Place(game.Alice, "Hill Giant");
        game.AddMana(game.Alice, "{U}{2}");
        game.Script(game.Alice).QueueChoice(options => options);
        (await game.ActAsync(game.Alice, Whisper(card))).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData("leave")]
    [InlineData("blink")]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public async Task TheReductionIsLockedOnceTheCreatureIsTapped(string change)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Unending Whisper", ZoneType.Graveyard);
        game.Place(game.Alice, "Island", ZoneType.Library);
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        game.AddMana(game.Alice, "{U}{2}");
        game.Script(game.Alice).QueueChoice(options => options);
        (await game.ActAsync(game.Alice, Whisper(card))).Should().BeTrue();
        if (change == "leave") ScenarioKit.Leave(game, giant, ZoneType.Exile);
        else await ScenarioKit.Cast(game, game.Alice, "Ephemerate", "W", giant);
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Exile);
        game.Alice.Zones.Hand.GetCards().Should().Contain(c => c.Name == "Island", "the spell's cost was already paid");
    }

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.CastOption, "Unending Whisper", "Harmonize")]
    public async Task APrintedCostIsEnforcedAndACardWithoutOneIsNotCastThisWay()
    {
        await CastByName("Unending Whisper", Variant.Plain);
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.AddMana(game.Alice, "{U}{U}{U}{U}{U}{U}");

        KeywordLines.Offer(game, game.Alice).CastOptions.Should().NotContain(o => o.CardInstanceId == card.InstanceId);
        (await game.ActAsync(game.Alice, Whisper(card))).Should().BeFalse();
    }

    private static PriorityAction.CastSpell Whisper(ICard card) =>
        new(card, [], AlternativeCost: new HarmonizeAlternativeCost(ManaCost.Parse("{5}{U}")));

    private Task Sweep(Variant variant) =>
        new HarmonizeProof().Sweep("", variant, (card, cell) => CastByName(card, cell), output);

    private static async Task CastByName(string name, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var caster = table.You;
        game.SetTurn(caster);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var cost = PrintedCastCostParser.Harmonize(row.OracleText)!;
        var card = (Card)game.Place(caster, name, ZoneType.Graveyard);
        StateSnapshotter.SplitKeywords(card).Enforced.Should().Contain("Harmonize");
        var payer = table.Put("Craw Wurm");
        if (variant == Variant.ControlChange) payer.Owner.Should().Be(table.Owner);
        game.Place(table.Foe, "Hill Giant");
        game.Place(caster, "Hill Giant");
        game.AddMana(caster, HarmonizeProof.Rest(cost, 6).ToBraceString());
        var taps = game.Record<PermanentTappedEvent>();
        var script = game.Script(caster);
        var agent = new CastingAgent(script, payer);
        game.SetAgent(caster, agent);
        (await game.ActAsync(caster, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new HarmonizeAlternativeCost(cost)))).Should().BeTrue($"{name} is cast for its harmonize cost");
        game.SetAgent(caster, script);

        agent.HarmonizePrompts.Should().Be(1);
        caster.ManaPool.IsEmpty.Should().BeTrue();
        taps.Select(tap => tap.Permanent).Should().Equal(payer);
        card.Zone.Should().Be(ZoneType.Stack);
        var original = game.Services.Stack.GetAll().OfType<Spell>().Should().ContainSingle(s => s.Card == card).Subject;
        if (variant == Variant.Copy)
        {
            using var scope = game.Game.EnterScope();
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, table.Foe);
        }
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Exile, "CR 702.180a");
    }

    /// <summary>Taps the payer for harmonize and takes the first legal answer to everything else.</summary>
    private sealed class CastingAgent(ScriptedAgent script, Permanent payer) : StubAgent, IPlayerAgent
    {
        public int HarmonizePrompts { get; private set; }

        public Task<IReadOnlyList<object>> ChooseAsync(GameContext context, ChoiceRequest request, CancellationToken ct)
        {
            if (request.HarmonizeAnswer is not null)
            {
                HarmonizePrompts++;
                return Task.FromResult<IReadOnlyList<object>>([payer]);
            }
            return Task.FromResult<IReadOnlyList<object>>([.. request.Candidates.Take(Math.Max(request.Min, 1))]);
        }

        public Task<IReadOnlyList<object>> ChooseTargetsAsync(GameContext context, TargetRequest request, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<object>>([.. request.LegalCandidates.Take(Math.Max(request.MinTargets, 1))]);

        public Task<int> ChooseXAsync(GameContext context, ICard source, CancellationToken ct) =>
            Task.FromResult(HarmonizeProof.X);

        public Task<IReadOnlyList<int>> ChooseDamageDivisionAsync(GameContext? context, ICard source, int totalDamage,
            IReadOnlyList<object> targets, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<int>>([totalDamage]);

        public Task<Majik.Core.Payments.PaymentAnswer> ChoosePaymentAsync(
            GameContext context, Majik.Core.Payments.PaymentRequest request, CancellationToken ct) =>
            script.ChoosePaymentAsync(context, request, ct);
    }
}
