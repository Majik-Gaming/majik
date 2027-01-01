using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class PlayerDamageThreeSeatTests
{
    public enum Result { Draw, Loot, DrawAndDiscard, Discard, WholeHand, Redraw, Mill, Sacrifice, Search, Return, Put, TargetDraw }

    [Theory]
    [ThreeSeatCase("Charnelhoard Wurm", 2, OpponentWordings.AnOpponent, Result.Return)]
    [ThreeSeatCase("Fungal Shambler", 2, OpponentWordings.AnOpponent, Result.DrawAndDiscard)]
    [ThreeSeatCase("Hunting Cheetah", 1, OpponentWordings.AnOpponent, Result.Search)]
    [ThreeSeatCase("Hypnotic Specter", 2, OpponentWordings.AnOpponent, Result.Discard)]
    [ThreeSeatCase("Looter il-Kor", 2, OpponentWordings.AnOpponent, Result.Loot)]
    [ThreeSeatCase("Lu Xun, Scholar General", 2, OpponentWordings.AnOpponent, Result.Draw)]
    [ThreeSeatCase("Nicol Bolas", 3, OpponentWordings.AnOpponent, Result.WholeHand)]
    [ThreeSeatCase("Reef Pirates", 1, OpponentWordings.AnOpponent, Result.Mill)]
    [ThreeSeatCase("Ruinous Minotaur", 1, OpponentWordings.AnOpponent, Result.Sacrifice)]
    [ThreeSeatCase("Saltwater Stalwart", 1, OpponentWordings.AnOpponent, Result.TargetDraw)]
    [ThreeSeatCase("Skullknocker Ogre", 1, OpponentWordings.AnOpponent, Result.Redraw)]
    [ThreeSeatCase("Surge Mare", 2, OpponentWordings.AnOpponent, Result.Loot)]
    [ThreeSeatCase("Thieving Magpie", 2, OpponentWordings.AnOpponent, Result.Draw)]
    [ThreeSeatCase("Thieving Otter", 1, OpponentWordings.AnOpponent, Result.Draw)]
    [ThreeSeatCase("Vedalken Heretic", 1, OpponentWordings.AnOpponent, Result.Draw)]
    [ThreeSeatCase("Warren Instigator", 2, OpponentWordings.AnOpponent, Result.Put)]
    [ThreeSeatCase("Wei Night Raiders", 2, OpponentWordings.AnOpponent, Result.Discard)]
    [ThreeSeatCase("Zhang Liao, Hero of Hefei", 1, OpponentWordings.AnOpponent, Result.Discard)]
    public async Task AHitOnTheThirdSeatUsesThePrintedInstruction(string name, Result result)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest"]);
        using var game = new TestGame(seat, seat, seat);
        var dealer = game.Place(game.Alice, name);
        var kept = game.Place(game.Bob, "Swamp", ZoneType.Hand);
        var loot = game.Place(game.Alice, "Island", ZoneType.Hand);
        var land = game.Place(game.Alice, "Forest");
        var goblin = game.Place(game.Alice, "Goblin Piker", ZoneType.Hand);
        var returned = game.Place(game.Alice, "Plains", ZoneType.Graveyard);
        var first = game.Place(game.Carol, "Mountain", ZoneType.Hand);
        var second = game.Place(game.Carol, "Island", ZoneType.Hand);
        var search = game.Alice.Zones.Library.CardsView[0];
        var counts = game.Players.Select(player => player.Zones.Library.Count).ToArray();

        var script = game.Script(game.Alice);
        script.QueueYesNo(true);
        script.QueueFromHand(result == Result.Put ? goblin : loot);
        script.QueueFromBattlefield(land);
        script.QueueLibraryPick(cards => cards.FirstOrDefault(card => card == search));
        if (result == Result.Return) script.QueueTargets([returned]);
        if (result == Result.TargetDraw) script.QueueTargets([game.Bob]);
        game.Script(game.Carol).QueueFromHand(first);

        DamageFunnel.Deal(game.Alice, 1, dealer);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        DamageFunnel.Deal(game.Carol, 1, dealer);
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));
        Assert.Same(game.Carol, firing.TriggeringPlayer);
        await game.ResolveAsync();

        Assert.Equal(19, game.Carol.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Hand, kept.Zone);
        var aliceTakes = result is Result.Draw or Result.Loot or Result.DrawAndDiscard or Result.Search ? 1 : 0;
        var carolTakes = result is Result.Mill or Result.Redraw ? 1 : 0;
        Assert.Equal(new[] { counts[0] - aliceTakes, counts[1] - (result == Result.TargetDraw ? 1 : 0), counts[2] - carolTakes },
            game.Players.Select(player => player.Zones.Library.Count));
        var discards = result is Result.DrawAndDiscard or Result.Discard or Result.Redraw ? 1 : result == Result.WholeHand ? 2 : 0;
        Assert.Equal(discards, new[] { first, second }.Count(card => card.Zone == ZoneType.Graveyard));
        Assert.Equal(result == Result.Loot ? ZoneType.Graveyard : ZoneType.Hand, loot.Zone);
        Assert.Equal(result == Result.Sacrifice ? ZoneType.Graveyard : ZoneType.Battlefield, land.Zone);
        Assert.Equal(result == Result.Put ? ZoneType.Battlefield : ZoneType.Hand, goblin.Zone);
        Assert.Equal(result == Result.Return ? ZoneType.Hand : ZoneType.Graveyard, returned.Zone);
        if (result == Result.Search) Assert.Equal(ZoneType.Hand, search.Zone);
        if (result == Result.Mill) Assert.Contains(game.Carol.Zones.Graveyard.CardsView, card => card.Name == "Forest");
    }

    [Fact]
    [ThreeSeatProof("Arm with Aether", 1, OpponentWordings.AnOpponent)]
    public async Task AGrantedHitReturnsOnlyTheDamagedPlayersCreature()
    {
        using var game = new TestGame(carol: new());
        var dealer = game.Place(game.Alice, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Arm with Aether", ZoneType.Hand);
        var untouched = game.Place(game.Bob, "Grizzly Bears");
        var victim = game.Place(game.Carol, "Grizzly Bears");
        game.AddMana(game.Alice, "{2}{U}");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        var late = game.Place(game.Alice, "Grizzly Bears");
        DamageFunnel.Deal(game.Bob, 1, late);
        DamageFunnel.Deal(game.Alice, 1, dealer);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        DamageFunnel.Deal(game.Carol, 1, dealer);
        game.Script(game.Alice).QueueTargets([victim]);
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();

        var candidates = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
        Assert.Contains(victim, candidates);
        Assert.DoesNotContain(untouched, candidates);
        Assert.Equal(ZoneType.Hand, victim.Zone);
        Assert.Equal(ZoneType.Battlefield, untouched.Zone);
    }

    [Fact]
    public async Task ACopyOfTheGrantedHitKeepsItsDamagedPlayerAndTarget()
    {
        using var game = new TestGame(carol: new());
        var dealer = game.Place(game.Alice, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Arm with Aether", ZoneType.Hand);
        var victim = game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "{2}{U}");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        game.Script(game.Alice).QueueTargets([victim]);
        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Carol).QueueYesNo(true);
        DamageFunnel.Deal(game.Bob, 1, dealer);
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context(game.Alice)));
        var original = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
        var copy = Assert.IsType<TriggeredAbility>(OntoTheStack.TryCopyTrigger(
            game.Services.Stack, original, game.Carol, game.Services.EventBus));
        Assert.Same(game.Carol, copy.Controller);
        Assert.Same(game.Bob, copy.TriggeringPlayer);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, victim.Zone);
    }

    [Fact]
    [ThreeSeatProof("Fear of Burning Alive", 1, OpponentWordings.EachOpponent)]
    [ThreeSeatProof("Fear of Burning Alive", 2, OpponentWordings.AnOpponent)]
    public async Task FearHitsBothOpponentsOnEntryAndReflectsOnlyAtTheThirdSeatsCreature()
    {
        using var game = new TestGame(carol: new());
        var fear = game.Enter(game.Alice, "Fear of Burning Alive");
        await game.ResolveAsync();
        Assert.Equal(new[] { 20, 16, 16 }, game.Players.Select(player => player.LifeTotal));

        foreach (var name in new[] { "Forest", "Lightning Bolt", "Sol Ring", "Grizzly Bears" })
            game.Place(game.Alice, name, ZoneType.Graveyard);
        var other = game.Place(game.Bob, "Hill Giant");
        var victim = Assert.IsAssignableFrom<Permanent>(game.Place(game.Carol, "Ancient Brontodon"));
        game.Script(game.Alice).QueueTargets([victim]);
        DamageFunnel.Deal(game.Carol, 3, fear);
        await game.ResolveAsync();

        var candidates = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
        Assert.Contains(victim, candidates);
        Assert.DoesNotContain(other, candidates);
        Assert.Equal(new[] { 20, 16, 13 }, game.Players.Select(player => player.LifeTotal));
        Assert.Equal(3, victim.MarkedDamage);
    }

    [Fact]
    public async Task ReattachingSigilKeepsTheOriginalDamagedPlayer()
    {
        using var game = new TestGame(carol: new());
        var host = Assert.IsAssignableFrom<Permanent>(game.Place(game.Bob, "Grizzly Bears"));
        var aura = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Sigil of Sleep", ZoneType.Hand));
        var other = game.Place(game.Bob, "Hill Giant");
        var victim = game.Place(game.Carol, "Grizzly Bears");
        game.AddMana(game.Alice, "{U}");
        Assert.True(await game.CastAsync(game.Alice, aura, host));
        await game.ResolveAsync();
        Assert.Same(host, aura.AttachedTo);

        DamageFunnel.Deal(game.Carol, 1, host);
        aura.AttachTo(Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Grizzly Bears")));
        game.Script(game.Alice).QueueTargets([victim]);
        await game.ResolveAsync();

        var candidates = game.Script(game.Alice).TargetRequestsSeen.Last().LegalCandidates;
        Assert.Contains(victim, candidates);
        Assert.DoesNotContain(other, candidates);
        Assert.Equal(ZoneType.Hand, victim.Zone);
        Assert.Equal(ZoneType.Battlefield, other.Zone);
    }
}
