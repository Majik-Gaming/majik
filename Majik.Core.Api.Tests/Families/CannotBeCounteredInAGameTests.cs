using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "This spell can't be countered." (CR 101.2, 113.6g): every card the family claims is cast, then its controller and an
/// opponent counter it with a counterspell, the opponent with "counter unless its controller pays", and, where it
/// targets, ward answers too; it resolves all the same.
/// </summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(SpellCannotBeCounteredFamily.FamilyName)]
public sealed class ThisSpellCannotBeCounteredInAGameTests(ITestOutputHelper output)
{
    private const string FamilyId = "line." + SpellCannotBeCounteredFamily.FamilyName;

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayCard(name, Variant.Plain));

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    private static SpellCannotBeCounteredFamily Family => FamilyRegistry.Reader<SpellCannotBeCounteredFamily>();

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimedSpellResolvesThroughEveryCounter(string name) => PlayCard(name, Variant.Plain);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimedSpellResolvesThroughEveryCounterAtFourSeats(string name) => AtFourSeats(name);

    // The control of the games above: the same counters and ward do counter a spell without the line.
    [Theory]
    [InlineData("Shock")]
    [InlineData("Grizzly Bears")]
    public async Task ASpellWithoutTheLineIsCountered(string name)
    {
        using var game = Table.New(Variant.Plain);
        var table = Table.Of(game);
        var (you, foe) = (table.You, table.Foe);
        var card = game.Place(you, name, ZoneType.Hand);
        var spell = await CannotBeCounteredGames.Cast(game, you, card, name == "Shock" ? "R" : "1G",
            name == "Shock" ? [CannotBeCounteredGames.Ward(game, foe, CannotBeCounteredGames.Warded[0])] : []);

        (await CannotBeCounteredGames.CounterEveryWay(game, you, foe, spell)).Should().BeTrue();
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 702.21a: ward alone, with nothing to pay it with: it counters Shock, and it cannot counter Abrupt Decay.
    [Theory]
    [InlineData("Shock", "R", true)]
    [InlineData("Abrupt Decay", "BG", false)]
    public async Task WardAlone(string name, string mana, bool counteredByWard)
    {
        using var game = Table.New(Variant.Plain);
        var table = Table.Of(game);
        var (you, foe) = (table.You, table.Foe);
        var guard = CannotBeCounteredGames.Ward(game, foe, CannotBeCounteredGames.Warded[0]);
        var countered = game.Record<SpellCounteredEvent>();
        var spell = await CannotBeCounteredGames.Cast(game, you, game.Place(you, name, ZoneType.Hand), mana, guard);

        await game.ResolveAsync();

        countered.Should().HaveCount(counteredByWard ? 1 : 0);
        guard.Zone.Should().Be(counteredByWard ? ZoneType.Battlefield : ZoneType.Graveyard);
    }

    private static async Task AtFourSeats(string name)
    {
        using var floor = Table.SeatAtLeast(4);
        await PlayCard(name, Variant.Plain);
    }

    private static async Task PlayCard(string name, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var (you, foe) = (table.You, table.Foe);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        game.SetTurn(you);
        var card = game.Place(you, name, ZoneType.Hand);
        // CR 707.5, 704.5f: a copy spell needs its donor to survive after it resolves.
        if (card.Definition?.Faces is [var face, ..] && face.Abilities.OfType<EntersAsCopyDef>().Any())
            game.Place(you, "Grizzly Bears");
        var spellCard = LineText.IsA(row, "Instant") || LineText.IsA(row, "Sorcery");
        object[] targets = [];
        // The one target of each shape the family's spells ask for: a warded permanent, or a spell to counter.
        if (spellCard && row.OracleText!.Contains("target", StringComparison.Ordinal))
        {
            var text = row.OracleText;
            if (text.Contains("Counter target", StringComparison.Ordinal))
                targets = [await CannotBeCounteredGames.Cast(game, foe, game.Place(foe, "Opt", ZoneType.Hand), "U")];
            else
                targets = [CannotBeCounteredGames.Ward(game, foe,
                    text.Contains("flying", StringComparison.Ordinal) || text.Contains("white or blue", StringComparison.Ordinal) ? CannotBeCounteredGames.Warded[1]
                    : text.Contains("artifact or land", StringComparison.Ordinal) ? CannotBeCounteredGames.Warded[2]
                    : CannotBeCounteredGames.Warded[0])];
        }

        game.AddMana(you, "WWWWWUUUUUBBBBBRRRRRGGGGGCCCCCCCCCC");
        if (row.ManaCost?.Contains("{X}", StringComparison.Ordinal) == true) game.Script(you).QueueX(2);
        (await game.CastAsync(you, card, targets)).Should().BeTrue($"{name} is cast");
        var spell = (Majik.Core.Spells.Spell)game.Services.Stack.Top!;
        spell.Card.Should().BeSameAs(card);
        if (variant == Variant.Copy)
        {
            // CR 707.10 — the copy of the spell has the ability too.
            using (game.Game.EnterScope()) Majik.Core.Services.SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell);
            var copy = (Majik.Core.Spells.Spell)game.Services.Stack.Top!;
            (await CannotBeCounteredGames.CounterEveryWay(game, you, foe, copy)).Should().BeFalse($"a copy of {name}");
            return;
        }

        (await CannotBeCounteredGames.CounterEveryWay(game, you, foe, spell)).Should().BeFalse(name);
        card.Zone.Should().Be(spellCard ? ZoneType.Graveyard : ZoneType.Battlefield, $"{name} resolved");
    }

    [Theory]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    [MemberData(nameof(Readings))]
    public Task Baseline_TheSpellResolves(LineReading reading) =>
        ProofRunner.For(new ThisSpellCannotBeCounteredProof()).Baseline(reading);

    public static TheoryData<LineReading> Readings()
    {
        var readings = new TheoryData<LineReading>();
        foreach (var reading in new ThisSpellCannotBeCounteredProof().PoolReadings) readings.Add(reading);
        return readings;
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats_EveryCard() =>
        new ThisSpellCannotBeCounteredProof().Sweep("", Variant.ThreeSeats, PlayCard, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy_EveryCardsSpellCopied() =>
        new ThisSpellCannotBeCounteredProof().Sweep("", Variant.Copy, PlayCard, output);
}
