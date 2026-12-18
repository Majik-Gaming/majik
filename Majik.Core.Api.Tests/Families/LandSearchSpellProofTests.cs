using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6517 step 2 — each claimed card of <see cref="LandSearchSpellFamily"/> cast under its controller, by a player who
/// does not own it, by the third of three seats, copied, countered and cast again, and with a replacement effect on
/// where the resolved spell goes (CR 109.5, 608.2c, 614.6, 701.23, 707.10). Only cards with a written definition are
/// claimed: the game checks the installed spell. Rampant Growth keeps its factory and the games of its own record.
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(LandSearchSpellFamily.FamilyName)]
public sealed class LandSearchSpellProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + LandSearchSpellFamily.FamilyName;
    private const string Battlefield = LandSearchSpellFamily.Battlefield;
    private const string Tapped = LandSearchSpellFamily.Tapped;
    private const string Hand = LandSearchSpellFamily.Hand;

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    private static readonly Lazy<IReadOnlySet<string>> WithDefinitions = new(() => typeof(Majik.Core.Definitions.CardDefinition)
        .Assembly.GetTypes().Select(DefinitionGenerator.CardOfGenerated).OfType<string>().ToHashSet(StringComparer.Ordinal));

    public static bool Selects(CardEntity card) => WithDefinitions.Value.Contains(card.Name);

    private static LandSearchSpellFamily Family => FamilyRegistry.Reader<LandSearchSpellFamily>();

    public static TheoryData<string> Cards() => Family.Cards();

    [Theory]
    [MemberData(nameof(Cards))]
    public Task EveryClaimSearchesAsItResolves(string name) => Plays(name, Variant.Plain);

    public static TheoryData<LineReading> Readings()
    {
        var readings = new TheoryData<LineReading>();
        foreach (var reading in new LandSearchSpellProof().PoolReadings) readings.Add(reading);
        return readings;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Battlefield)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Tapped)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = Hand)]
    public Task Baseline_EveryReadingSearchesAsTheSorceryResolves(LineReading reading) =>
        ProofRunner.For(new LandSearchSpellProof()).Baseline(reading);

    // The line removed from the fixture leaves a sorcery with no spell, which the engine refuses to cast and reports.
    [Fact]
    [ExpectsContainedFault]
    public async Task EveryReadingAndItsMutants_AreAudited()
    {
        var family = FamilyRegistry.Audited.Single(f => f.Id == FamilyId);
        var cells = FamilyRegistry.Cells.Where(c => c.Family == FamilyId).ToList();
        output.WriteLine($"{family.Proof!.Cases.Count} readings");

        FamilyAudit.Cells([family], cells, FamilyRegistry.IsRealGame).Should().BeEmpty();
        (await FamilyAudit.Readings([family], cells)).Should().BeEmpty();
        (await FamilyAudit.Mutations([family])).Should().BeEmpty();
        (await FamilyAudit.LineRemovals([family])).Should().BeEmpty();
    }

    [Theory]
    [InlineData(Battlefield)]
    [InlineData(Tapped)]
    [InlineData(Hand)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Battlefield)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Tapped)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Hand)]
    public Task ControlChange_TheCasterSearchesTheirOwnLibrary(string partition) => Sweep(partition, Variant.ControlChange);

    [Theory]
    [InlineData(Battlefield)]
    [InlineData(Tapped)]
    [InlineData(Hand)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Battlefield)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Tapped)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Hand)]
    public Task ThreeSeats_OnlyTheThirdSeatSearches(string partition) => Sweep(partition, Variant.ThreeSeats);

    [Theory]
    [InlineData(Battlefield)]
    [InlineData(Tapped)]
    [InlineData(Hand)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Battlefield)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Tapped)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = Hand)]
    public Task Copy_TheCopySearchesForItsController(string partition) => Sweep(partition, Variant.Copy);

    [Theory]
    [InlineData(Battlefield)]
    [InlineData(Tapped)]
    [InlineData(Hand)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Battlefield)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Tapped)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Hand)]
    public Task LastKnownInformation_ACounteredSpellSearchesNothing_AndTheNewObjectSearchesOnce(string partition) =>
        new LandSearchSpellProof().Sweep(partition, Variant.Plain, CounteredThenCastAgain, output);

    // CR 614.6, 608.2n: Rest in Peace exiles the spell as it finishes; the spell resolved and its search was done.
    [Theory]
    [InlineData(Battlefield)]
    [InlineData(Tapped)]
    [InlineData(Hand)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Battlefield)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Tapped)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = Hand)]
    public Task Replacement_AnExiledSpellStillSearched(string partition) =>
        new LandSearchSpellProof().Sweep(partition, Variant.Plain,
            (name, variant) => Plays(name, variant, replacement: ScenarioKit.GraveyardReplacement), output);

    private Task Sweep(string partition, Variant variant) =>
        new LandSearchSpellProof().Sweep(partition, variant, (name, cell) => Plays(name, cell), output);

    private static (CardEntity Row, LineReading Reading) Printed(string name)
    {
        var printed = Family.LinesOf(name).Should().ContainSingle($"{name} prints the line once").Which;
        return (EmbeddedCardRepository.Shared.GetByName(name)!, printed.Reading);
    }

    private static async Task Plays(string name, Variant variant, string? replacement = null)
    {
        var (row, reading) = Printed(name);
        using var game = Table.New(variant);
        var table = Table.Of(game);
        var (you, owner) = (table.You, table.Owner);
        if (replacement is not null) await ScenarioKit.PutReplacement(game, table.Foe, replacement);
        var mana = SpellLines.Mana(row.ManaCost);
        foreach (var player in game.Players) LandSearchSpellProof.Stock(game, player);
        // A sorcery is cast in its caster's own main phase; in the copy scenario the owner casts and you copy.
        game.SetTurn(variant == Variant.Copy ? owner : you);

        if (variant == Variant.Copy)
        {
            await CopyPlays(game, you, owner, name, mana, reading);
            return;
        }

        Card spell;
        if (!ReferenceEquals(owner, you))
        {
            // CR 108.3, 109.5: another player's card, cast from where it may be, is a spell its caster controls.
            spell = game.Place(owner, name, ZoneType.Exile);
            ExilePlayPermission.Grant(spell, you, PermittedCastPrice.ItsManaCost);
            await LandSearchSpellProof.Resolve(game, you, reading, async () =>
            {
                game.AddMana(you, mana);
                var way = PlayPermissions.Casts(you, game.Players, game.Alice, 1).Single(w => w.Card == spell).Cost;
                (await game.ActAsync(you, new PriorityAction.CastSpell(spell, [], AlternativeCost: way))).Should().BeTrue();
            });
        }
        else
        {
            spell = game.Place(you, name, ZoneType.Hand);
            await LandSearchSpellProof.Resolve(game, you, reading, async () =>
            {
                game.AddMana(you, mana);
                (await game.CastAsync(you, spell)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(spell)?.Reason})");
            });
        }

        spell.Definition!.Faces[0].Spell.Should().Be(Family.DefineSpell(reading));
        spell.Zone.Should().Be(replacement is null ? ZoneType.Graveyard : ZoneType.Exile);
        owner.Zones.GetZone(spell.Zone).GetCards().Should().Contain(spell);
    }

    // CR 707.10 — the copy resolves first and searches its controller's library; then the original searches its caster's.
    private static async Task CopyPlays(TestGame game, Player you, Player owner, string name, string mana, LineReading reading)
    {
        var libraries = game.Players.ToDictionary(p => p, p => p.Zones.Library.GetCards().Select(c => c.Name).ToList());
        var picked = new Dictionary<Player, List<ICard>>();
        foreach (var player in new[] { you, owner })
            LandSearchActivationProof.TakeTheFirst(game, player, LandSearchSpellProof.Count(reading), picked[player] = []);
        var shuffled = game.Record<LibraryShuffledEvent>();

        await ScenarioKit.CastAndCopy(game, owner, you, name, mana);

        shuffled.Select(e => e.Player).Should().Equal([you, owner]);
        foreach (var player in new[] { you, owner })
            LandSearchSpellProof.Judge(reading, player, libraries[player],
                [.. game.Script(player).LibraryPicksSeen.Select(p => p.Candidates)], picked[player]);
    }

    // CR 701.6a, 400.7: the countered spell searches and shuffles nothing; the card cast again is a new spell.
    private static async Task CounteredThenCastAgain(string name, Variant variant)
    {
        _ = variant;
        var (row, reading) = Printed(name);
        using var game = Table.New(Variant.Plain);
        var (you, foe) = (game.Alice, game.Bob);
        var mana = SpellLines.Mana(row.ManaCost);
        foreach (var player in game.Players) LandSearchSpellProof.Stock(game, player);
        var shuffled = game.Record<LibraryShuffledEvent>();
        var library = you.Zones.Library.GetCards().ToArray();

        var spell = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, mana);
        (await game.CastAsync(you, spell)).Should().BeTrue();
        await ScenarioKit.Cast(game, foe, "Counterspell", "UU", game.Services.Stack.GetAll().Single());
        await game.ResolveAsync();

        shuffled.Should().BeEmpty("a countered spell does none of its instructions (CR 701.6a)");
        you.Zones.Library.GetCards().Should().Equal(library);
        game.Script(you).LibraryPicksSeen.Should().BeEmpty();
        spell.Zone.Should().Be(ZoneType.Graveyard);

        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, you);
        await LandSearchSpellProof.Resolve(game, you, reading, async () =>
        {
            game.AddMana(you, mana);
            (await game.CastAsync(you, spell)).Should().BeTrue("the new object is cast as a new spell");
        });
    }
}
