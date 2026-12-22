using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The reading on a definition-built creature card (CR 702.8a): in an opponent's upkeep the game offers its cast, and a
/// creature card without flash, with the same mana, is not offered; the cast is then made and paid.
/// </summary>
public sealed class FlashProof : WholeLineProof<FlashFamily>
{
    private const string Name = "Flash proof creature";
    private const string OfferedKey = "offered";
    private const string ControlOfferedKey = "control offered";
    private const string CastKey = "cast";

    protected override CardEntity Host(LineReading node) => new() { Name = Name, TypeLine = "Creature" };

    public override void Arrange(LineReading node, Scene scene) { }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var you = scene.You;
        var definition = CardDefinition.Creature(Name, "{1}{G}", 2, 2);
        if (!omitLine)
            foreach (var ability in Family.Define(node)!.Value)
                definition.WithAbility(ability);
        game.SetTurn(game.Bob, StepStateType.Upkeep, turn: 2);
        var card = game.Place(you, DefinitionBuild.Build(definition.Build(), you), ZoneType.Hand);
        var bears = game.Place(you, FlashGame.Control, ZoneType.Hand);
        game.AddMana(you, "1G");
        var offered = KeywordLines.Offer(game, you).CastableCardIds;
        scene.Facts[OfferedKey] = offered.Contains(card.InstanceId);
        scene.Facts[ControlOfferedKey] = offered.Contains(bears.InstanceId);
        scene.Facts[CastKey] = await game.CastAsync(you, card);
        scene.Facts[Name] = card;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        scene.Facts[OfferedKey].Should().Be(true, "the game offers the cast in an opponent's upkeep (CR 702.8a)");
        scene.Facts[ControlOfferedKey].Should().Be(false, "a creature card without flash is not offered there (CR 307.1)");
        scene.Facts[CastKey].Should().Be(true);
        var card = (ICard)scene.Facts[Name]!;
        card.Zone.Should().Be(ZoneType.Stack);
        scene.You.ManaPool.IsEmpty.Should().BeTrue("{1}{G} is paid");
        // The line is the one marker and nothing else: an ability the reading adds beside it is as wrong as one it lacks.
        card.Abilities.Should().ContainSingle("the reading is one ability: the Flash marker")
            .Which.Should().BeOfType<KeywordAbility>().Which.Keyword.Should().Be("Flash");
    }

    /// <summary>The parameter the family does not read, and the two words a reading of another keyword would carry.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "" };
        yield return node with { Parameters = "that" };
        yield return node with { Parameters = "flash" };
    }
}

/// <summary>The per-card game of the flash family under every seating (line-shape proof design 4.6): the same moments
/// the family has always been played at, with the cast made by "you" at the seat the scenario gives.</summary>
internal static class FlashGame
{
    /// <summary>The creature card without flash that is refused at the same moments.</summary>
    internal const string Control = "Grizzly Bears";

    private enum Moment { OpponentsUpkeep, AboveASpell, SorceryTiming }

    internal static async Task Plays(string name, Variant variant, bool omitLine = false)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        // CR 715.4, 720.4: an adventurer card cast as itself has its front's cost.
        var cost = FaceCast.Front(row).ManaCost;
        cost.Should().NotBeNullOrEmpty();
        var mana = KeywordLines.Mana(cost);

        // The control is offered at sorcery timing, and both are, with the mana for each in the pool.
        await Offered(name, row, variant, Moment.SorceryTiming, omitLine: false, flashed: false);
        foreach (var moment in new[] { Moment.OpponentsUpkeep, Moment.AboveASpell })
        {
            await Offered(name, row, variant, moment, omitLine, flashed: true);
            await Cast(name, row, variant, moment, mana, omitLine);
            if (KeywordLines.OneShort(mana) is { } less) await Refused(name, row, variant, moment, less, "one short");
            if (WrongColor(cost!, mana) is { } wrong) await Refused(name, row, variant, moment, wrong, "of the wrong color");
        }
    }

    // Colorless mana of the same amount, when the cost needs a color (CR 107.4, 601.2f).
    private static string? WrongColor(string cost, string mana)
    {
        if (KeywordLines.Symbols(cost).All(s => int.TryParse(s, out _) || s == "X")) return null;
        var total = KeywordLines.Symbols(cost).Sum(s => int.TryParse(s, out var n) ? n : 1);
        return string.Concat(Enumerable.Repeat("C", total));
    }

    private static TestGame Arrange(Variant variant, Moment moment, out Table table)
    {
        var game = Table.New(variant, ScenarioKit.Library);
        table = Table.Of(game);
        switch (moment)
        {
            case Moment.OpponentsUpkeep:
                game.SetTurn(table.Foe, StepStateType.Upkeep, turn: 2);
                break;
            case Moment.SorceryTiming:
                game.SetTurn(table.You);
                break;
        }
        return game;
    }

    // The spell the card is cast above, cast by the same seat so that nothing but the stack differs (CR 307.1).
    private static async Task PutASpellOnTheStack(TestGame game, Table table)
    {
        var bolt = game.Place(table.You, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(table.You, "R");
        (await game.CastAsync(table.You, bolt, table.Foe)).Should().BeTrue("Lightning Bolt is cast first");
        table.You.ManaPool.IsEmpty.Should().BeTrue();
    }

    // The card, in the zone the seating puts it: your hand, or another player's exile that you may cast from (CR 108.3, 601.2a).
    private static Card Put(TestGame game, Table table, string name)
    {
        if (table.Variant != Variant.ControlChange) return (Card)game.Place(table.You, name, ZoneType.Hand);
        var card = (Card)game.Place(table.Owner, name, ZoneType.Hand);
        game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Exile);
        return card;
    }

    private static async Task Offered(string name, CardEntity row, Variant variant, Moment moment, bool omitLine, bool flashed)
    {
        using var game = Arrange(variant, moment, out var table);
        if (moment == Moment.AboveASpell) await PutASpellOnTheStack(game, table);
        var card = Place(game, table, name, omitLine);
        var control = Place(game, table, Control, omitLine: false);
        Targets(game, table, row);
        var mana = KeywordLines.Mana(FaceCast.Front(row).ManaCost);
        KeywordLines.Give(game, table.You, mana);
        game.AddMana(table.You, "1G");
        var offered = KeywordLines.Offer(game, table.You).CastableCardIds;
        var when = Describe(moment);
        offered.Should().Contain(card.InstanceId, $"{name} has flash: the game offers its cast {when} (CR 702.8a)");
        if (flashed)
            offered.Should().NotContain(control.InstanceId, $"{Control} has no flash: its cast is not offered {when}");
        else
            offered.Should().Contain(control.InstanceId, $"{Control} is offered {when}");
    }

    private static async Task Cast(string name, CardEntity row, Variant variant, Moment moment, string mana, bool omitLine)
    {
        using var game = Arrange(variant, moment, out var table);
        if (moment == Moment.AboveASpell) await PutASpellOnTheStack(game, table);
        var card = Place(game, table, name, omitLine);
        game.AddMana(table.You, mana);
        var casts = game.Record<SpellCastEvent>();
        var before = Snapshot.Of(game);
        var stack = game.Services.Stack.GetAll().Count;

        (await CastIt(game, table, card, Targets(game, table, row))).Should().BeTrue(
            $"{name} has flash: it is cast {Describe(moment)} (CR 702.8a; {CardImplementation.RefusalOf(card)?.Reason})");
        card.Zone.Should().Be(ZoneType.Stack);
        table.You.ManaPool.IsEmpty.Should().BeTrue($"{FaceCast.Front(row).ManaCost} is paid");
        game.Services.Stack.GetAll().Should().HaveCount(stack + 1);
        var spell = game.Services.Stack.GetAll().OfType<ISpell>().Should().ContainSingle(s => ReferenceEquals(s.Card, card)).Subject;
        spell.Controller.Should().Be(table.You);
        casts.Should().ContainSingle(c => ReferenceEquals(c.Spell.Card, card));

        if (variant == Variant.ThreeSeats)
            ScenarioKit.Unchanged(before, Snapshot.Of(game), game.Players.Select((p, seat) => (p, seat))
                .Where(pair => !ReferenceEquals(pair.p, table.You)).Select(pair => pair.seat).ToArray());
        if (variant == Variant.Copy)
        {
            // CR 707.10 — a copy of the spell is not cast, so it asks no timing of anyone.
            using var scope = game.Game.EnterScope();
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, (Majik.Core.Spells.Spell)spell, table.Foe);
            game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Should().ContainSingle(s => s.IsCopy && s.Controller == table.Foe);
            casts.Should().ContainSingle("a spell copy is not cast (CR 707.10)");
        }
    }

    private static async Task Refused(string name, CardEntity row, Variant variant, Moment moment, string mana, string why)
    {
        using var game = Arrange(variant, moment, out var table);
        if (moment == Moment.AboveASpell) await PutASpellOnTheStack(game, table);
        var card = Place(game, table, name, omitLine: false);
        KeywordLines.Give(game, table.You, mana);
        var cast = await CastIt(game, table, card, Targets(game, table, row));
        cast.Should().BeFalse($"{name} is {why} {Describe(moment)} (CR 601.2f-h)");
        card.Zone.Should().NotBe(ZoneType.Stack);
        game.Services.Stack.GetAll().OfType<ISpell>().Select(s => s.Card).Should().NotContain(card);
    }

    // The cast, from the exile of the card's owner under the permission when the seating is a control change (CR 601.2a).
    private static Task<bool> CastIt(TestGame game, Table table, Card card, object[] targets)
    {
        if (table.Variant != Variant.ControlChange) return game.CastAsync(table.You, card, targets);
        foreach (var target in targets) game.Script(table.You).QueueTargets([target]);
        return game.ActAsync(table.You, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new ExileCastAlternativeCost("Flash proof", card.RuntimeExileCastCost!)));
    }

    private static Card Place(TestGame game, Table table, string name, bool omitLine)
    {
        var card = Put(game, table, name);
        if (table.Variant == Variant.ControlChange) card.GrantRuntimeExileCast(table.You, PermittedCastPrice.ItsManaCost);
        if (omitLine) card.RemoveAbility(card.Abilities.OfType<KeywordAbility>().Single(marker => marker.Keyword == "Flash"));
        return card;
    }

    private static string Describe(Moment moment) => moment switch
    {
        Moment.OpponentsUpkeep => "in an opponent's upkeep",
        Moment.AboveASpell => "above a spell on the stack",
        _ => "at sorcery timing",
    };

    /// <summary>What the cast itself asks for: the creature an Aura with "Enchant creature" is cast at (CR 303.4a). The targets of
    /// what a permanent does as it enters are chosen later, when that triggers.</summary>
    private static object[] Targets(TestGame game, Table table, CardEntity row) =>
        LineText.IsA(row, "Enchantment") && row.TypeLine.Contains("Aura", StringComparison.Ordinal)
            ? [game.Place(table.You, "Hill Giant")]
            : [];
}
