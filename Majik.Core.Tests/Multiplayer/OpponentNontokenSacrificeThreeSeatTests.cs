using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Costs;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class OpponentNontokenSacrificeThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Lorehold Charm", 1, OpponentWordings.EachOpponent, 1)]
    public async Task LoreholdCharmTakesOneArtifactFromEachOpponentTogether()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        var own = game.Place(game.Alice, "Mind Stone");
        var first = game.Place(game.Bob, "Darksteel Ingot");
        var second = game.Place(game.Carol, "Ornithopter");
        var spare = game.Place(game.Carol, "Mind Stone");
        game.Script(game.Bob).QueueChoice(_ => [first]);
        game.Script(game.Carol).QueueChoice(options =>
        {
            first.Zone.Should().Be(ZoneType.Battlefield);
            options.Should().BeEquivalentTo(new[] { second, spare });
            return [second];
        });
        var charm = game.Place(game.Alice, "Lorehold Charm", ZoneType.Hand);
        game.AddMana(game.Alice, "RW");
        game.Script(game.Alice).QueueMode(0);
        (await game.CastAsync(game.Alice, charm)).Should().BeTrue();
        await game.ResolveAsync();

        own.Zone.Should().Be(ZoneType.Battlefield);
        spare.Zone.Should().Be(ZoneType.Battlefield);
        first.Zone.Should().Be(ZoneType.Graveyard);
        second.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    [ThreeSeatProof("Blasphemous Edict", 2, OpponentWordings.EachPlayer)]
    public async Task BlasphemousEdictCountsAllSeatsAndEachSeatSacrificesItsCreatures()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        var creatures = game.Players.ToDictionary(player => player, player =>
            Enumerable.Range(0, 4).Select(_ => game.Place(player, "Grizzly Bears")).ToArray());
        var land = game.Place(game.Carol, "Forest");
        var edict = game.Place(game.Alice, "Blasphemous Edict", ZoneType.Hand);
        game.AddMana(game.Alice, "B");

        IEnumerable<CastOption> AlternateCasts()
        {
            var context = game.Context();
            var dryRun = new OfferDryRun(context, game.Services.Effects);
            return CastOptions.Candidates(game.Alice, context, edict)
                .Where(cast => cast.Alternative is PrintedAlternativeCost)
                .Select(dryRun.Offer).OfType<CastOption>();
        }

        AlternateCasts().Should().BeEmpty("twelve creatures do not open the alternate price");

        var thirteenth = game.Place(game.Carol, "Grizzly Bears");
        var cast = AlternateCasts().Should().ContainSingle().Which;
        var action = new PriorityAction.CastSpell(edict, [], AlternativeCost: cast.Alternative) { PermissionOfferId = cast.Id };
        (await game.ActAsync(game.Alice, action)).Should().BeTrue("one more creature opens the printed price");
        await game.ResolveAsync();

        creatures.Values.SelectMany(cards => cards).Should().OnlyContain(card => card.Zone == ZoneType.Graveyard);
        thirteenth.Zone.Should().Be(ZoneType.Graveyard);
        land.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Fact]
    [ThreeSeatProof("Susurian Dirgecraft", 1, OpponentWordings.EachOpponent)]
    public async Task SusurianDirgecraftTakesOneNontokenCreatureFromEachOpponent()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        var own = game.Place(game.Alice, "Grizzly Bears");
        var first = game.Place(game.Bob, "Grizzly Bears");
        var second = game.Place(game.Carol, "Runeclaw Bear");
        var spare = game.Place(game.Carol, "Hill Giant");
        game.Script(game.Bob).QueueChoice(_ => [first]);
        game.Script(game.Carol).QueueChoice(options =>
        {
            first.Zone.Should().Be(ZoneType.Battlefield, "both players choose before either sacrifices");
            options.Should().BeEquivalentTo(new[] { second, spare });
            return [second];
        });

        var ship = game.Place(game.Alice, "Susurian Dirgecraft", ZoneType.Hand);
        game.AddMana(game.Alice, "CCCCB");
        (await game.CastAsync(game.Alice, ship)).Should().BeTrue();
        await game.ResolveAsync();

        ship.Zone.Should().Be(ZoneType.Battlefield);
        own.Zone.Should().Be(ZoneType.Battlefield);
        spare.Zone.Should().Be(ZoneType.Battlefield);
        first.Zone.Should().Be(ZoneType.Graveyard);
        second.Zone.Should().Be(ZoneType.Graveyard);
    }
}
