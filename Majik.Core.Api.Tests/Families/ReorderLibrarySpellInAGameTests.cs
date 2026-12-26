using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("the three fixed own-library spells and their resolution order")]
public sealed class ReorderLibrarySpellInAGameTests
{
    [Theory]
    [InlineData("Index", 2, 5, false)]
    [InlineData("Index", 4, 5, false)]
    [InlineData("Omen", 2, 3, true)]
    [InlineData("Omen", 4, 3, true)]
    [InlineData("Ponder", 2, 3, true)]
    [InlineData("Ponder", 4, 3, true)]
    public async Task WholeSpell_ReordersOnlyTheLookedAtCardsThenFollowsTheDrawParagraph(
        string name, int seats, int count, bool draws)
    {
        using var game = new TestGame(carol: seats == 4 ? new TestSeat() : null,
            dave: seats == 4 ? new TestSeat() : null, playersGame: true);
        var you = game.Alice;
        game.SetTurn(you);
        var spell = game.Place(you, name, ZoneType.Hand);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        game.AddMana(you, SpellLines.Mana(row.ManaCost));
        foreach (var card in new[] { "Plains", "Island", "Swamp", "Mountain", "Forest", "Wastes" })
            game.Place(you, card, ZoneType.Library);
        var library = you.Zones.Library.GetCards().ToArray();
        var order = library.Take(count).Skip(2).Concat(library.Take(2)).ToArray();
        var asked = 0;
        game.Script(you).QueueChoice(offered =>
        {
            asked++;
            offered.Should().Equal(library.Take(count).Cast<object>());
            return [.. order];
        });
        game.Script(you).QueueYesNo(false);
        var shuffled = game.Record<LibraryShuffledEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        var keywordActions = game.Record<KeywordActionEvent>();

        (await game.CastAsync(you, spell)).Should().BeTrue($"the whole card is admitted ({CardImplementation.RefusalOf(spell)?.Reason})");
        await game.ResolveAsync();

        asked.Should().Be(1);
        shuffled.Should().BeEmpty();
        keywordActions.Should().BeEmpty("ordering is neither scry nor surveil");
        drawn.Select(eventArgs => eventArgs.Card).Should().Equal(draws ? [order[0]] : []);
        you.Zones.Library.GetCards().Should().Equal(order.Skip(draws ? 1 : 0).Concat(library.Skip(count)));
        spell.Zone.Should().Be(ZoneType.Graveyard);
        if (!draws)
        {
            await ScenarioKit.Cast(game, you, "Concentrate", "UUCC");
            await game.ResolveAsync();
            drawn.Select(e => e.Card).Should().Equal(order.Take(3));
        }
    }
}
