using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[OwnCardRows("Checks sacrifice before responses, the option to decline a qualified search, and both bots bypassing an empty search.")]
public sealed class SacrificedSearchInAGameTests
{
    private enum Outcome { Find, Decline, Countered }

    public static TheoryData<string, int, string> Cards()
    {
        var data = new TheoryData<string, int, string>();
        foreach (var name in GeneratedCardInventory.Names.Order(StringComparer.Ordinal))
        {
            var printed = PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(name)!);
            if (printed.Count != 3 || !QualifiedLibrarySearchObserver.Reads(printed[2].RecordText)
                || Payment(printed[1].Text) is null) continue;
            var search = new QualifiedLibrarySearchObserver(printed[2].RecordText);
            foreach (var seats in new[] { 2, 4 })
            foreach (var outcome in Enum.GetValues<Outcome>())
                if (outcome != Outcome.Decline || search.HasStatedQuality) data.Add(name, seats, outcome.ToString());
        }
        return data;
    }

    public static TheoryData<string> SearchSpells() =>
        [.. Cards().Select(row => (string)row[0]).Distinct(StringComparer.Ordinal)];

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(SearchSpells))]
    public async Task TheBotsKeepThePermanentWhenTheSearchFindsNothing(string name)
    {
        foreach (var client in new[] { false, true })
        {
            using var game = Table.New(deck: [], atLeast: 4);
            var you = game.Alice;
            var printed = PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(name)!);
            var fodder = game.Place(you, Payment(printed[1].Text)!.Value.Fits);
            var spell = game.Place(you, name, ZoneType.Hand);
            game.AddMana(you, spell.ManaCost);
            IPlayerAgent bot = client
                ? new Majik.Bot.BotPlayerAgent(you, new Majik.Bot.BotConfig("Default", Strategy: "heuristic"))
                : new HeuristicBotAgent();

            var action = await bot.ChoosePriorityActionAsync(game.Context(you));

            Assert.False(action is PriorityAction.CastSpell cast && cast.Card == spell);
            Assert.Equal(ZoneType.Battlefield, fodder.Zone);
        }
    }

    private static (string Fits, string[] Misses)? Payment(string text) => text switch
    {
        "As an additional cost to cast this spell, sacrifice a creature." => ("Grizzly Bears", ["Bonesplitter"]),
        "As an additional cost to cast this spell, sacrifice a green creature." => ("Grizzly Bears", ["Hill Giant", "Parallel Lives"]),
        "As an additional cost to cast this spell, sacrifice an artifact." => ("Bonesplitter", ["Grizzly Bears", "Parallel Lives"]),
        _ => null,
    };

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task TheCostIsPaidBeforeAQualifiedSearch(string card, int seats, string result)
    {
        var outcome = Enum.Parse<Outcome>(result);
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var entity = EmbeddedCardRepository.Shared.GetByName(card)!;
        var printed = PrintedLines.Of(entity);
        var (fits, misses) = Payment(printed[1].Text)!.Value;
        var search = new QualifiedLibrarySearchObserver(printed[2].RecordText);
        var found = Assert.Single(search.Arrange(game, you, resolutions: 1, queue: false));
        // Each half of "green creature card" alone, and a land, are no finds.
        foreach (var unfit in new[] { "Shock", "Wastes", "Hill Giant", "Giant Growth", "Pacifism", "Bonesplitter" })
            if (!search.Finds(unfit)) game.Place(you, unfit, ZoneType.Library);
        game.Place(foe, found.Name, ZoneType.Library);
        var wrong = misses.Select(name => game.Place(you, name)).ToArray();
        game.Place(foe, fits);
        var spell = game.Place(you, card, ZoneType.Hand);
        game.SetTurn(you);
        // CR 601.2b: an X spell is announced at 0, the mana value of the witness.
        if (entity.ManaCost!.Contains("{X}", StringComparison.Ordinal)) game.Script(you).QueueX(0);
        game.AddMana(you, entity.ManaCost.Replace("{X}", "", StringComparison.Ordinal));
        var reveals = game.Record<CardRevealedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();

        Assert.Empty(Offers());
        var paid = game.Place(you, fits);
        game.Script(you).QueueFromBattlefield(paid);
        game.Script(you).QueueLibraryPick(choices =>
        {
            Assert.Same(found, Assert.Single(choices));
            return outcome == Outcome.Find ? found : null;
        });
        Assert.True(await game.ActAsync(you, Assert.Single(Offers())));
        // CR 601.2h: the sacrifice is already paid when anyone can respond to the spell.
        Assert.Equal(ZoneType.Graveyard, paid.Zone);
        Assert.All(wrong, kept => Assert.Equal(ZoneType.Battlefield, kept.Zone));
        Assert.Equal(ZoneType.Library, found.Zone);
        Assert.Empty(shuffles);
        if (outcome == Outcome.Countered)
            await ScenarioKit.Cast(game, foe, "Counterspell", "UU", game.Services.Stack.Top!);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(ZoneType.Graveyard, paid.Zone);
        Assert.Equal(outcome == Outcome.Find ? search.GoesToHand ? ZoneType.Hand : ZoneType.Battlefield : ZoneType.Library,
            found.Zone);
        if (outcome == Outcome.Find && search.Reveals)
            Assert.Same(found, Assert.Single(reveals, reveal => reveal.From == ZoneType.Library && reveal.Viewers is null).Card);
        else Assert.DoesNotContain(reveals, reveal => reveal.From == ZoneType.Library && reveal.Viewers is null);
        if (outcome == Outcome.Countered) Assert.Empty(shuffles);
        else Assert.Same(you, Assert.Single(shuffles).Player);

        IEnumerable<PriorityAction.CastSpell> Offers() => OfferedPriorityActions.For(game.Context(you), game.Services.Effects)
            .OfType<PriorityAction.CastSpell>().Where(action => ReferenceEquals(action.Card, spell));
    }
}
