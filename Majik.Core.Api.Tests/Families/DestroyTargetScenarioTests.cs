using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Services;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The shared spell and sacrifice-activation cells. The named-card tests still play each claimed printed line.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class DestroyTargetScenarioTests(ITestOutputHelper output)
{
    private const string FamilyId = "line.destroy-target";
    private const string Spell = DestroyTargetFamily.SpellPartition;
    private const string Sacrifice = DestroyTargetFamily.SacrificePartition;

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        var family = DestroyTargetLinesInAGameTests.Family;
        foreach (var citation in new DestroyTargetProof().PoolReadings.Select(family.Cite).Distinct(StringComparer.Ordinal))
            data.Add(citation);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Spell)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Sacrifice)]
    public Task Baseline_EachReadingUsesExactlyItsPrintedTargets(string citation) =>
        ProofRunner.For(new DestroyTargetProof()).Baseline(
            Assert.IsType<LineReading>(DestroyTargetLinesInAGameTests.Family.Uncite(citation)));

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Spell)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Sacrifice)]
    public Task AStolenTargetGoesToItsOwnersGraveyard() => Sweep(Scenario.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Spell)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Sacrifice)]
    public Task TheThirdSeatDestroysOnlyTheChosenPermanent() => Sweep(Scenario.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Spell)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Sacrifice)]
    public Task ACopyDestroysFirstAndTheOriginalHasNoTarget() => Sweep(Scenario.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Spell)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Sacrifice)]
    public Task ATargetThatReturnedIsANewObject() => Sweep(Scenario.LastKnownInformation);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Spell)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Sacrifice)]
    public Task RestInPeaceExilesTheDestroyedPermanentInstead() => Sweep(Scenario.Replacement);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AProvedDestroyLineStillRequiresProofOfItsOtherParagraphs(int seats)
    {
        var pool = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn(["Wilt", "Violent Impact", "Cathar Commando", "Ancient Grudge", "Nettle Guard"], pool, seats)
            .Should().BeEmpty();
        string[] incomplete = ["Krosan Grip"];
        CardPlayability.RefusedIn(incomplete, pool, seats).Select(refusal => refusal.Name).Should().BeEquivalentTo(incomplete);
    }

    private async Task Sweep(Scenario scenario)
    {
        var proof = new DestroyTargetProof();
        foreach (var partition in new[] { Spell, Sacrifice })
            await proof.Sweep(partition, Variant.Plain, (name, _) => Play(name, partition, scenario), output);
    }

    private static async Task Play(string name, string partition, Scenario scenario)
    {
        foreach (var line in DestroyTargetLinesInAGameTests.Family.LinesOf(name)
            .Where(line => DestroyTargetFamily.PartitionOf(line.Reading) == partition))
            await Play(line, scenario);
    }

    private static async Task Play(FoundLine line, Scenario scenario)
    {
        var name = line.Card;
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var printed = PrintedLines.Of(row).Single(printed => printed.Number == line.Line);
        var face = line.Reading.FuseFace ? FaceCast.Printing(row, printed) : null;
        var activation = DestroyTargetProof.IsActivation(line.Reading);
        var kind = activation ? "artifact" : DestroyTargetLinesInAGameTests.Kinds(printed.Text["Destroy target ".Length..^1])![0];
        // A card that draws after destroying needs cards to draw, at whichever seat resolves it.
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, scenario == Scenario.ThreeSeats ? seat : null);
        var you = scenario == Scenario.ThreeSeats ? game.Carol : game.Alice;
        if (!activation && CascadeKeywordProofTests.ReadsCascade(row)) CascadeKeywordProofTests.DeclineOffers(game.Script(you));
        // A sorcery needs its caster's main phase (CR 307.1). An instant or activation can use another seat's turn.
        var instant = face is not null ? face.TypeLine == "Instant" : LineText.IsA(row, "Instant");
        game.SetTurn(activation || instant ? game.Bob : you);
        var replacement = scenario == Scenario.Replacement;
        if (replacement)
        {
            await game.EnterAsync(game.Bob, "Rest in Peace");
            await game.ResolveAsync();
        }

        var victim = await DestroyTargetLinesInAGameTests.Arrive(game, game.Bob, DestroyTargetLinesInAGameTests.Example[kind]);
        var bystander = game.Place(game.Alice, "Wastes");
        var sourceOwner = activation && scenario == Scenario.ControlChange ? game.Bob : you;
        var source = game.Place(sourceOwner, name, activation ? ZoneType.Battlefield : ZoneType.Hand);
        if (sourceOwner != you) ((Permanent)source).ChangeController(you);
        var ownerGraveyard = game.Bob.Zones.Graveyard;
        var oldTarget = victim.Ref;
        var moves = game.Record<CardMovedEvent>();
        var sacrifices = game.Record<PermanentSacrificedEvent>();

        var payment = activation ? null : ScenarioKit.SupplyPrintedCastCosts(game, you, row);
        if (face is not null) game.AddMana(you, FaceCast.PoolMana(face.ManaCost));
        var cast = face is not null ? await face.CastAsync(game, you, source, victim)
            : await DestroyTargetProof.Use(game, you, source, victim, activation);
        cast.Should().BeTrue(printed.RecordText);
        if (payment is not null) payment.Zone.Should().Be(replacement ? ZoneType.Exile : ZoneType.Graveyard);
        victim.Zone.Should().Be(ZoneType.Battlefield);
        switch (scenario)
        {
            case Scenario.ControlChange:
                victim.ChangeController(you);
                break;
            case Scenario.LastKnownInformation:
                game.Leave(victim, ZoneType.Exile);
                if (kind != "battle") game.Enter(game.Bob, victim);
                victim.Ref.Should().NotBe(oldTarget);
                moves.Clear();
                break;
            case Scenario.Copy:
                var stack = game.Services.Stack;
                using (game.Game.EnterScope())
                {
                    if (activation) OntoTheStack.CopyActivation(stack, (StackActivation)stack.Top!, game.Bob, game.Services.EventBus);
                    else SpellCopier.PushCopyOfTopSpell(stack, stack.Top!, game.Bob);
                    stack.Top!.Controller.Should().BeSameAs(game.Bob);
                    await game.Services.Resolver.ResolveTopAsync(stack, game.Script, game.Context(game.Bob));
                }
                victim.Zone.Should().Be(ZoneType.Graveyard);
                stack.GetAll().Should().ContainSingle("only the copy has resolved");
                break;
        }

        await game.ResolveAsync();
        var terminal = replacement ? ZoneType.Exile : ZoneType.Graveyard;
        source.Zone.Should().Be(terminal);
        if (activation) sacrifices.Should().ContainSingle().Which.SacrificingPlayer.Should().BeSameAs(you);
        if (scenario == Scenario.LastKnownInformation)
        {
            victim.Zone.Should().Be(kind == "battle" ? ZoneType.Exile : ZoneType.Battlefield);
            moves.Should().NotContain(move => ReferenceEquals(move.Card, victim));
        }
        else
        {
            victim.Zone.Should().Be(terminal);
            moves.Should().ContainSingle(move => ReferenceEquals(move.Card, victim) && move.ToZone == terminal);
            if (!replacement) ownerGraveyard.CardsView.Should().Contain(victim);
        }
        bystander.Zone.Should().Be(ZoneType.Battlefield);
        // CR 608.2c: a revolt rider pays whoever resolved the spell that destroyed a permanent of theirs.
        var rider = scenario switch { Scenario.ControlChange => you, Scenario.Copy => game.Bob, _ => null };
        foreach (var player in game.Players)
            player.LifeTotal.Should().Be(20 + (player == rider ? DestroyTargetLinesInAGameTests.RevoltLife(row) : 0));
        game.Services.Stack.GetAll().Should().BeEmpty();
    }
}
