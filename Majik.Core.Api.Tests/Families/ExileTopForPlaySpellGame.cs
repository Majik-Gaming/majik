using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The per-card game of <see cref="ExileTopForPlaySpellFamily"/>: the card is cast by name and resolved in the seating a
/// scenario says. Its controller exiles that many cards from the top of their own library as it resolves (CR 109.5, 406),
/// may play the land among them and cast a spell among them for its mana cost (CR 305.2, 601.2), and may do neither once
/// the printed duration is over (CR 514.2).
/// </summary>
internal static class ExileTopForPlaySpellGame
{
    /// <summary>The X every game of an X card announces.</summary>
    internal const int X = 3;

    private static readonly ExileTopForPlaySpellFamily Family =
        (ExileTopForPlaySpellFamily)FamilyRegistry.LineFamily(ExileTopForPlaySpellFamily.FamilyName);

    private static (CardEntity Row, EffectiveLine Line) Read(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var reading = ((WholeLineFamily)Family).LinesOf(name).Should().ContainSingle($"{name} prints the line once").Which.Reading;
        var node = (Definitions.EffectDef.ExileTopForPlay)Family.DefineSpell(reading)!.Effect;
        var count = node.Count is Definitions.QuantityDef.Fixed fixedCount ? fixedCount.Value : X;
        return (row, new EffectiveLine(count, node.Expiry, node.ReadsAnnouncedX));
    }

    private sealed record EffectiveLine(int Count, ExilePlayExpiry Expiry, bool AnnouncesX);

    private static string Mana(CardEntity row, EffectiveLine line) =>
        SpellLines.Mana(line.AnnouncesX ? row.ManaCost!.Replace("{X}", $"{{{X}}}", StringComparison.Ordinal) : row.ManaCost!);

    /// <summary>A land and then a creature on top of each library: the first two cards exiled.</summary>
    private static readonly string[] Deck = ["Forest", "Grizzly Bears", .. ScenarioKit.Library];

    private static List<Card> Library(Player player) => [.. player.Zones.Library.GetCards().OfType<Card>()];

    private static void Announce(TestGame game, EffectiveLine line, Player player)
    {
        if (line.AnnouncesX) game.Script(player).QueueX(X);
    }

    private static void Exiled(Player player, IReadOnlyList<Card> library, int count)
    {
        var top = library.Take(count).ToList();
        player.Zones.Exile.GetCards().Should().Contain(top, "the top cards of the controller's own library (CR 109.5)");
        player.Zones.Library.GetCards().Should().Equal(library.Skip(count));
        top.Should().OnlyContain(c => ReferenceEquals(c.RuntimeExileCastAllowedCaster, player));
    }

    /// <summary>The land is played and the creature cast from exile for its mana cost.</summary>
    private static async Task PlaysWhatWasExiled(TestGame game, Player you, IReadOnlyList<Card> library, int count)
    {
        if (count < 1) return;
        var land = library[0];
        land.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(you);
        (await game.ActAsync(you, new PriorityAction.PlayLand(land))).Should().BeTrue("the permission is to play, lands included (CR 305.2)");
        land.Zone.Should().Be(ZoneType.Battlefield);
        if (count < 2) return;
        var creature = library[1];
        var cast = new PriorityAction.CastSpell(creature, [], AlternativeCost:
            new ExileCastAlternativeCost("from exile", creature.RuntimeExileCastCost!));
        (await game.ActAsync(you, cast)).Should().BeFalse("its mana cost is still to be paid");
        game.AddMana(you, "1G");
        (await game.ActAsync(you, cast)).Should().BeTrue("it is cast from exile (CR 601.2)");
        await game.ResolveAsync();
        creature.Zone.Should().Be(ZoneType.Battlefield);
    }

    internal static async Task Plays(string name, Variant variant)
    {
        var (row, line) = Read(name);
        using var game = Table.New(variant, Deck);
        var table = Table.Of(game);
        var (you, owner) = (table.You, table.Owner);
        var cast = variant == Variant.Copy ? owner : you;
        game.SetTurn(cast);
        var libraries = game.Players.ToDictionary(p => p, Library);
        var before = Snapshot.Of(game);

        Card spell;
        if (variant == Variant.Copy)
        {
            Announce(game, line, owner);
            await ScenarioKit.CastAndCopy(game, owner, you, name, Mana(row, line));
            spell = owner.Zones.Graveyard.GetCards().OfType<Card>().Should().ContainSingle(c => c.Name == name).Which;
            // CR 707.10: the copy has the same X; each controller exiles from their own library.
            Exiled(you, libraries[you], line.Count);
            Exiled(owner, libraries[owner], line.Count);
            return;
        }

        if (!ReferenceEquals(owner, you))
        {
            // CR 108.3, 109.5: another player's card, cast from where it may be, is a spell its caster controls.
            spell = game.Place(owner, name, ZoneType.Exile);
            ExilePlayPermission.Grant(spell, you, PermittedCastPrice.ItsManaCost);
            game.AddMana(you, Mana(row, line));
            Announce(game, line, you);
            var way = PlayPermissions.Casts(you, game.Players, game.Alice, 1).Single(w => w.Card == spell).Cost;
            (await game.ActAsync(you, new PriorityAction.CastSpell(spell, [], AlternativeCost: way))).Should().BeTrue($"{name} is cast");
        }
        else
        {
            spell = game.Place(you, name, ZoneType.Hand);
            game.AddMana(you, Mana(row, line));
            Announce(game, line, you);
            (await game.CastAsync(you, spell)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(spell)?.Reason})");
        }

        you.Zones.Library.GetCards().Should().Equal(libraries[you], "nothing is exiled until it resolves (CR 608.2)");
        await game.ResolveAsync();

        Exiled(you, libraries[you], line.Count);
        spell.Zone.Should().Be(ZoneType.Graveyard, "a finished instant or sorcery goes to its owner's graveyard (CR 608.2n)");
        owner.Zones.Graveyard.GetCards().Should().Contain(spell);
        foreach (var other in game.Players.Where(p => !ReferenceEquals(p, you)))
        {
            other.Zones.Library.GetCards().Should().Equal(libraries[other], $"{other.Name} did not control the spell");
            if (!ReferenceEquals(other, owner))
                ScenarioKit.Unchanged(before, Snapshot.Of(game), game.Players.ToList().IndexOf(other));
        }
        await PlaysWhatWasExiled(game, you, libraries[you], line.Count);
    }

    /// <summary>CR 514.2, 611.2a: the permission holds through the printed duration and ends with it.</summary>
    internal static async Task LastsItsDuration(string name)
    {
        var (row, line) = Read(name);
        using var game = new TestGame(new TestSeat(Deck: Deck), new TestSeat(Deck: Deck), new TestSeat(Deck: Deck));
        var you = game.Alice;
        game.SetTurn(you);
        var library = Library(you);
        var spell = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, Mana(row, line));
        Announce(game, line, you);
        (await game.CastAsync(you, spell)).Should().BeTrue();
        await game.ResolveAsync();
        var top = library.Take(line.Count).ToList();
        Func<Card, bool> held = card => ReferenceEquals(card.RuntimeExileCastAllowedCaster, you);

        top.Should().OnlyContain(c => held(c));
        await game.BeginStepAsync(StepStateType.Cleanup);
        if (line.Expiry == ExilePlayExpiry.EndOfTurn)
        {
            top.Should().NotContain(c => held(c), "this turn only");
            return;
        }
        line.Expiry.Should().Be(ExilePlayExpiry.EndOfYourNextTurn, "the duration these games play");
        top.Should().OnlyContain(c => held(c));
        await game.RunTurnAsync(game.Bob, turn: 2);
        await game.RunTurnAsync(game.Carol, turn: 3);
        top.Should().OnlyContain(c => held(c), "the opponents' turns are not your next turn");
        await game.RunTurnAsync(you, turn: 4);
        top.Should().NotContain(c => held(c), "it ended at the cleanup of your next turn");
        top.Should().OnlyContain(c => c.Zone == ZoneType.Exile, "the cards stay exiled");
    }

    /// <summary>CR 608.2b, 400.7, 701.6a: the spell is countered, so nothing is exiled; the same card cast again is a new
    /// object that resolves once.</summary>
    internal static async Task CounteredThenCastAgain(string name, Variant variant)
    {
        _ = variant;
        var (row, line) = Read(name);
        using var game = Table.New(Variant.Plain, Deck);
        var (you, foe) = (game.Alice, game.Bob);
        game.SetTurn(you);
        var library = Library(you);

        var spell = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, Mana(row, line));
        Announce(game, line, you);
        (await game.CastAsync(you, spell)).Should().BeTrue();
        await ScenarioKit.Cast(game, foe, "Counterspell", "UU", game.Services.Stack.GetAll().Single());
        await game.ResolveAsync();

        you.Zones.Library.GetCards().Should().Equal(library, "a countered spell does not resolve (CR 701.6a)");
        spell.Zone.Should().Be(ZoneType.Graveyard);

        var first = spell.Ref;
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, you);
        spell.Ref.Should().NotBe(first, "the card is a new object (CR 400.7)");
        game.AddMana(you, Mana(row, line));
        Announce(game, line, you);
        (await game.CastAsync(you, spell)).Should().BeTrue();
        await game.ResolveAsync();

        Exiled(you, library, line.Count);
    }
}
