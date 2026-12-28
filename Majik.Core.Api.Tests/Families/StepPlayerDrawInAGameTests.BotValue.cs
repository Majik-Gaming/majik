using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What the two bots do with a permanent that gives cards to other players, or costs them life each turn.</summary>
public sealed partial class StepPlayerDrawInAGameTests
{
    public static TheoryData<bool, int> BotsAtTables => new() { { false, 2 }, { true, 2 }, { false, 4 }, { true, 4 } };

    [Theory]
    [MemberData(nameof(BotsAtTables))]
    public async Task BothBotsWeighTheirShareAgainstTheAverageOpponent(bool desktop, int seats)
    {
        // Three opponents draw three cards for the bot's one, and spend them on each other too.
        Assert.Equal(ZoneType.Battlefield, await Casts(desktop, seats, Mine, ownHand: 4, foeHand: 5));
        Assert.Equal(ZoneType.Hand, await Casts(desktop, seats, Mine, ownHand: 5, foeHand: 4));
        // A body is worth casting at parity, not to refill an empty-handed table.
        Assert.Equal(ZoneType.Battlefield, await Casts(desktop, seats, "Kami of the Crescent Moon", ownHand: 4, foeHand: 4));
        Assert.Equal(ZoneType.Hand, await Casts(desktop, seats, "Kami of the Crescent Moon", ownHand: 5, foeHand: 0));
    }

    [Theory]
    [MemberData(nameof(BotsAtTables))]
    public async Task BothBotsHoldADrawThatWouldFinishThem(bool desktop, int seats)
    {
        Assert.Equal(ZoneType.Hand, await Casts(desktop, seats, Mine, foeHand: 7, ownLibrary: 1));
        // An opponent's Nekusar deals damage for the turn's draw and for the additional one.
        Assert.Equal(ZoneType.Hand, await Casts(desktop, seats, Mine, foeHand: 7, life: 2, foeHas: "Nekusar, the Mindrazer"));
        Assert.Equal(ZoneType.Battlefield, await Casts(desktop, seats, Mine, foeHand: 7, life: 3, foeHas: "Nekusar, the Mindrazer"));
    }

    [Theory]
    [MemberData(nameof(BotsAtTables))]
    public async Task BothBotsGiveSevenCardsForASpellOnlyToFinishOrHurtTheOpponents(bool desktop, int seats)
    {
        const string fruition = "Forced Fruition";
        Assert.Equal(ZoneType.Hand, await Casts(desktop, seats, fruition, foeHand: 5));
        Assert.Equal(ZoneType.Hand, await Casts(desktop, seats, fruition, foeHand: 7));
        Assert.Equal(ZoneType.Battlefield, await Casts(desktop, seats, fruition, foeHand: 5, foeLibrary: 14));
        Assert.Equal(ZoneType.Battlefield, await Casts(desktop, seats, fruition, foeHand: 5, has: "Nekusar, the Mindrazer"));
        // One short library doesn't pay for the cards the other two opponents would get.
        if (seats == 4)
            Assert.Equal(ZoneType.Hand, await Casts(desktop, seats, fruition, foeHand: 5, foeLibrary: 14, shortLibraries: 1));
    }

    [Theory]
    [MemberData(nameof(BotsAtTables))]
    public async Task BothBotsHoldAPermanentWhoseNextStepTakesTheirLastLife(bool desktop, int seats)
    {
        Assert.Equal(ZoneType.Hand, await Casts(desktop, seats, "Nim Abomination", life: 3));
        Assert.Equal(ZoneType.Battlefield, await Casts(desktop, seats, "Nim Abomination", life: 4));
        Assert.Equal(ZoneType.Hand, await Casts(desktop, seats, "Dross Harvester", life: 4));
        Assert.Equal(ZoneType.Battlefield, await Casts(desktop, seats, "Dross Harvester", life: 5));
    }

    [Theory]
    [MemberData(nameof(BotsAtTables))]
    public async Task BothBotsAttackWithNimAbominationRatherThanLoseTheirLastLife(bool desktop, int seats)
    {
        Assert.True(await Attacks(life: 3, "Colossal Dreadmaw"));
        Assert.False(await Attacks(life: 20, "Colossal Dreadmaw"));
        Assert.True(await Attacks(life: 20, "Grizzly Bears"));

        async Task<bool> Attacks(int life, string blocker)
        {
            using var game = Stocked(seats);
            var self = game.Alice;
            var nim = (Permanent)game.Place(self, "Nim Abomination");
            foreach (var foe in game.Players.Skip(1)) game.Place(foe, blocker);
            self.LoseLife(self.LifeTotal - life);
            game.SetAgent(self, StepBot(game, desktop));
            await game.RunTurnAsync(self);
            Assert.False(self.HasLost);
            Assert.Equal(nim.IsTapped || nim.Zone == ZoneType.Graveyard ? life : life - 3, self.LifeTotal);
            return nim.IsTapped || nim.Zone == ZoneType.Graveyard;
        }
    }

    private static async Task<ZoneType> Casts(bool desktop, int seats, string name, int ownHand = 0, int foeHand = 0,
        int life = 20, int ownLibrary = 40, int foeLibrary = 40, int shortLibraries = 3, string? has = null, string? foeHas = null)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var self = game.Alice;
        var card = game.Place(self, name, ZoneType.Hand);
        Fill(self, ownHand, ownLibrary);
        for (var i = 1; i < seats; i++) Fill(game.Players[i], foeHand, i <= shortLibraries ? foeLibrary : 40);
        if (has is not null) game.Place(self, has);
        if (foeHas is not null) game.Place(game.Bob, foeHas);
        foreach (var land in new[] { "Island", "Swamp", "Plains" })
            for (var i = 0; i < 4; i++) game.Place(self, land);
        self.LoseLife(self.LifeTotal - life);
        game.SetTurn(self);
        game.SetAgent(self, StepBot(game, desktop));
        await game.ResolveAsync();
        return card.Zone;

        void Fill(Majik.Core.Players.Player player, int hand, int library)
        {
            // Nobody has green mana, so a hand stays as dealt.
            for (var i = 0; i < hand; i++) game.Place(player, "Colossal Dreadmaw", ZoneType.Hand);
            for (var i = 0; i < library; i++) game.Place(player, "Island", ZoneType.Library);
        }
    }
}
