using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(CascadeKeywordFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed class CascadeKeywordProofTests
{
    private static readonly CascadeKeywordFamily Family = new();
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity row) => NamedCardFactory.DeclaredDefinitionOf(row.Name) is not null;
    public static TheoryData<string> Cards() => Family.Cards();
    internal static bool ReadsCascade(CardEntity row, PrintedLine line) => Family.Read(row, line) is not null;
    internal static bool ReadsCascade(CardEntity row) => PrintedLines.Of(row).Any(line => ReadsCascade(row, line));
    public static IPlaysLine LineGame => CardLineGame.OfCard(PlayPrintedCascade);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task AtTwoSeats(string name) => PlayAtSeats(name, 2);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task AtFourSeats(string name) => PlayAtSeats(name, 4);

    internal static async Task PlayAtSeats(string name, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        await PlayPrintedCascade(name);
    }

    internal static void DeclineOffers(ScriptedAgent agent)
    {
        var other = agent.OtherDeclarativeYesNoAnswer;
        agent.OtherDeclarativeYesNoAnswer = prompt => prompt.StartsWith("Cascade: ", StringComparison.Ordinal)
            ? false : other?.Invoke(prompt);
    }

    private static async Task PlayPrintedCascade(string name)
    {
        using var game = Table.New();
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        game.Place(alice, "Hill Giant");
        game.Place(bob, "Grizzly Bears");
        game.Place(bob, "Sol Ring");
        game.Place(bob, "Grizzly Bears", ZoneType.Graveyard);
        if (name == "Forceful Denial") await ScenarioKit.Cast(game, bob, "Lightning Bolt", "R", alice);

        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var count = PrintedLines.Of(row).Select(line => Family.Read(row, line)).OfType<LineReading>()
            .Sum(line => int.Parse(line.Parameters, System.Globalization.CultureInfo.InvariantCulture));
        for (var i = 0; i < count; i++)
        {
            game.Place(alice, "Mishra's Bauble", ZoneType.Library);
            game.Script(alice).QueueYesNo(true);
        }

        var casts = game.Record<SpellCastEvent>();
        game.Script(alice).OtherTargets = request => request.LegalCandidates.Take(request.MinTargets).ToArray();
        var card = game.Place(alice, name, ZoneType.Hand);
        game.AddMana(alice, SpellLines.Mana(card.ManaCost));
        Assert.True(await game.CastAsync(alice, card), string.Join("; ", game.Script(alice).ActionsReversed));
        var original = game.Services.Stack.GetAll().OfType<Spell>().Single(spell => ReferenceEquals(spell.Card, card));
        StormKeywordProofTests.PutTriggersOnStack(game);
        Assert.Equal(count, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count(t => t.KeywordName == CascadeHelper.Keyword));

        await ScenarioKit.Cast(game, bob, "Counterspell", "UU", original);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Equal(count, casts.Count(cast => cast.Spell.Card.Name == "Mishra's Bauble"));
        Assert.Equal(count, alice.Zones.Battlefield.CardsView.Count(permanent => permanent.Name == "Mishra's Bauble"));
    }
}
