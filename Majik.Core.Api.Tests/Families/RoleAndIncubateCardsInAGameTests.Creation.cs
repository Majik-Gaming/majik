using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Effects that change how many tokens are created, or what becomes of the host, while a spell makes a Role.</summary>
public sealed partial class RoleAndIncubateCardsInAGameTests
{
    private static async Task Cast(TestGame game, string name, string mana, params object[][] targets)
    {
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        foreach (var chosen in targets) game.Script(game.Alice).QueueTargets(chosen);
        game.AddMana(game.Alice, mana);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [])));
        await game.ResolveAsync();
    }

    /// <summary>CR 614.1a, 704.5z: twice as many Roles on each creature, of which one stays. Each Wicked Role that goes
    /// costs every opponent 1 life.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwiceTheRoles_OneStaysOnEachCreature(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.Place(game.Alice, "Anointed Procession");
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Hill Giant");
        var moves = game.Record<CardMovedEvent>();

        await Cast(game, "Become Brutes", "1R", [mine, theirs]);

        Assert.Equal(4, moves.Count(m => m.Card.Name == "Monster" && m.ToZone == ZoneType.Battlefield));
        Assert.Equal(2, Roles(game).Count);
        Assert.Equal(3, mine.GetEffectivePower());
        Assert.Equal(4, theirs.GetEffectivePower());

        await Cast(game, "Witch's Mark", "1R", [mine]);

        Assert.Equal("Wicked", Assert.Single(Roles(game), role => role.AttachedTo == mine).Name);
        Assert.All(game.Players, player => Assert.Equal(player == game.Alice ? 20 : 19, player.LifeTotal));
    }

    /// <summary>CR 303.4i, 614.1a: one more token comes with a Role that is created, one for each instruction, and none
    /// where no creature is left to attach a Role to.</summary>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(0, 0)]
    public async Task ExtraFood_ComesOnlyWithARoleThatIsCreated(int hosts, int roles)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Peregrin Took");
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, "Become Brutes", ZoneType.Hand);
        game.Script(game.Alice).QueueTargets(hosts == 1 ? [mine] : [mine, theirs]);
        game.AddMana(game.Alice, "1R");
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [])));
        if (hosts == 0)
        {
            game.Leave(mine, ZoneType.Hand);
            game.Leave(theirs, ZoneType.Hand);
        }
        await game.ResolveAsync();

        Assert.Equal(roles, Roles(game).Count);
        Assert.Equal(hosts == 0 ? 0 : 1, Tokens(game, token => token.Name == "Food Token").Count);
    }

    /// <summary>CR 303.4i, 400.7j: "it" gets the Role only if it is the creature that came back. It is none while its own
    /// ability says so, or when the move was stopped.</summary>
    [Theory]
    [InlineData("Grizzly Bears", null, true)]
    [InlineData("Grizzly Bears", "Grafdigger's Cage", false)]
    [InlineData("Thassa, God of the Sea", null, false)]
    public async Task ReturnTriumphant_GivesARoleOnlyToACreatureThatCameBack(string name, string? beside, bool role)
    {
        using var game = new TestGame();
        if (beside is not null) game.Place(game.Bob, beside);
        game.Place(game.Alice, "Hill Giant");
        var dead = (Permanent)game.Place(game.Alice, name, ZoneType.Graveyard);

        await Cast(game, "Return Triumphant", "1W", [dead]);

        Assert.Equal(beside is null ? ZoneType.Battlefield : ZoneType.Graveyard, dead.Zone);
        if (role) Assert.Same(dead, Assert.Single(Roles(game)).AttachedTo);
        else Assert.Empty(Roles(game));
    }
}
