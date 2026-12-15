using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5994 — the proof of the changeling line family (CR 702.73a) in the scenarios of line-shape proof design 4.6. A
/// characteristic is not an event, so there is no replacement scenario.
/// </summary>
[Trait("Category", "Guard")]
public sealed class ChangelingProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line.changeling";
    private const string Woodland = "Woodland Changeling";

    private static ChangelingProof Proof() => new();

    [Theory]
    [InlineData(ChangelingFamily.Printed, null)]
    [InlineData(ChangelingFamily.EveryType, "Mistform Ultimus")]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public Task Baseline_EachReading(string parameters, string? self) =>
        ProofRunner.For(Proof()).Baseline(new LineReading("changeling", parameters, self));

    [Fact]
    public void ThePool_PrintsBothReadings_AndNoOther() =>
        Proof().PoolReadings.Should().BeEquivalentTo(
        [
            new LineReading("changeling", ChangelingFamily.Printed),
            new LineReading("changeling", ChangelingFamily.EveryType, "Mistform Ultimus"),
        ]);

    // The card is built from one reading (CR 604.3a) and proved by the family's: they take the same cards.
    [Fact]
    public void TheBuild_AndTheReader_TakeTheSameCardsOfThePool()
    {
        var family = new ChangelingFamily();
        var cards = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue).ToList();
        var read = cards
            .Where(card => PrintedLines.Of(card).Any(l => l.Number > 0 && family.Read(card, l.RecordText) is not null))
            .Select(card => card.Name).ToList();

        cards.Where(ChangelingFamily.Matches).Select(card => card.Name).Should().BeEquivalentTo(read);
        output.WriteLine($"{read.Count} cards are every creature type by their own line");
    }

    [Fact]
    public void EveryShellAndNamedBuild_HasTheTypesBeforeTheGameBindsIt()
    {
        using var game = new TestGame();
        var rows = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(ChangelingFamily.Matches).ToArray();
        rows.Should().Contain(row => row.Name == "Nameless Inversion");
        foreach (var row in rows)
        {
            Changeling.IsEveryCreatureType(DeckCardShellBuilder.Build(row)).Should().BeTrue(row.Name);
            if (ImplementedCardNames.HasRealFactory(row.Name))
                Changeling.IsEveryCreatureType(NamedCardFactory.Create(row.Name, game.Alice)).Should().BeTrue(row.Name);
        }
    }

    [Fact]
    public void AFluentOrJsonDefinition_BuildsTheCharacteristicWithTheKeyword()
    {
        using var game = new TestGame();
        var definition = CardData.Definitions.CardDef.Creature("Shapeshifter", "{1}", 1, 1).WithKeyword(Changeling.Keyword);
        var card = CardData.Definitions.CardDefRuntime.Build(definition, game.Alice);
        Changeling.IsEveryCreatureType(card).Should().BeTrue();
    }

    [Fact]
    public async Task EveryReadingAndItsMutants_AreAudited()
    {
        var family = FamilyRegistry.Audited.Single(f => f.Id == FamilyId);
        var cells = FamilyRegistry.Cells.Where(c => c.Family == FamilyId).ToList();

        FamilyAudit.Cells([family], cells, FamilyRegistry.IsRealGame).Should().BeEmpty();
        (await FamilyAudit.Readings([family], cells)).Should().BeEmpty();
        (await FamilyAudit.Mutations([family])).Should().BeEmpty();
        (await FamilyAudit.LineRemovals([family])).Should().BeEmpty();
    }

    // The cards the catalog counted as unlocked by this line alone, pinned before any record was written (#5994).
    [Theory]
    [InlineData("Avian Changeling")]
    [InlineData("Changeling Sentinel")]
    [InlineData("Chitinous Graspling")]
    [InlineData("Game-Trail Changeling")]
    [InlineData("Gangly Stompling")]
    [InlineData("Impostor of the Sixth Pride")]
    [InlineData("Mischievous Sneakling")]
    [InlineData("Prideful Feastling")]
    [InlineData("Skeletal Changeling")]
    [InlineData("Universal Automaton")]
    [InlineData("Venomous Changeling")]
    [InlineData(Woodland)]
    public void ACardThisLineAloneHeldBack_IsPlayable_WithEveryLineProved(string card)
    {
        CardImplementation.IsPlayable(card, out var reason).Should().BeTrue(reason);

        var lines = CardRecords.All[card].Lines;
        lines.Should().OnlyContain(line => line.IsProved);
        lines.Should().Contain(line => line.Line == 0);
        lines.Should().ContainSingle(line => line.ProvedBy.Contains("family:changeling(changeling)"));
    }

    // The ability in words: a card with no keyword line is the same characteristic, proved as the second reading.
    [Fact]
    public void MistformUltimus_IsPlayable_AndItsLineIsTheSecondReading()
    {
        CardImplementation.IsPlayable("Mistform Ultimus", out var reason).Should().BeTrue(reason);

        var lines = CardRecords.All["Mistform Ultimus"].Lines;
        lines.Should().OnlyContain(line => line.IsProved);
        lines.Should().ContainSingle(line => line.ProvedBy.Contains("family:changeling(every-type)"));
    }

    // Recomputing the layers costs a changeling whose types are its printed subtypes what it costs the factory
    // changeling that was already built so: nothing is walked or copied for each recompute on its account.
    [Fact]
    public void ARecompute_AllocatesNoMoreForTheseChangelings_ThanForAFactoryChangeling()
    {
        static long Bytes(string name)
        {
            using var game = new TestGame();
            var alice = game.Alice;
            var bodies = Enumerable.Range(0, 20).Select(_ => (Creature)game.Place(alice, name)).ToList();
            game.Place(alice, "Elvish Archdruid");
            game.Place(alice, "Goblin King");
            using var scope = game.Game.EnterScope();
            long Recompute(int times)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < times; i++)
                {
                    game.Services.Effects.BumpGeneration();
                    foreach (var body in bodies) _ = body.Power;
                }
                return GC.GetAllocatedBytesForCurrentThread() - before;
            }
            _ = Recompute(100);
            return Recompute(1000);
        }

        var factory = Bytes("Mutable Explorer");
        var shell = Bytes(Woodland);
        output.WriteLine($"20 changelings, 1,000 recomputes: {Woodland} {shell} bytes, Mutable Explorer {factory} bytes");

        shell.Should().BeLessThanOrEqualTo(factory + factory / 50);
    }

    // ── The generated seatings ──────────────────────────────────────────

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange_EveryCard_ForAPlayerWhoDoesNotOwnIt() =>
        Proof().Sweep("", Variant.ControlChange, ChangelingInAGameTests.Plays, output);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats_EveryCard_ForTheThirdSeat() =>
        Proof().Sweep("", Variant.ThreeSeats, ChangelingInAGameTests.Plays, output);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy_EveryCard_AsACopy() =>
        Proof().Sweep("", Variant.Copy, ChangelingInAGameTests.Plays, output);

    // ── What the generated games cannot arrange ─────────────────────────

    // CR 603.10a, 400.7 — a dies trigger looks back at the permanent: a changeling that had lost its types was no
    // Goblin as it died, although the card in the graveyard is every type again.
    [Theory]
    [InlineData(false, 19)]
    [InlineData(true, 20)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public async Task LastKnownInformation_ADiesTriggerSeesTheTypesItHadAsItDied(bool lostItsTypes, int life)
    {
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        game.Place(alice, "Pashalik Mons");
        var changeling = (Permanent)game.Place(alice, Woodland);
        if (lostItsTypes)
        {
            using (game.Game.EnterScope())
                game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(changeling));
        }

        var shock = game.Place(alice, "Shock", ZoneType.Hand);
        game.AddMana(alice, "R");
        (await game.CastAsync(alice, shock, changeling)).Should().BeTrue();
        game.Script(alice).QueueTargets([bob]);
        await game.ResolveAsync();

        changeling.Zone.Should().Be(ZoneType.Graveyard);
        CurrentTypes.HasSubtype(changeling, CardSubtype.Goblin).Should().BeTrue("the card in the graveyard is every type");
        bob.LifeTotal.Should().Be(life);
    }
}
