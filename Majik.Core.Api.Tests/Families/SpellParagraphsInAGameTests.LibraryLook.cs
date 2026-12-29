using FluentAssertions;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SpellParagraphsInAGameTests
{
    private static readonly ScryFamily Scry = new();
    private static readonly SurveilFamily Surveil = new();
    private static readonly MillFamily Mill = new();

    private static KeywordActionLine? ReadLibraryLook(string text) => Scry.ReadAction(text) ?? Surveil.ReadAction(text);

    internal static bool CreatesTokensBeforeLooking(CardEntity row) => Composes(row.Name)
        && Lines(row.Name).Select(line => line.Text).ToArray() is [var first, var second]
        && new FixedCreatureTokenSpellFamily().Read(row, first) is not null && ReadLibraryLook(second) is not null;

    private static Arranged? ArrangeLibraryAction(TestGame game, string instruction, Player you)
    {
        var action = ReadLibraryLook(instruction) ?? Mill.ReadAction(instruction);
        if (action is not { Trigger: "", Who: "you" or "target player" or "target opponent" }) return null;
        var targeted = action.Who != "you";
        Player[] candidates = !targeted ? [] : action.Who == "target player" ? game.Players.ToArray()
            : game.Players.Where(player => player != you).ToArray();
        var actions = game.Record<KeywordActionEvent>();
        return new(targeted ? [candidates[^1]] : [], targeted ? candidates : null,
            () => actions.Any(evt => evt.Action == action.Family.Name && evt.Amount == action.Amount), TargetsStay: targeted);
    }

    [Theory]
    [InlineData("Deadly Visit", 2)]
    [InlineData("Deadly Visit", 4)]
    [InlineData("Guiding Bolt", 2)]
    [InlineData("Guiding Bolt", 4)]
    [InlineData("Muse's Encouragement", 2)]
    [InlineData("Muse's Encouragement", 4)]
    [Validates("Deadly Visit", 1)]
    [Validates("Deadly Visit", 2)]
    [Validates("Guiding Bolt", 1)]
    [Validates("Guiding Bolt", 2)]
    [Validates("Muse's Encouragement", 1)]
    public Task TheFirstParagraphResolvesBeforeLookingAtTheLibrary(string name, int seats) =>
        EveryPrintedLineHasItsEffect_InPrintedOrder(name, seats);

    private static async Task LooksAfterAnotherInstruction(string name, int seats, string first, KeywordActionLine look)
    {
        using var game = Game(seats, name);
        var you = game.Alice;
        game.SetTurn(you);
        var row = Row(name);
        var spell = InHand(game, name);
        var arranged = new FixedCreatureTokenSpellFamily().Read(row, first) is not null
            ? FixedTokens(you, first) : await Arrange(game, row, first, you);
        var looked = new List<KeywordActionEvent>();
        game.Services.EventBus.Subscribe<KeywordActionEvent>(evt =>
        {
            if (evt.Action != look.Family.Name) return;
            // CR 608.2c. The preceding paragraph has already changed the board or emptied its stack entry.
            arranged.Check().Should().BeTrue(first);
            looked.Add(evt);
        });
        game.AddMana(you, SpellLines.Mana(row.ManaCost));
        (await game.CastAsync(you, spell, arranged.Targets.ToArray())).Should().BeTrue();
        looked.Should().BeEmpty();
        await game.ResolveAsync();
        var action = looked.Should().ContainSingle().Which;
        action.Player.Should().BeSameAs(you);
        action.Amount.Should().Be(look.Amount);
        action.Objects.Should().HaveCount(look.Amount);
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    private static Arranged FixedTokens(Player you, string text)
    {
        var expected = FixedCreatureTokenSpellInAGameTests.PrintedCohort.Read(text);
        return new([], null, () =>
        {
            var created = you.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken).ToArray();
            if (created.Length != expected.Count) return false;
            expected.Compare(you, created, expected.Count);
            return true;
        });
    }
}
