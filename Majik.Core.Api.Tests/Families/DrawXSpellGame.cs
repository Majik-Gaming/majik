using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The per-card game of <see cref="InstructionSpellFamily"/>'s draw row: the card is cast by name for X and resolved in the
/// seating a scenario says. Whoever controls the spell draws X cards from the top of their own library as it resolves and
/// nobody else does (CR 107.3a, 109.5, 121.1, 121.2). A copy keeps the X of the spell (CR 707.10).
/// </summary>
internal sealed class DrawXSpellGame : SpellRowGame
{
    private const string Fixture = "Instruction Fixture";
    private const int X = 3;

    internal override string Row => "draw";

    internal override async Task PlaySpell(SpellDef? spell, Scene scene)
    {
        var (game, you) = (scene.Game, scene.You);
        var definition = CardDefinition.Instant(Fixture, "{X}");
        if (spell is not null) definition.Spell(_ => { }, spell.Effect);
        var card = game.Place(you, DefinitionBuild.Build(definition.Build(), you), ZoneType.Hand);
        game.AddMana(you, new string('C', X));
        game.Script(you).QueueX(X);
        (await game.CastAsync(you, card)).Should().BeTrue("the fixture instant is cast");
        await game.ResolveAsync();
    }

    internal override void Check(Snapshot before, Snapshot after)
    {
        after[0].Hand.Should().Equal(ScenarioKit.Library.Take(X));
        after[0].Library.Should().Be(before[0].Library - X);
        ScenarioKit.Unchanged(before, after, Enumerable.Range(1, after.Seats.Count - 1).ToArray());
    }

    internal override IEnumerable<string> OtherWords => ["draw a card", "draw X card"];

    // The printed cost with no {X}, and X generic mana for it.
    private static string Mana(CardEntity row) =>
        SpellLines.Mana(row.ManaCost).Replace("X", "", StringComparison.Ordinal) + new string('C', X);

    internal override Task PlayCard(string name, Variant variant, int seats = 2) => Plays(name, variant, seats);

    internal static Task Plays(string name, Variant variant) => Plays(name, variant, 2);

    private static async Task Plays(string name, Variant variant, int seats)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        using var game = Table.New(variant, ScenarioKit.Library, atLeast: seats);
        var table = Table.Of(game);
        var (you, owner) = (table.You, table.Owner);
        game.SetTurn(variant == Variant.Copy ? owner : you);
        var drawn = game.Record<CardDrawnEvent>();
        var libraries = game.Players.ToDictionary(p => p, p => p.Zones.Library.GetCards().ToList());

        Card spell;
        if (variant == Variant.Copy)
        {
            game.Script(owner).QueueX(X);
            await ScenarioKit.CastAndCopy(game, owner, you, name, Mana(row));
            spell = owner.Zones.Graveyard.GetCards().OfType<Card>().Should().ContainSingle(c => c.Name == name).Which;
            Expect([you, owner], drawn, libraries);
            return;
        }

        if (!ReferenceEquals(owner, you))
        {
            // CR 108.3, 109.5: another player's card is a spell its caster controls.
            spell = game.Place(owner, name, ZoneType.Exile);
            ExilePlayPermission.Grant(spell, you, PermittedCastPrice.ItsManaCost);
            game.AddMana(you, Mana(row));
            game.Script(you).QueueX(X);
            var way = PlayPermissions.Casts(you, game.Players, game.Alice, 1).Single(w => w.Card == spell).Cost;
            (await game.ActAsync(you, new PriorityAction.CastSpell(spell, [], AlternativeCost: way))).Should().BeTrue($"{name} is cast");
        }
        else
        {
            spell = game.Place(you, name, ZoneType.Hand);
            game.AddMana(you, Mana(row));
            game.Script(you).QueueX(X);
            (await game.CastAsync(you, spell)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(spell)?.Reason})");
        }

        drawn.Should().BeEmpty("a spell draws as it resolves, not as it is cast");
        await game.ResolveAsync();
        Expect([you], drawn, libraries);
        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    private static void Expect(
        IReadOnlyList<Player> drawers, IReadOnlyList<CardDrawnEvent> drawn, IReadOnlyDictionary<Player, List<ICard>> libraries) =>
        drawn.Select(d => (d.Player, d.Card)).Should().Equal(
            drawers.SelectMany(player => libraries[player].Take(X).Select(card => (player, card))),
            "each spell's controller draws X from the top of their own library (CR 109.5, 121.2)");

    /// <summary>CR 701.6a, 400.7: a countered spell draws nothing, and the card cast again draws once.</summary>
    internal static async Task CounteredThenCastAgain(string name, Variant variant)
    {
        _ = variant;
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = game.Alice;
        game.SetTurn(you);
        var drawn = game.Record<CardDrawnEvent>();
        var libraries = game.Players.ToDictionary(p => p, p => p.Zones.Library.GetCards().ToList());
        var spell = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, Mana(row));
        game.Script(you).QueueX(X);
        (await game.CastAsync(you, spell)).Should().BeTrue();
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", game.Services.Stack.GetAll().Single());
        await game.ResolveAsync();
        drawn.Should().BeEmpty("a countered spell does not resolve");

        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, you);
        game.AddMana(you, Mana(row));
        game.Script(you).QueueX(X);
        (await game.CastAsync(you, spell)).Should().BeTrue();
        await game.ResolveAsync();

        Expect([you], drawn, libraries);
    }
}
