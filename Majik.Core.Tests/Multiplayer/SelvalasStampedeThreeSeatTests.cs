using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>CR 701.38a — Selvala's Stampede at three seats: each of the three players votes once, and the caster's outcomes
/// count all three votes.</summary>
public class SelvalasStampedeThreeSeatTests
{
    private readonly TestGame _game = new(carol: new());

    [Fact]
    [ThreeSeatProof("Selvala's Stampede", 1, OpponentWordings.EachPlayer)]
    public async Task EachOfThreePlayersVotesAndTheCasterTakesTheOutcomes()
    {
        var voters = new List<string>();
        _game.Services.Decisions.Decided += entry =>
        {
            if (entry.Decision is DeclarativeChoice { Request.Vote: not null } vote) voters.Add(vote.For.Name);
        };
        _game.Script(_game.Alice).QueueChoice(_ => ["free"]);
        _game.Script(_game.Bob).QueueChoice(_ => ["wild"]);
        _game.Script(_game.Carol).QueueChoice(_ => ["wild"]);
        var first = _game.Place(_game.Alice, "Grizzly Bears", ZoneType.Library);
        var second = _game.Place(_game.Alice, "Hill Giant", ZoneType.Library);
        var held = _game.Place(_game.Alice, "Forest", ZoneType.Hand);
        _game.Script(_game.Alice).QueueChoice(_ => [held]);
        var theirs = _game.Place(_game.Bob, "Grizzly Bears", ZoneType.Library);
        var spell = _game.Place(_game.Alice, "Selvala's Stampede", ZoneType.Hand);
        _game.AddMana(_game.Alice, "4GG");

        (await _game.CastAsync(_game.Alice, spell)).Should().BeTrue();
        await _game.ResolveAsync();

        voters.Should().Equal("Alice", "Bob", "Carol");
        foreach (var card in new Card[] { first, second, held }) card.Zone.Should().Be(ZoneType.Battlefield);
        theirs.Zone.Should().Be(ZoneType.Library);
    }
}
