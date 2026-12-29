using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Stack;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games play each claimed card under its controller, at three seats, as a token copy and after the source has left
/// (CR 109.5, 113.7a, 707.2). The baseline plays every distinct cost and count. Each sibling line of a card needs its own proof
/// before the card is playable.
/// </summary>
/// <remarks>
/// The boundary games cover competing dredges, simultaneous removal of the source, and when the draw and discard triggers
/// go on the stack (CR 121.6, 113.7a, 400.7, 603.2, 603.3). The replay games compare the saved choice and subsequent event
/// identities. The fork taken before payment and the live game choose opposite discards. At three seats, the games trace a
/// bystander's deferred concession during dredge (#5009) and the retiring and rebuilding of the discard offer at its own
/// checkpoint (CR 104.3a, 800.4a).
/// </remarks>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[CatalogOwner(typeof(ActivatedLootFamily), "family:activated-loot", "row:041a11aff117", "row:8637575a3fa5",
    "row:3497041cf3d3", "row:9568d632362c", "row:4fd41b8e1234")]
[PlaysFamily(ActivatedLootFamily.FamilyName)]
public sealed class ActivatedLootProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + ActivatedLootFamily.FamilyName;
    private const string One = ActivatedLootFamily.One;
    private const string Two = ActivatedLootFamily.Two;
    private const string Reflexive = ActivatedLootFamily.Reflexive;
    internal const string OneDraw = "Erratic Visionary";
    internal const string TwoDraws = "Emmessi Tome";
    internal const string Imp = "Stinkweed Imp";

    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new ActivatedLootProofTests(new NoOutput()).EveryClaimPlaysTheActualPrintedActivation(name));

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    private static ActivatedLootFamily Family => FamilyRegistry.Reader<ActivatedLootFamily>();

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimPlaysTheActualPrintedActivation(string name) => PlayCard(name, Variant.Plain);

    [Fact]
    public void EveryOwnedLineAndCitationRoundTrips()
    {
        var lines = FamilyCards.PoolLines().SelectMany(c => c.Lines.Select(line =>
            (c.Card, Line: line, Reading: Family.Read(c.Card, line.RecordText)))).Where(l => l.Reading is not null).ToArray();
        lines.Should().HaveCount(52);
        lines.Count(l => ActivatedLootFamily.PartitionOf(l.Reading!) == Two).Should().Be(4);
        foreach (var (card, line, reading) in lines)
        {
            Family.TryRender(reading!).Should().Be(line.RecordText, card.Name);
            Family.Uncite(Family.Cite(reading!), card).Should().Be(reading, card.Name);
        }

        Family.Claims().Should().Contain(c => c.Item1.Card == "Agna Qel'a" && c.Item1.Line == 3);
        foreach (var verdict in CardPlayability.RefusedIn(lines.Select(l => l.Card.Name), EmbeddedCardRepository.Shared))
            output.WriteLine($"{verdict.Name}: {verdict.Reason}");
        CardPlayability.RefusedIn(["Likeness Looter"], EmbeddedCardRepository.Shared).Should().ContainSingle();
        // Three discards are the joined activations' to prove.
        lines.Should().NotContain(l => l.Card.Name == "Bazaar of Baghdad");
    }

    public static TheoryData<LineReading> Readings()
    {
        var readings = new TheoryData<LineReading>();
        foreach (var reading in new ActivatedLootProof().PoolReadings) readings.Add(reading);
        return readings;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Two)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Reflexive)]
    public Task Baseline_EveryReadCostAndCountResolvesInOrder(LineReading reading) =>
        ProofRunner.For(new ActivatedLootProof()).Baseline(reading);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(One)]
    [InlineData(Two)]
    [InlineData(Reflexive)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Reflexive)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Two)]
    public Task ControlChange_TheControllerAndNotTheOwnerPaysAndLoots(string partition) =>
        new ActivatedLootProof().Sweep(partition, Variant.ControlChange, (name, variant) => PlayCard(name, variant), output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(One)]
    [InlineData(Two)]
    [InlineData(Reflexive)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Reflexive)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Two)]
    public Task ThreeSeats_OnlyTheThirdSeatPaysAndLoots(string partition) =>
        new ActivatedLootProof().Sweep(partition, Variant.ThreeSeats, (name, variant) => PlayCard(name, variant), output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(One)]
    [InlineData(Two)]
    [InlineData(Reflexive)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Reflexive)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Two)]
    public Task Copy_AControllerPaysAndLootsWithTheirOwnToken(string partition) =>
        new ActivatedLootProof().Sweep(partition, Variant.Copy, (name, variant) => PlayCard(name, variant), output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(One)]
    [InlineData(Two)]
    [InlineData(Reflexive)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Reflexive)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Two)]
    public Task LastKnownInformation_TheAbilityRemainsAfterTheSourceLeaves(string partition) =>
        new ActivatedLootProof().Sweep(partition, Variant.ControlChange, (name, variant) => PlayCard(name, variant, leave: true), output);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Reflexive)]
    public Task Replacement_AnExiledDiscardStillFires() =>
        new DiscardReflexiveInAGameTests().TheDiscardAndTheTriggerHaveIndependentRules("exiled");

    [Theory]
    [InlineData(OneDraw, "{1}{U}", 1, true)]
    [InlineData(OneDraw, "{1}{U}", 1, false)]
    [InlineData(TwoDraws, "{5}", 2, true)]
    [InlineData(TwoDraws, "{5}", 2, false)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = One)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Two)]
    public async Task Replacement_DredgeFinishesBeforeTheDiscard(string name, string mana, int count, bool dredge)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library));
        var source = (Permanent)game.Place(game.Alice, name);
        var imp = game.Place(game.Alice, Imp, ZoneType.Graveyard);
        for (var offer = 0; offer < (dredge ? 1 : count); offer++)
            game.Script(game.Alice).QueueYesNo(dredge);
        if (dredge) game.Script(game.Alice).QueueFromHand(imp);
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        var top = game.Alice.Zones.Library.GetCards().ToArray();
        if (!dredge && count == 2) game.Script(game.Alice).QueueFromHand(top[0]);
        Pay(game, game.Alice, mana);
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();
        await game.ResolveAsync();
        drawn.Select(e => e.Card).Should().Equal(dredge ? top.Skip(5).Take(count - 1) : top.Take(count));
        discarded.Should().ContainSingle().Which.Card.Should().BeSameAs(dredge ? imp : top[0]);
        game.Alice.Zones.Library.GetCards().Should().Equal(top.Skip(count + (dredge ? 4 : 0)));
    }

    [Theory]
    [InlineData(OneDraw, "{1}{U}", 1, false)]
    [InlineData(OneDraw, "{1}{U}", 1, true)]
    [InlineData("Jalum Tome", "{2}", 1, true)]
    [InlineData("Merfolk Looter", "", 1, true)]
    [InlineData(TwoDraws, "{5}", 2, true)]
    public Task PaysFirstThenMayDiscardTheOldOrNewestCard(string name, string mana, int count, bool newest) =>
        Play(name, mana, tap: true, count, newest);

    [Fact]
    public async Task ManaOnlyLootCanResolveTwiceFromATappedSource()
    {
        // Harrier Strix's entry line needs its own proof. Isolate its printed activation here.
        var card = EmbeddedCardRepository.Shared.GetByName("Harrier Strix")!;
        var reading = PrintedLines.Of(card).Select(l => Family.Read(card, l.RecordText)).OfType<LineReading>()
            .Should().ContainSingle().Which;
        var (mana, tap, count) = ActivatedLootProof.Parameters(reading);
        tap.Should().BeFalse();
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library));
        var definition = CardDefinition.Artifact("Loot Fixture", "{0}").WithAbility(Family.Define(reading)!.Value.Single());
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        Majik.Core.Primitives.Fx.Tap(source, game.Alice);
        var old = game.Place(game.Alice, "Memnite", ZoneType.Hand);
        var drawn = game.Alice.Zones.Library.GetCards().Take(2).ToArray();
        var discarded = game.Record<DiscardedEvent>();
        count.Should().Be(1);
        foreach (var cardToDiscard in drawn)
        {
            Pay(game, game.Alice, mana);
            (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();
            game.Script(game.Alice).QueueFromHand(cardToDiscard);
        }
        game.Services.Stack.Count.Should().Be(2);
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();

        source.IsTapped.Should().BeTrue();
        game.Alice.Zones.Hand.GetCards().Should().Equal(old);
        discarded.Select(e => e.Card).Should().Equal(drawn);
        discarded[0].Together.Should().NotBeSameAs(discarded[1].Together);
    }

    private static async Task Play(string name, string mana, bool tap, int count, bool newest)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library));
        var source = (Permanent)game.Place(game.Alice, name);
        await Play(game, game.Alice, source, mana, tap, count, newest);
    }

    private static async Task PlayCard(string name, Variant variant, bool leave = false)
    {
        var printed = Family.LinesOf(name).Should().ContainSingle().Which;
        var (mana, tap, count) = ActivatedLootProof.Parameters(printed.Reading);
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var source = table.Put(name);
        Ability(source).Label.Should().Be(printed.Text);
        var reflexive = ActivatedLootProof.ReflexiveOf(printed.Reading);
        await Play(game, table.You, source, mana, tap, count, newest: reflexive is null, leave, reflexive);
    }

    internal static async Task Play(TestGame game, Player you, Permanent source, string mana, bool tap, int count, bool newest,
        bool leave = false, EffectDef.WhenYouDo? reflexive = null)
    {
        var ability = Ability(source);
        ability.TargetRequests.Should().BeEmpty();
        var wasTapped = source.IsTapped;
        var reward = reflexive?.Then.Effect;
        var oldName = reward switch
        {
            EffectDef.RestrictCombat => "Grizzly Bears",
            EffectDef.MillTarget => "Colossal Dreadmaw",
            null => "Memnite",
            _ => "Shock",
        };
        var old = game.Place(you, oldName, ZoneType.Hand);
        object? target = reward switch
        {
            EffectDef.PutCounters => game.Place(you, "Sol Ring"),
            EffectDef.RestrictCombat => game.Place(you, "Hill Giant"),
            EffectDef.MillTarget => game.Players.First(player => player != you),
            _ => null,
        };
        if (target is not null) game.Script(you).QueueTargets([target]);
        source.ClearSummoningSickness();
        var library = you.Zones.Library.GetCards().ToArray();
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        var others = game.Players.Where(player => player != you)
            .Select(player => (Player: player, Hand: player.Zones.Hand.GetCards().ToArray(), Library: player.Zones.Library.GetCards().ToArray())).ToArray();
        var selected = newest ? library[count - 1] : old;
        game.Script(you).QueueFromHand(options =>
        {
            options.Should().BeEquivalentTo([old, .. library.Take(count)]);
            drawn.Select(e => e.Card).Should().Equal(library.Take(count));
            return selected;
        });

        Pay(game, you, mana);
        (await game.ActivateAsync(you, ability)).Should().BeTrue();
        source.IsTapped.Should().Be(tap || wasTapped);
        you.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("")));
        game.Services.Stack.GetAll().Should().ContainSingle();
        you.Zones.Hand.GetCards().Should().Equal(old);
        drawn.Should().BeEmpty();
        discarded.Should().BeEmpty();

        if (leave) game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        var discard = discarded.Should().ContainSingle().Which;
        discard.Player.Should().BeSameAs(you);
        discard.Card.Should().BeSameAs(selected);
        discard.WasCost.Should().BeFalse();
        discard.Together.Discards.Should().Equal(discard);
        drawn.Last().Timestamp.Should().BeBefore(discard.Timestamp);
        you.Zones.Hand.GetCards().Should().Equal(new[] { old }.Concat(library.Take(count)).Where(card => card != selected));
        you.Zones.Library.GetCards().Should().Equal(library.Skip(count));
        var choice = decisions.Entries.Select(e => e.Decision).Where(d => d.Context.Reason == DecisionReason.FromHand)
            .Should().ContainSingle().Which.Should().BeOfType<ChooseOne<ICard>>().Which;
        choice.For.Should().BeSameAs(you);
        choice.Optional.Should().BeFalse();
        switch (reward)
        {
            case EffectDef.PutCounters put:
                ((Permanent)target!).Counters.Count(put.Counter).Should().Be(put.Count);
                break;
            case EffectDef.RestrictCombat:
                game.Services.Effects.HasRestriction((Permanent)target!, CombatRestriction.CannotBeBlocked).Should().BeTrue();
                break;
        }
        foreach (var other in others)
        {
            other.Player.Zones.Hand.GetCards().Should().Equal(other.Hand);
            other.Player.Zones.Library.GetCards().Should().Equal(other.Library.Skip(other.Player == target ? 6 : 0));
        }
    }

    internal static ActivatedAbility Ability(Permanent source) => source.Abilities.OfType<ActivatedAbility>()
        .Where(a => a.Definition is ActivatedAbilityDef frame && ActivatedLoot.Of(frame) != null).Should().ContainSingle().Which;

    internal static void Pay(TestGame game, Player player, string mana)
    {
        if (mana == "{S}") game.Place(player, "Snow-Covered Island");
        else game.AddMana(player, mana);
    }
}
