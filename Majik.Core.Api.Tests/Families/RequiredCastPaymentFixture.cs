using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class RequiredCastPaymentFixture(TestGame game, Player payer)
{
    private readonly List<(Card Card, Material Material)> objects = [];
    private List<CardRevealedEvent>? reveals;
    private readonly int lifeBefore = payer.LifeTotal;
    private int lifePaid;
    // The board games announce this X too, so it does not matter whose answer the engine takes.
    internal const int LifeX = BoardSpellGame.X;

    internal static string BattlefieldCard(string noun)
    {
        if (noun.Contains("Food", StringComparison.Ordinal)) return "Gingerbrute";
        if (noun.Contains("Goblin", StringComparison.Ordinal)) return "Goblin Piker";
        if (noun.Contains("blue", StringComparison.Ordinal)) return "Merfolk of the Pearl Trident";
        if (noun.Contains("white", StringComparison.Ordinal)) return "Savannah Lions";
        if (noun.Contains("Vampire", StringComparison.Ordinal)) return "Child of Night";
        if (noun.Contains("legendary", StringComparison.Ordinal)) return "Isamaru, Hound of Konda";
        if (noun.Contains("artifact", StringComparison.Ordinal) || noun.Contains("nonland", StringComparison.Ordinal)) return "Memnite";
        if (noun.Contains("creature", StringComparison.Ordinal)) return "Grizzly Bears";
        // The permanent for the additional cost supplies no mana to the spell.
        return noun.Contains("land", StringComparison.Ordinal) ? "Eye of Ugin" : "Memnite";
    }

    internal sealed record Material(int Count, string Name, ZoneType Origin, ZoneType? Destination = null,
        bool Tap = false, int Counters = 0, bool Reveal = false);

    internal Card? FirstSacrifice { get; private set; }

    internal static Material? MaterialFor(CostDef cost) => cost switch
    {
        CostDef.Sacrifice sacrifice => new(sacrifice.Count,
            sacrifice.Count > 1 && sacrifice.Noun.EndsWith(" lands", StringComparison.Ordinal) ? "Forest" : BattlefieldCard(sacrifice.Noun),
            ZoneType.Battlefield, ZoneType.Graveyard),
        CostDef.Discard discard => new(discard.Count,
            discard.Filter is Targeting.ObjectFilter.HasCardType { Type: CardType.Creature } ? "Grizzly Bears" : "Forest",
            ZoneType.Hand, ZoneType.Graveyard),
        CostDef.ReturnPermanents returned => new(returned.Count, BattlefieldCard(returned.Noun), ZoneType.Battlefield, ZoneType.Hand),
        CostDef.TapPermanents tap => new(tap.Count, BattlefieldCard(tap.Noun), ZoneType.Battlefield, Tap: true),
        CostDef.PutCounters counters => new(1, "Hill Giant", ZoneType.Battlefield, Counters: counters.Count),
        CostDef.RevealCastCard reveal => new(1, SampleCard(reveal.Subtype), ZoneType.Hand, Reveal: true),
        CostDef.BeholdCastCard behold => new(1, SampleCard(behold.Subtype), ZoneType.Hand, Reveal: true),
        CostDef.Forage => MaterialFor(CostDef.Forage.Exiling),
        CostDef.CastChoice choice => MaterialFor(Chosen(choice)),
        CostDef.ExileGraveyardCards { Type: CardType.Instant, OrType: CardType.Sorcery } exile =>
            new(exile.Count, "Opt", ZoneType.Graveyard, ZoneType.Exile),
        CostDef.ExileGraveyardCards exile => new(exile.Count, "Grizzly Bears", ZoneType.Graveyard, ZoneType.Exile),
        CostDef.RandomDiscard random => new(random.Count, "Forest", ZoneType.Hand, ZoneType.Graveyard),
        CostDef.Life or CostDef.LifeX => null,
        _ => throw new InvalidOperationException($"No game arrangement for {CastCostRows.Print(cost)}."),
    };

    private static string SampleCard(CardSubtype? subtype) =>
        subtype == CardSubtype.Jace ? "Jace Beleren" : "Universal Automaton";

    private static CostDef Chosen(CostDef.CastChoice choice) =>
        choice.Options.FirstOrDefault(cost => cost is not (CostDef.Mana or CostDef.Life or CostDef.LifeX))
        ?? choice.Options.First(cost => cost is not CostDef.Mana);

    internal static RequiredCastPaymentFixture Supply(TestGame game, Player payer, Seq<CostDef> costs)
    {
        var fixture = new RequiredCastPaymentFixture(game, payer);
        foreach (var cost in costs)
            fixture.Arrange(cost);
        return fixture;
    }

    private void Arrange(CostDef cost)
    {
        if (cost is CostDef.CastChoice choice)
        {
            var chosen = Chosen(choice);
            var label = CostDef.CastChoice.Words(chosen);
            var agent = game.Script(payer);
            var prior = agent.OtherDeclarativeChoice;
            agent.OtherDeclarativeChoice = request => request.Candidates.OfType<CostOption>()
                .FirstOrDefault(option => option.Label == label) is { } branch ? [branch] : prior?.Invoke(request);
            Arrange(chosen);
            return;
        }
        if (cost is CostDef.Life life)
            lifePaid += life.Amount;
        if (cost is CostDef.LifeX)
        {
            game.Script(payer).QueueX(LifeX);
            lifePaid += LifeX;
        }
        if (MaterialFor(cost) is not { } material) return;
        for (var i = 0; i < material.Count; i++)
        {
            var card = game.Place(payer, material.Name, material.Origin);
            objects.Add((card, material));
            if (material.Reveal) reveals ??= game.Record<CardRevealedEvent>();
            if (cost is CostDef.Sacrifice)
                FirstSacrifice ??= card;
        }
    }

    internal void PreferReturnsAndSacrifices()
    {
        var candidates = objects.Where(item => item.Material.Destination == ZoneType.Hand
            || item.Material.Destination == ZoneType.Graveyard && item.Card.IsPresentOnBattlefield)
            .Select(item => item.Card).ToList();
        if (candidates.Count == 0) return;
        var script = game.Script(payer);
        var prior = script.OtherDeclarativeChoice;
        script.OtherDeclarativeChoice = request =>
        {
            if (request.Intent == BotIntent.Sacrifice || request.Description.StartsWith("Choose", StringComparison.Ordinal)
                && request.Description.Contains("to its owner's hand", StringComparison.Ordinal))
            {
                var chosen = candidates.Where(request.Candidates.Contains).Take(request.Max).Cast<object>().ToArray();
                if (chosen.Length >= request.Min) return chosen;
            }
            return prior?.Invoke(request);
        };
    }

    internal IEnumerable<(Card Card, ZoneType To)> Moves => objects.Where(item => item.Material.Destination is not null)
        .Select(item => (item.Card, item.Material.Destination!.Value));

    internal void Check()
    {
        foreach (var (card, material) in objects)
        {
            if (material.Destination is { } zone) Assert.Equal(zone, card.Zone);
            if (material.Tap) Assert.True(Assert.IsAssignableFrom<Permanent>(card).IsTapped);
            if (material.Counters > 0)
                Assert.Equal(material.Counters, Assert.IsAssignableFrom<Permanent>(card).Counters.Count(CounterType.MinusOneMinusOne));
            if (material.Reveal) Assert.Contains(reveals!, revealed => ReferenceEquals(revealed.Card, card));
        }
        if (lifePaid > 0) Assert.Equal(lifeBefore - lifePaid, payer.LifeTotal);
    }
}
