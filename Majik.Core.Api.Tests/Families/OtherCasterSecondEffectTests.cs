using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Each card "an opponent casts" and "a player casts" released, with a second effect in play: its control has
/// changed, or another player's permanent has become a copy of it (CR 109.5, 603.3a, 707.2). Every seat casts a spell
/// that matches and one that does not, and what every player has afterwards is written out here.</summary>
[Trait("NotAGuard", "plays each released card with a second effect in play")]
[OwnCardRows("each released card after a change of control and as a copy, with its payment made, refused and impossible")]
public sealed class OtherCasterSecondEffectTests
{

    private const string White = "Savannah Lions", Blue = "Merfolk of the Pearl Trident", Black = "Walking Corpse",
        Red = "Goblin Piker", Green = "Grizzly Bears", Relic = "Sol Ring", Pair = "Qasali Pridemage";

    // What one firing does: life to its controller, life from the caster, +1/+1 counters on it, a pump of it, a token.
    public sealed record Row(string Name, bool Opponents, string Match, string? Miss, int Gain = 0, int Loss = 0,
        int Counters = 0, int Pump = 0, CardSubtype? Token = null, string? Pay = null, string? Aim = null);

    private static readonly Row[] Rows =
    [
        new("Aether Sting", true, Green, Relic, Loss: 1),
        new("Apothecary Initiate", false, White, Red, 1, Pay: "1"),
        new("Auspicious Ancestor", false, White, Red, 1, Pay: "1"),
        new("Blind Creeper", false, Relic, null, Pump: -1),
        new("Bog Gnarr", false, Black, Red, Pump: 2),
        new("Bog-Strider Ash", false, "Boggart Shenanigans", Green, 2, Pay: "G"),
        new("Citanul Druid", true, "Ornithopter", Green, Counters: 1),
        new("Crystal Rod", false, Blue, Red, 1, Pay: "1"),
        new("Dragonlair Spider", true, Relic, null, Token: CardSubtype.Insect),
        new("Ebon Drake", false, Relic, null, -1),
        new("Glade Gnarr", false, Blue, Red, Pump: 2),
        new("Havoc", true, White, Red, Loss: 2),
        new("Hematite Talisman", false, Red, Green, Pay: "3", Aim: "untap"),
        new("Intimidator Initiate", false, Red, Green, Pay: "1", Aim: "no block"),
        new("Iron Star", false, Red, Green, 1, Pay: "1"),
        new("Ishai, Ojutai Dragonspeaker", true, Relic, null, Counters: 1),
        new("Ishi-Ishi, Akki Crackshot", true, "Kami of Ancient Law", Green, Loss: 2),
        new("Ivory Cup", false, White, Red, 1, Pay: "1"),
        new("Kambal, Consul of Allocation", true, Relic, "Ornithopter", 2, 2),
        new("Lapis Lazuli Talisman", false, Blue, Red, Pay: "3", Aim: "untap"),
        new("Lightning Cloud", false, Red, Green, Pay: "R", Aim: "damage"),
        new("Mai, Scornful Striker", false, Relic, "Ornithopter", Loss: 2),
        new("Malachite Talisman", false, Green, Red, Pay: "3", Aim: "untap"),
        new("Medusa, Inhuman Queen", false, Relic, "Ornithopter", Counters: 1),
        new("Mogg Sentry", true, Relic, null, Pump: 2),
        new("Nacre Talisman", false, White, Red, Pay: "3", Aim: "untap"),
        new("Nurturer Initiate", false, Green, Red, Pay: "1", Aim: "pump"),
        new("Onyx Talisman", false, Black, Red, Pay: "3", Aim: "untap"),
        new("Rewards of Diversity", true, Pair, White, 4),
        new("Sam Kirk, Xenoanthropologist", true, "Ornithopter", Relic, Token: CardSubtype.Clue),
        new("Sol'kanar the Swamp King", false, Black, Red, 1),
        new("Soot Imp", false, Relic, Black, Loss: 1),
        new("Spellshock", false, Relic, null, Loss: 2),
        new("Sunscorch Regent", true, Relic, null, 1, Counters: 1),
        new("Throne of Bone", false, Black, Red, 1, Pay: "1"),
        new("Titania's Chosen", false, Green, Red, Counters: 1),
        new("Urza's Chalice", false, "Ornithopter", Green, 1, Pay: "1"),
        new("Warmth", true, Red, White, 2),
        new("Wooden Sphere", false, Green, Red, 1, Pay: "1"),
        new("Yawgmoth's Edict", true, White, Red, 1, 1),
    ];

    public enum Second { ControlChanged, Copied }

    public static TheoryData<string, int, Second> Cases()
    {
        var data = new TheoryData<string, int, Second>();
        foreach (var row in Rows)
            foreach (var seats in (int[])[2, 4])
            {
                data.Add(row.Name, seats, Second.ControlChanged);
                data.Add(row.Name, seats, Second.Copied);
            }
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task TheAbilityIsItsNewControllers(string name, int seats, Second second)
    {
        var row = Rows.Single(r => r.Name == name);
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var (source, you) = await Arrange(game, name, second);
        foreach (var caster in game.Players)
            foreach (var (spell, matches) in new[] { (row.Match, true), (row.Miss, false) })
                if (spell is not null)
                    await Check(game, row, source, you, caster, spell, matches && (!row.Opponents || caster != you), true);
    }

    public static TheoryData<string> Paid() => [.. Rows.Where(r => r.Pay is not null).Select(r => r.Name)];

    [Theory]
    [MemberData(nameof(Paid))]
    public async Task APaymentRefusedOrImpossibleDoesNothing(string name)
    {
        var row = Rows.Single(r => r.Name == name);
        using var game = new TestGame(carol: new(), dave: new());
        var (source, you) = await Arrange(game, name, Second.ControlChanged);
        foreach (var caster in game.Players)
        {
            await Check(game, row, source, you, caster, row.Match, true, false);
            // CR 118.3: a player who cannot pay is not asked. Nothing is queued, so a question would fail the game.
            await Check(game, row, source, you, caster, row.Match, true, null);
        }
    }

    // CR 205.3m, 702.73a: a kindred changeling is a Goblin and a Spirit and is no creature spell. CR 105.2: it has no color.
    [Fact]
    public async Task AKindredChangelingIsEveryCreatureTypeAndNoCreature()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var medusa = (Permanent)game.Place(game.Alice, "Medusa, Inhuman Queen");
        game.Place(game.Alice, "Bog-Strider Ash");
        game.Place(game.Alice, "Ishi-Ishi, Akki Crackshot");
        game.Place(game.Alice, "Soot Imp");
        game.Place(game.Alice, "Aether Sting");
        game.Place(game.Alice, "Rewards of Diversity");
        game.Place(game.Alice, "Forest");
        game.Script(game.Alice).QueueYesNo(true);
        await Cast(game, game.Carol, "Firdoch Core");
        game.Players.Select(p => p.LifeTotal).Should().Equal(22, 20, 17, 20);
        medusa.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }

    // CR 709.3a, 709.4d, 721.3: only the part being cast is read, and a fused spell has the colors of both halves.
    [Theory]
    [InlineData("omen", 0, 1, 1)]
    [InlineData("dragon", 0, 0, 0)]
    [InlineData("wear", 0, 0, 1)]
    [InlineData("fused", 4, 0, 1)]
    [InlineData("hybrid", 4, 1, 0)]
    public async Task OnlyThePartThatIsCastIsRead(string kind, int life, int green, int noncreature)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.Place(game.Alice, "Rewards of Diversity");
        var chosen = (Permanent)game.Place(game.Alice, "Titania's Chosen");
        var medusa = (Permanent)game.Place(game.Alice, "Medusa, Inhuman Queen");
        var ring = game.Place(game.Alice, Relic);
        var seal = game.Place(game.Alice, "Ghostly Prison");
        game.SetTurn(game.Carol);
        var name = kind switch { "omen" or "dragon" => "Whirlwing Stormbrood // Dynamic Soar", "hybrid" => "Chitinous Graspling", _ => "Wear // Tear" };
        var card = game.Place(game.Carol, name, ZoneType.Hand);
        game.AddMana(game.Carol, "WUURRGGGG");
        var id = kind switch { "omen" => CastOptions.AdventureId, "fused" => CastOptions.FuseId, "wear" => CastOptions.SplitLeftId, _ => CastOptions.NormalId };
        var option = CastOptions.Candidates(game.Carol, game.Context(game.Carol)).Single(o => ReferenceEquals(o.Card, card) && o.Id == id);
        if (kind is "wear" or "fused") game.Script(game.Carol).QueueTargets([ring]);
        // The halves of a fused spell are kept as its modes.
        if (kind == "fused")
        {
            game.Script(game.Carol).QueueModes(0, 1);
            game.Script(game.Carol).QueueTargets([seal]);
        }
        if (kind == "omen") game.Script(game.Carol).QueueTargets([game.Place(game.Carol, "Hill Giant")]);
        (await game.ActAsync(game.Carol, new PriorityAction.CastSpell(card, [], AlternativeCost: option.Alternative)))
            .Should().BeTrue(string.Join(' ', game.Script(game.Carol).ActionsReversed));
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(20 + life);
        chosen.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(green);
        medusa.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(noncreature);
    }

    // CR 400.7, 608.2c: the permanent that came back is not the one that triggered; the rest of the instruction happens.
    [Theory]
    [InlineData("Sunscorch Regent", 21)]
    [InlineData("Medusa, Inhuman Queen", 20)]
    [InlineData("Mogg Sentry", 20)]
    [InlineData("Ishai, Ojutai Dragonspeaker", 20)]
    public async Task ASourceThatLeftAndCameBackGetsNothing(string name, int life)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var source = (Permanent)game.Place(game.Alice, name);
        var power = source.GetEffectivePower();
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "1");
        (await game.CastAsync(game.Bob, game.Place(game.Bob, Relic, ZoneType.Hand))).Should().BeTrue();
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Bob);
        game.AddMana(game.Alice, "W");
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Cloudshift", ZoneType.Hand), source)).Should().BeTrue();
        // Medusa sees Cloudshift too, as the object that leaves.
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        source.GetEffectivePower().Should().Be(power);
        game.Alice.LifeTotal.Should().Be(life);
    }

    // CR 113.10b, 603.2: no ability as the spell is cast, no trigger.
    [Fact]
    public async Task ASourceWithoutItsAbilitiesDoesNotTrigger()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var sam = (Permanent)game.Place(game.Alice, "Sam Kirk, Xenoanthropologist");
        game.SetTurn(game.Alice);
        await Cast(game, game.Alice, "Kenrith's Transformation", sam);
        await Cast(game, game.Bob, "Ornithopter");
        Tokens(game.Alice, CardSubtype.Clue).Should().Be(0);
    }

    // CR 614.1a, 616.1: the controller of the source has its damage and its counters doubled; the opponent's are halved.
    [Fact]
    public async Task DamageAndCountersAreReplaced()
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.Place(game.Alice, "Gratuitous Violence");
        game.Place(game.Alice, "Vorinclex, Monstrous Raider");
        game.Place(game.Alice, "Ishi-Ishi, Akki Crackshot");
        game.Place(game.Alice, "Spellshock");
        var mine = (Permanent)game.Place(game.Alice, "Ishai, Ojutai Dragonspeaker");
        var theirs = (Permanent)game.Place(game.Bob, "Ishai, Ojutai Dragonspeaker");
        await Cast(game, game.Carol, "Kami of Ancient Law");
        game.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, 14, 20);
        mine.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        theirs.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    // CR 800.4a: the caster who left loses nothing, and the controller still gains.
    [Theory]
    [InlineData("Havoc", 20)]
    [InlineData("Yawgmoth's Edict", 21)]
    public async Task ACasterWhoLeftLosesNothing(string name, int life)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.Place(game.Alice, name);
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "W");
        (await game.CastAsync(game.Bob, game.Place(game.Bob, White, ZoneType.Hand))).Should().BeTrue();
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        _ = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();
        game.Players.Where(p => p != game.Bob).Select(p => p.LifeTotal).Should().Equal(life, 20, 20);
    }

    public static TheoryData<string, int> Everyone()
    {
        var data = new TheoryData<string, int>();
        foreach (var row in Rows) { data.Add(row.Name, 2); data.Add(row.Name, 4); }
        return data;
    }

    // Bots hold every seat: each cast resolves with every question answered, and a payment that only helps is made.
    [Theory]
    [MemberData(nameof(Everyone))]
    public async Task BotsAnswerEveryQuestion(string name, int seats)
    {
        var row = Rows.Single(r => r.Name == name);
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        game.Place(game.Alice, name);
        foreach (var player in game.Players)
        {
            game.Place(player, "Hill Giant");
            for (var i = 0; i < 4; i++) game.Place(player, row.Pay == "R" ? "Mountain" : "Forest");
            game.SetAgent(player, Majik.Bot.BotSeat.Create(player, "boros-energy", seed: 1));
        }
        var tapped = (Permanent)game.Place(game.Alice, "Serra Angel");
        tapped.Tap();
        var life = game.Alice.LifeTotal;
        await Cast(game, game.Bob, row.Match).WaitAsync(HangGuard.Bound);
        game.Services.Stack.IsEmpty.Should().BeTrue();
        if (row.Pay is not null && row.Gain > 0) game.Alice.LifeTotal.Should().Be(life + row.Gain);
        if (row.Aim == "untap") tapped.IsTapped.Should().BeFalse();
        if (row.Aim == "damage") game.Alice.LifeTotal.Should().Be(life);
    }

    private static async Task Cast(TestGame game, Player player, string name, params object[] targets)
    {
        game.SetTurn(player);
        var card = game.Place(player, name, ZoneType.Hand);
        game.AddMana(player, card.ManaCost);
        (await game.CastAsync(player, card, targets)).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static async Task<(Permanent Source, Player You)> Arrange(TestGame game, string name, Second second)
    {
        var source = (Permanent)game.Place(game.Alice, name);
        if (second == Second.ControlChanged)
        {
            source.ChangeController(game.Bob);
            return (source, game.Bob);
        }

        game.Script(game.Bob).QueueFromPile(source);
        var copier = source.HasType(CardType.Creature) ? "Clone" : source.HasType(CardType.Artifact) ? "Sculpting Steel" : "Copy Enchantment";
        var copy = (Permanent)await game.EnterAsync(game.Bob, copier);
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        return (copy, game.Bob);
    }

    private static async Task Check(TestGame game, Row row, Permanent source, Player you, Player caster, string spell,
        bool fires, bool? pays)
    {
        game.SetTurn(caster);
        var land = row.Pay switch { null => null, "G" => "Forest", "R" => "Mountain", _ => "Wastes" };
        var purse = new Dictionary<Player, Permanent[]>();
        var price = row.Pay is null ? 0 : row.Pay == "3" ? 3 : 1;
        if (land is not null)
            foreach (var seat in game.Players)
                purse[seat] = seat == you && pays is null ? []
                    : [.. Enumerable.Range(0, price).Select(_ => (Permanent)game.Place(seat, land))];
        var last = game.Players[^1];
        Permanent? aimed = null;
        if (fires && row.Aim is { } aim)
        {
            aimed = (Permanent)game.Place(last, aim == "untap" ? "Swamp" : "Hill Giant");
            if (aim == "untap") aimed.Tap();
            game.Script(you).QueueTargets([aim == "damage" ? last : aimed]);
        }
        if (fires && row.Pay is not null && pays is { } answer) game.Script(you).QueueYesNo(answer);

        var life = game.Players.Select(p => p.LifeTotal).ToArray();
        var counters = source.Counters.Count(CounterType.PlusOnePlusOne);
        var power = source.HasType(CardType.Creature) ? source.GetEffectivePower() : 0;
        var tokens = game.Players.Select(p => Tokens(p, row.Token)).ToArray();
        var asked = new DecisionLog();
        asked.Attach(game.Game);

        var card = game.Place(caster, spell, ZoneType.Hand);
        game.AddMana(caster, card.ManaCost);
        (await game.CastAsync(caster, card)).Should().BeTrue();
        await game.ResolveAsync();

        var works = fires && pays == true ? 1 : 0;
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            var expected = (seat == you ? row.Gain : 0) - (seat == caster ? row.Loss : 0)
                - (row.Aim == "damage" && seat == last ? 1 : 0);
            seat.LifeTotal.Should().Be(life[i] + works * expected, $"{caster.Name} casts {spell}, seat {seat.Name}");
            (Tokens(seat, row.Token) - tokens[i]).Should().Be(seat == you && row.Token is not null ? works : 0);
            asked.Entries.Select(e => e.Decision).OfType<YesNo>().Count(q => q.For == seat).Should().Be(seat == you && fires && row.Pay is not null && pays is not null ? 1 : 0);
            if (purse.TryGetValue(seat, out var lands))
                lands.Should().OnlyContain(l => l.IsTapped == (seat == you && works == 1));
        }

        (source.Counters.Count(CounterType.PlusOnePlusOne) - counters).Should().Be(works * row.Counters);
        if (source.HasType(CardType.Creature))
        {
            source.Zone.Should().Be(source.GetEffectiveToughness() > 0 ? ZoneType.Battlefield : ZoneType.Graveyard);
            (source.GetEffectivePower() - power).Should().Be(works * (row.Counters + row.Pump));
        }
        if (aimed is not null)
        {
            if (row.Aim == "untap") aimed.IsTapped.Should().Be(works == 0);
            if (row.Aim == "pump") aimed.GetEffectivePower().Should().Be(3 + works);
            if (row.Aim == "no block")
                BlockLegality.CanBlock(aimed, (Permanent)game.Place(you, "Grizzly Bears"), out _, game.Services.Effects).Should().Be(works == 0);
        }
        if (aimed is not null) game.Leave(aimed, ZoneType.Exile);
        using (game.Game.EnterScope()) game.Services.Effects.ExpireEndOfTurn();
        foreach (var lands in purse.Values)
            foreach (var l in lands) game.Leave(l, ZoneType.Exile);
    }

    private static int Tokens(Player seat, CardSubtype? kind) => kind is { } subtype
        ? seat.Zones.Battlefield.CardsView.Count(c => c is Permanent { IsToken: true } && c.HasSubtype(subtype)) : 0;
}
