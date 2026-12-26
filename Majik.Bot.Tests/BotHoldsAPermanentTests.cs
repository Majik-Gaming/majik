using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>Item 352985884: "doesn't untap during its controller's next untap step", for both bots in real games. One already
/// tapped is worth holding, one that stays tapped anyway is not, and the bots' own creatures never are.</summary>
[Trait("Category", "Guard")]
public sealed class BotHoldsAPermanentTests
{
    public static TheoryData<bool, int> Bots => new() { { true, 2 }, { true, 4 }, { false, 2 }, { false, 4 } };

    private static TestGame Seated(bool clientBot, int seats)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Forest", 10)]);
        var game = new TestGame(alice: Seat(), bob: Seat(), carol: seats > 2 ? Seat() : null, dave: seats > 3 ? Seat() : null);
        foreach (var player in game.Players)
            game.SetAgent(player, clientBot ? new BotPlayerAgent(player, new BotConfig("Default")) : new HeuristicBotAgent());
        game.SetTurn(game.Alice);
        return game;
    }

    private static Permanent Put(TestGame game, Player owner, string name, bool tapped = false, bool held = false)
    {
        var permanent = (Permanent)game.Place(owner, name);
        permanent.ClearSummoningSickness();
        using var scope = game.Game.EnterScope();
        if (tapped) Fx.Tap(permanent, owner);
        if (held) UntapStepRestrictions.SkipItsControllersNextUntapStep(permanent);
        return permanent;
    }

    private static bool Held(TestGame game, Permanent permanent)
    {
        using var scope = game.Game.EnterScope();
        return UntapStepRestrictions.ShouldSkipUntap(permanent, permanent.Controller!);
    }

    private static void Lands(TestGame game, string name, int count)
    {
        for (var i = 0; i < count; i++) game.Place(game.Alice, name);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ASpellHoldsAnOpposingCreatureThatIsTappedAlready(bool clientBot, int seats)
    {
        foreach (var name in new[] { "Take into Custody", "Frost Breath", "Crippling Chill" })
        foreach (var held in new[] { false, true })
        {
            using var game = Seated(clientBot, seats);
            var own = Put(game, game.Alice, "Craw Wurm");
            var enemy = Put(game, game.Players[^1], "Hill Giant", tapped: true, held: held);
            Lands(game, "Island", 3);
            var spell = game.Place(game.Alice, name, ZoneType.Hand);

            await game.ResolveAsync();

            Assert.True((held ? ZoneType.Hand : ZoneType.Graveyard) == spell.Zone, $"{name}, held already: {held}");
            Assert.True(Held(game, enemy));
            Assert.False(own.IsTapped || Held(game, own));
        }
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ASpellIsKeptWithOnlyTheBotsOwnCreature(bool clientBot, int seats)
    {
        foreach (var name in new[] { "Take into Custody", "Frost Breath", "Decision Paralysis", "Crippling Chill" })
        {
            using var game = Seated(clientBot, seats);
            var own = Put(game, game.Alice, "Craw Wurm");
            Lands(game, "Island", 4);
            var spell = game.Place(game.Alice, name, ZoneType.Hand);

            await game.ResolveAsync();

            Assert.True(spell.Zone == ZoneType.Hand, name);
            Assert.False(own.IsTapped);
        }
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ATriggerHoldsTheCreatureThatMatters_TappedOrNot(bool clientBot, int seats)
    {
        foreach (var name in new[] { "Frost Trickster", "Chillbringer", "Frost Lynx" })
        foreach (var tapped in new[] { false, true })
        {
            using var game = Seated(clientBot, seats);
            Put(game, game.Alice, "Craw Wurm");
            var small = Put(game, game.Bob, "Grizzly Bears");
            var big = Put(game, game.Players[^1], "Craw Wurm", tapped);

            await game.EnterAsync(game.Alice, name);
            await game.ResolveAsync();

            Assert.True(big.IsTapped && Held(game, big), $"{name}, tapped: {tapped}");
            Assert.False(small.IsTapped || Held(game, small));
        }
    }

    // "{3}: ..." has no {T}, so only the state of the creature stops the bot from paying again.
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AnActivationWaitsForATappedOpposingCreature_AndHoldsItOnce(bool clientBot, int seats)
    {
        foreach (var name in new[] { "Barl's Cage", "Elvish Hunter" })
        foreach (var tapped in new[] { false, true })
        {
            using var game = Seated(clientBot, seats);
            Put(game, game.Alice, name);
            var own = Put(game, game.Alice, "Craw Wurm", tapped: true);
            var enemy = Put(game, game.Players[^1], "Hill Giant", tapped);
            game.AddMana(game.Alice, "GGGGGG");

            await game.ResolveAsync();

            Assert.True(Held(game, enemy) == tapped, $"{name}, tapped: {tapped}");
            Assert.False(Held(game, own));
            Assert.Equal(!tapped ? 6 : name == "Barl's Cage" ? 3 : 4, game.Alice.ManaPool.Total);
        }
    }

    // CR 502.3: a slow land is not spent for its colour where another land pays, so the bot has its lands again next turn.
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ASlowLandIsHeldOnlyForAColorNothingElsePays(bool clientBot, int seats)
    {
        foreach (var other in new[] { "Swamp", "Island" })
        {
            using var game = Seated(clientBot, seats);
            var marsh = Put(game, game.Alice, "Cinder Marsh");
            game.Place(game.Alice, other);
            var corpse = game.Place(game.Alice, "Walking Corpse", ZoneType.Hand);

            await game.ResolveAsync();

            Assert.Equal(ZoneType.Battlefield, corpse.Zone);
            Assert.Equal(other == "Island", Held(game, marsh));
        }
    }
}
