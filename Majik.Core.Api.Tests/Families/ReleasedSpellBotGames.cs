using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[OwnCardRows("both bots choose to cast each spell in seeded games at two and four seats")]
public sealed class ReleasedSpellBotGames
{
    public static TheoryData<string> Cards() =>
        [.. Ratchet.Rows(Ratchet.Working.Read(
            "Majik.Core.Api.Tests/Definitions/released-cards/printed-spell-modes-and-costs.txt")).Select(row => row[0])];

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EachBotCanCastEachReleasedSpellInASeededGame(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var oracle = row.OracleText ?? string.Join("\n", row.Faces.Select(face => face.OracleText));
        foreach (var seats in new[] { 2, 4 })
        {
            Assert.Empty(CardPlayability.RefusedIn([name], EmbeddedCardRepository.Shared, seats));
            foreach (var shipped in new[] { false, true })
                await PlayAs(name, oracle, seats, shipped);
        }
    }

    private static async Task PlayAs(string name, string oracle, int seats, bool shipped)
    {
        const int seed = 617;
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, seed: seed, playersGame: true);
        var (you, foe) = (game.Alice, game.Players[^1]);
        game.SetTurn(you);
        var copies = Enumerable.Range(0, 3).Select(_ => game.Place(you, name, ZoneType.Hand)).ToArray();
        foreach (var land in new[] { "Plains", "Island", "Swamp", "Mountain", "Forest", "Tropical Island", "Taiga", "Savannah" })
            game.Place(you, land);
        game.Place(you, "Grizzly Bears");
        game.Place(you, "Wall of Stone");
        foreach (var permanent in new[] { "Sol Ring", "Glorious Anthem", "Forest", "Darksteel Citadel", "Grizzly Bears", "Memnite" })
            game.Place(foe, permanent);
        foreach (var material in new[] { "Forest", "Shock", "Grizzly Bears", "Sol Ring", "Glorious Anthem" })
            game.Place(you, material, ZoneType.Graveyard);
        game.Place(foe, "Lightning Bolt", ZoneType.Graveyard);
        game.Place(foe, "Grizzly Bears", ZoneType.Hand);
        game.Place(foe, "Lightning Bolt", ZoneType.Hand);
        game.Place(you, "Grizzly Bears", ZoneType.Library);
        game.Place(you, "Forest", ZoneType.Library);
        game.Place(you, "Golgari Guildgate", ZoneType.Library);

        if (oracle.Contains("counter target", StringComparison.OrdinalIgnoreCase)
            || oracle.Contains("damage that would be dealt to you", StringComparison.Ordinal))
        {
            game.SetTurn(foe);
            await ScenarioKit.Cast(game, foe, "Shock", "R", you);
            // The spell is cast with the last of the opponent's mana.
            foreach (var permanent in foe.Zones.Battlefield.CardsView.OfType<Permanent>()) permanent.Tap();
        }

        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, (i % 2 == 0) == shipped
                ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: seed + i))
                : new HeuristicBotAgent());
        }
        var casts = game.Record<SpellCastEvent>();
        using var faults = EngineDiagnostics.Collect();
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);
        if (!casts.Any(cast => copies.Contains(cast.Spell.Card)))
            await game.PlayOnAsync(you, turn: 1, lastTurn: 6).WaitAsync(HangGuard.Bound);

        Assert.True(casts.Any(cast => copies.Contains(cast.Spell.Card)),
            $"{name} at {seats} seats with the {(shipped ? "shipped" : "heuristic")} bot");
        Assert.Empty(faults.Faults);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsKeepTheCardAndTheLandWhenDestroyingTheOnlyArtifactHurtsThem(int seats, bool shipped)
    {
        const int seed = 617;
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 12).ToArray());
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, seed: seed, playersGame: true);
        var you = game.Alice;
        IPlayerAgent bot = shipped
            ? new BotPlayerAgent(you, new BotConfig("Default", Strategy: "heuristic", RandomSeed: seed))
            : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        game.SetTurn(you);
        var material = game.Place(you, "Taiga");
        var plains = game.Place(you, "Savannah", ZoneType.Hand);
        var artifact = game.Place(you, "Sol Ring");
        var crashes = Enumerable.Range(0, 3).Select(_ => game.Place(you, "Crash", ZoneType.Hand)).ToArray();
        var abolishes = Enumerable.Range(0, 3).Select(_ => game.Place(you, "Abolish", ZoneType.Hand)).ToArray();

        var action = await bot.ChoosePriorityActionAsync(game.Context(you));
        if (action is PriorityAction.CastSpell cast)
            Assert.DoesNotContain(cast.Card, crashes.Concat(abolishes));
        Assert.Equal(ZoneType.Battlefield, material.Zone);
        Assert.Equal(ZoneType.Battlefield, artifact.Zone);
        Assert.Equal(ZoneType.Hand, plains.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsCastNewSpellsAndKeepTheirAlternatePaymentWhenTheyHaveMana(int seats, bool shipped)
    {
        const int seed = 617;
        foreach (var (name, mana, land, paymentLand) in new[]
        {
            ("Gush", "4U", "Island", "Tropical Island"),
            ("Mogg Alarm", "1RR", "Mountain", "Taiga"),
            ("Eyes of Gitaxias", "2U", "Island", "Tropical Island"),
            ("Satyr's Cunning", "R", "Mountain", "Taiga"),
        })
        {
            var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 12).ToArray());
            var extra = seats == 4 ? seat : null;
            using var game = new TestGame(seat, seat, extra, dave: extra, seed: seed, playersGame: true);
            for (var i = 0; i < game.Players.Count; i++)
            {
                var player = game.Players[i];
                game.SetAgent(player, (i % 2 == 0) == shipped
                    ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: seed + i))
                    : new HeuristicBotAgent());
            }
            var you = game.Alice;
            game.SetTurn(you);
            var cards = Enumerable.Range(0, 3).Select(_ => game.Place(you, name, ZoneType.Hand)).ToArray();
            var materials = new[] { game.Place(you, paymentLand), game.Place(you, land) };
            game.AddMana(you, mana);
            var payments = new List<ZoneType[]>();
            game.Services.EventBus.Subscribe<SpellCastEvent>(cast =>
            {
                if (cards.Contains(cast.Spell.Card))
                    payments.Add(materials.Select(material => material.Zone).ToArray());
            });
            using var faults = EngineDiagnostics.Collect();

            await game.ResolveAsync().WaitAsync(HangGuard.Bound);

            Assert.NotEmpty(payments);
            Assert.Equal(new[] { ZoneType.Battlefield, ZoneType.Battlefield }, payments[0]);
            Assert.Empty(faults.Faults);
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsKeepADiscardSpellWhileEveryOpponentsHandIsEmpty(int seats, bool shipped)
    {
        foreach (var name in new[] { "Splitting Headache", "Cerebral Confiscation", "Auntie's Sentence", "Poison the Waters" })
        foreach (var holdsACard in new[] { false, true })
        {
            var casts = await CastInTheMainPhase(name, seats, shipped, foeHand: holdsACard ? ["Shivan Dragon"] : []);
            Assert.True(holdsACard == casts > 0, $"{name}: {casts} cast(s), the opponent {(holdsACard ? "holds a card" : "holds none")}");
        }
    }

    // CR 700.2d: a "choose two" spell still has its other mode when nobody can discard.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ADiscardModeOnAnEmptyHandDoesNotKeepTheOtherModesBack(int seats, bool shipped) =>
        Assert.Equal(1, await CastInTheMainPhase("Kolaghan's Command", seats, shipped, foeBoard: ["Sol Ring", "Grizzly Bears"]));

    // CR 702.102d: the fused spell does what both halves do, and without a creature neither does anything.
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsKeepAFusedSpellWhoseHalvesBothDoNothing(int seats, bool shipped) =>
        Assert.Equal(0, await CastInTheMainPhase("Ready // Willing", seats, shipped));

    private static async Task<int> CastInTheMainPhase(string name, int seats, bool shipped, string[]? foeHand = null, string[]? foeBoard = null)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, seed: 617, playersGame: true);
        var (you, foe) = (game.Alice, game.Players[^1]);
        game.SetTurn(you);
        var card = game.Place(you, name, ZoneType.Hand);
        foreach (var land in new[] { "Plains", "Savannah", "Swamp", "Swamp", "Forest", "Mountain" }) game.Place(you, land);
        foreach (var held in foeHand ?? []) game.Place(foe, held, ZoneType.Hand);
        foreach (var permanent in foeBoard ?? []) game.Place(foe, permanent);
        foreach (var player in game.Players)
            game.SetAgent(player, shipped
                ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 617))
                : new HeuristicBotAgent());
        var casts = game.Record<SpellCastEvent>();
        using var faults = EngineDiagnostics.Collect();

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Empty(faults.Faults);
        return casts.Count(cast => ReferenceEquals(cast.Spell.Card, card));
    }
}
