using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game.Offering;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[OwnCardRows("The spell asks for the smaller payment only when its caster controls the printed subtype.")]
public sealed partial class ControlledSubtypePresenceReductionInAGameTests
{
    private const string Lore = "Draconic Lore";
    private const string Epiphany = "Arcane Epiphany";
    private const string Dragon = "Shivan Dragon";
    // No other creature type a wrong subtype would find on it but Faerie.
    private const string Wizard = "Spellstutter Sprite";
    private const string Lightning = "Wizard's Lightning";
    private const string Toss = "Truck Toss";
    private const string Vehicle = "Smuggler's Copter";
    private const string Dispersal = "Lookout's Dispersal";
    private const string Pirate = "Goblin Trailblazer";
    private const string Snare = "Geistlight Snare";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);
    public static bool Plays(CardEntity card, PrintedLine line) =>
        line.Number == 1 && card.Name is Lore or Epiphany or Lightning or Toss or Dispersal or Snare or Shell;

    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
    {
        var games = new ControlledSubtypePresenceReductionInAGameTests();
        return name switch
        {
            Lightning => games.ADamageSpellCostsTwoLessWithItsSubtype_AndDealsItsDamage(name, Wizard, "{2}{R}", "{R}", "2", 3),
            Toss => games.ADamageSpellCostsTwoLessWithItsSubtype_AndDealsItsDamage(name, Vehicle, "{2}{R}{R}", "{R}{R}", "2", 4),
            Lore => games.ASpellCostsItsFullPriceWithoutItsOwnSubtypeAndGetsTheFixedDiscountOnce(name, Dragon, "{5}{U}", "{3}{U}", "2"),
            Epiphany => games.ASpellCostsItsFullPriceWithoutItsOwnSubtypeAndGetsTheFixedDiscountOnce(
                name, Wizard, "{3}{U}{U}", "{2}{U}{U}", "1"),
            Dispersal => games.ACounterCostsOneLessOnlyWithItsCastersPirate(),
            Snare => games.TheSnareDiscountCountsTheTwoConditionsIndependently(),
            Shell => games.TheDiscountedRiderRequiresATurtleControlledByTheCaster(),
            _ => throw new InvalidOperationException($"No game gives {name} its subtype."),
        };
    });

    [Fact]
    public async Task ACounterCostsOneLessOnlyWithItsCastersPirate()
    {
        foreach (var (own, opposing) in new[] { (0, 0), (0, 1), (1, 0), (2, 1) })
        {
            using var game = new TestGame();
            for (var i = 0; i < own; i++) game.Place(game.Alice, Pirate);
            for (var i = 0; i < opposing; i++) game.Place(game.Bob, Pirate);
            var target = CounterSpellGame.Offer(game, game.Alice, game.Bob, "Counter target spell.")!;
            var spell = game.Place(game.Alice, Dispersal, ZoneType.Hand);
            var offer = Assert.Single(CastOptions.Candidates(game.Alice, game.Context(game.Alice)),
                option => ReferenceEquals(option.Card, spell) && option.Kind == CastOptions.NormalKind);

            Assert.Equal(own == 0 ? "{2}{U}" : "{1}{U}", offer.ManaCost.ToBraceString());
            game.AddMana(game.Alice, "1U");
            if (own == 0)
            {
                Assert.False(await game.CastAsync(game.Alice, spell, target));
                game.AddMana(game.Alice, "C");
            }

            Assert.True(await game.CastAsync(game.Alice, spell, target));
            Assert.True(game.Alice.ManaPool.IsEmpty);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, target.Card.Zone);
            Assert.Equal(20, game.Alice.LifeTotal);
        }
    }

    [Fact]
    public async Task TheSnareDiscountCountsTheTwoConditionsIndependently()
    {
        foreach (var (spirit, enchantment) in new[] { (false, false), (true, false), (false, true), (true, true) })
        {
            using var game = new TestGame();
            game.Place(game.Bob, "Mausoleum Wanderer");
            game.Place(game.Bob, "Glorious Anthem");
            if (spirit)
            {
                game.Place(game.Alice, "Mausoleum Wanderer");
                game.Place(game.Alice, "Mausoleum Wanderer");
            }
            if (enchantment) game.Place(game.Alice, "Glorious Anthem");
            var target = CounterSpellGame.Offer(game, game.Alice, game.Bob, "Counter target spell.")!;
            var spell = game.Place(game.Alice, Snare, ZoneType.Hand);
            var offer = Assert.Single(CastOptions.Candidates(game.Alice, game.Context(game.Alice)),
                option => ReferenceEquals(option.Card, spell) && option.Kind == CastOptions.NormalKind);
            var price = (spirit, enchantment) switch
            {
                (true, true) => "{U}",
                (false, false) => "{2}{U}",
                _ => "{1}{U}",
            };

            Assert.Equal(price, offer.ManaCost.ToBraceString());
            game.AddMana(game.Alice, SpellLines.Mana(price));
            Assert.True(await game.CastAsync(game.Alice, spell, target));
            Assert.True(game.Alice.ManaPool.IsEmpty);
            await game.ResolveAsync();
            Assert.Equal(20, game.Alice.LifeTotal);
        }
    }

    // The same reduction on a damage spell: only its controller's permanent counts, once, and the spell then deals its damage.
    [Theory]
    [InlineData(Lightning, Wizard, "{2}{R}", "{R}", "2", 3)]
    [InlineData(Toss, Vehicle, "{2}{R}{R}", "{R}{R}", "2", 4)]
    public async Task ADamageSpellCostsTwoLessWithItsSubtype_AndDealsItsDamage(
        string name, string witness, string full, string discounted, string savings, int damage)
    {
        foreach (var (own, opposing) in new[] { (0, 0), (0, 1), (1, 0), (2, 1) })
        {
            using var game = new TestGame(carol: new TestSeat(Deck: ["Forest"]));
            Table.Count();
            for (var i = 0; i < own; i++) game.Place(game.Carol, witness);
            for (var i = 0; i < opposing; i++) game.Place(game.Bob, witness);
            var spell = game.Place(game.Carol, name, ZoneType.Hand);

            var offer = CastOptions.Candidates(game.Carol, game.Context(game.Carol)).Single(option =>
                ReferenceEquals(option.Card, spell) && option.Kind == "Normal");
            Assert.Equal(own == 0 ? full : discounted, offer.ManaCost.ToBraceString());
            game.AddMana(game.Carol, SpellLines.Mana(discounted));
            if (own == 0)
            {
                Assert.False(await game.CastAsync(game.Carol, spell, game.Alice));
                Assert.Equal(ZoneType.Hand, spell.Zone);
                game.AddMana(game.Carol, savings);
            }
            Assert.True(await game.CastAsync(game.Carol, spell, game.Alice));
            Assert.True(game.Carol.ManaPool.IsEmpty);
            await game.ResolveAsync();
            Assert.Equal(20 - damage, game.Alice.LifeTotal);
            Assert.Equal(20, game.Bob.LifeTotal);
            Assert.Equal(ZoneType.Graveyard, spell.Zone);
        }
    }

    [Fact]
    public async Task OneControlledDragonLetsDraconicLoreCastForThreeAndBlue()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, Lore, ZoneType.Hand);
        game.Place(game.Alice, Dragon);
        game.AddMana(game.Alice, "3U");

        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.True(game.Alice.ManaPool.IsEmpty);
    }

    [Theory]
    [InlineData(Lore, Dragon, "{5}{U}", "{3}{U}", "2")]
    [InlineData(Epiphany, Wizard, "{3}{U}{U}", "{2}{U}{U}", "1")]
    public async Task ASpellCostsItsFullPriceWithoutItsOwnSubtypeAndGetsTheFixedDiscountOnce(
        string name, string witness, string full, string discounted, string savings)
    {
        foreach (var (own, opposing) in new[] { (0, 0), (0, 1), (1, 0), (2, 1) })
        {
            using var game = new TestGame(carol: new TestSeat(Deck: ["Forest", "Island", "Plains", "Mountain"]));
            for (var i = 0; i < own; i++) game.Place(game.Carol, witness);
            for (var i = 0; i < opposing; i++) game.Place(game.Bob, witness);
            var spell = game.Place(game.Carol, name, ZoneType.Hand);
            var top = game.Carol.Zones.Library.CardsView.Take(3).ToArray();
            var drawn = game.Record<CardDrawnEvent>();

            var offer = CastOptions.Candidates(game.Carol, game.Context(game.Carol)).Single(option =>
                ReferenceEquals(option.Card, spell) && option.Kind == "Normal");
            Assert.Equal(own == 0 ? full : discounted, offer.ManaCost.ToBraceString());
            game.AddMana(game.Carol, SpellLines.Mana(discounted));
            if (own == 0)
            {
                Assert.False(await game.CastAsync(game.Carol, spell));
                Assert.Equal(ZoneType.Hand, spell.Zone);
                game.AddMana(game.Carol, savings);
            }
            Assert.True(await game.CastAsync(game.Carol, spell));
            Assert.True(game.Carol.ManaPool.IsEmpty);
            Assert.Empty(drawn);
            await game.ResolveAsync();
            Assert.Equal(top, drawn.Select(draw => draw.Card));
            Assert.All(drawn, draw => Assert.Same(game.Carol, draw.Player));
            Assert.Equal(ZoneType.Graveyard, spell.Zone);
        }
    }

    [Fact]
    public async Task RepricingUsesCurrentControlAndSubtypeAndIgnoresTheGraveyard()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, Lore, ZoneType.Hand);
        var creature = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Alice, Dragon, ZoneType.Graveyard);
        string Price() => CastOptions.Candidates(game.Alice, game.Context()).Single(option =>
            ReferenceEquals(option.Card, spell) && option.Kind == "Normal").ManaCost.ToBraceString();

        Assert.Equal("{5}{U}", Price());
        game.Services.Effects.Register(TypeEffects.AddSubtype(creature, CardSubtype.Dragon));
        Assert.Equal("{5}{U}", Price());
        game.Services.Effects.Register(ControlEffects.Gain(creature, game.Alice));
        Assert.Equal("{3}{U}", Price());
        game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(creature));
        Assert.Equal("{5}{U}", Price());
        game.Place(game.Alice, Dragon);
        Assert.Equal("{3}{U}", Price());
        game.AddMana(game.Alice, "3U");
        Assert.True(await game.CastAsync(game.Alice, spell));
    }

    [Theory]
    [InlineData(Lore, Dragon, "3U")]
    [InlineData(Epiphany, Wizard, "2UU")]
    public async Task AReplacementChangesOneOfTheThreeDraws(string name, string witness, string mana)
    {
        using var game = new TestGame(new TestSeat(Deck:
            ["Forest", "Island", "Swamp", "Mountain", "Plains", "Wastes", "Memnite", "Grizzly Bears", "Hill Giant"]));
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        game.Place(game.Alice, witness);
        var top = game.Alice.Zones.Library.CardsView.ToArray();
        var draws = game.Record<CardDrawnEvent>();
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.Script(game.Alice).QueueYesNo(true);
        game.AddMana(game.Alice, mana);

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(top.Skip(5).Take(2), draws.Select(draw => draw.Card));
        Assert.Equal(new[] { imp }.Concat(top.Skip(5).Take(2)), game.Alice.Zones.Hand.CardsView);
        Assert.All(top.Take(5), card => Assert.Equal(ZoneType.Graveyard, card.Zone));
    }

    [Fact]
    public async Task TheSpellCopyDrawsForItsControllerWithoutCastingOrPaying()
    {
        string[] library = ["Forest", "Island", "Plains", "Mountain"];
        using var game = new TestGame(new TestSeat(Deck: library), new TestSeat(Deck: library));
        game.Place(game.Alice, Dragon);
        var spell = game.Place(game.Alice, Lore, ZoneType.Hand);
        game.AddMana(game.Alice, "3U");
        var top = new[] { game.Bob, game.Alice }.SelectMany(player => player.Zones.Library.CardsView.Take(3)
            .Select(card => (Player: player, Card: card))).ToArray();
        var drawn = game.Record<CardDrawnEvent>();

        Assert.True(await game.CastAsync(game.Alice, spell));
        using (game.Game.EnterScope()) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Bob);
        await game.ResolveAsync();

        Assert.Equal(top, drawn.Select(draw => (draw.Player, draw.Card)));
        Assert.Equal(0, game.Bob.SpellsCastThisTurn);
        Assert.True(game.Bob.ManaPool.IsEmpty);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BothSpellsHaveCurrentRecordsAndCastInPlayersGames(int seats)
    {
        string[] names = [Lore, Epiphany];
        Assert.Empty(CardPlayability.RefusedIn(names, EmbeddedCardRepository.Shared, seats));
        Assert.All(names, name => Assert.Null(CardRecords.UnprovedOf(name)));

        using var game = new TestGame(new TestSeat(Deck:
            ["Forest", "Island", "Swamp", "Mountain", "Plains", "Wastes", "Memnite"]),
            carol: seats == 4 ? new TestSeat() : null, dave: seats == 4 ? new TestSeat() : null, playersGame: true);
        game.Place(game.Alice, Dragon);
        game.Place(game.Alice, Wizard);
        var casts = new[] { (Lore, "3U"), (Epiphany, "2UU") };
        foreach (var (name, mana) in casts)
        {
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            game.AddMana(game.Alice, mana);
            Assert.True(await game.CastAsync(game.Alice, spell));
            Assert.True(game.Alice.ManaPool.IsEmpty);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Graveyard, spell.Zone);
        }
    }

    [Fact]
    public async Task AnAnnouncedDiscountedCastReplaysAndDrawsTheSameThreeCards()
    {
        var table = Position();
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, Lore);
        string[]? expected = null;
        GameSnapshot? saved = null;
        var payments = new List<string>();
        table.Observe = prompt =>
        {
            if (prompt.ManaPayment is { SourceName: Lore } payment) payments.Add(payment.TotalCost);
        };

        await table.RunAsync(prompt =>
        {
            if (!table.AliceTurn || !table.IsMain || prompt.LegalActions is not { } actions) return null;
            if (spell.Zone == ZoneType.Stack) saved ??= facade.SaveSnapshot();
            if (spell.Zone != ZoneType.Hand) return null;
            var offered = Assert.Single(actions.CastOptions!, option => option.CardInstanceId == spell.InstanceId && option.Kind == "Normal");
            Assert.Equal("{3}{U}", offered.ManaCost);
            expected = table.Alice.Zones.Library.CardsView.Take(3).Select(card => card.Name).ToArray();
            return LiveTable.Cast(spell);
        });
        Assert.Empty(table.Problems);
        Assert.Equal(["{3}{U}"], payments);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);

        var prompts = Channel.CreateUnbounded<PromptDto>();
        var input = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(Assert.IsType<GameSnapshot>(saved)))!;
        using var replay = await GameFacade.FromSnapshot(input, () => Position().Facade,
            host => host.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) prompt = later;
        Assert.False(replay.LiveStack.IsEmpty);
        while (!replay.LiveStack.IsEmpty)
        {
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        }
        Assert.Equal(expected, replay.Alice.Zones.Hand.CardsView.TakeLast(3).Select(card => card.Name));
        Assert.Contains(replay.Alice.Zones.Graveyard.CardsView, card => card.Name == Lore);

        static LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Hand: [Lore], Battlefield: [Dragon, "Island", "Island", "Island", "Island"],
                Library: ["Forest", "Mountain", "Plains", "Swamp", "Island"]), new Seat());
            table.KeepOpeningHands = true;
            return table;
        }
    }
}
