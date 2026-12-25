using FluentAssertions;
using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>Project items 356242021 and 356386068: the one judge of a cast, at priority and for what is cast as something
/// resolves, for both bots, in real games.</summary>
[Trait("Category", "Guard")]
public sealed class BotCastJudgeTests
{
    public static TheoryData<bool, int> Bots => new() { { true, 2 }, { true, 4 }, { false, 2 }, { false, 4 } };

    private static TestGame Seated(bool clientBot, int seats, int life = 20)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 10)], Life: life);
        var other = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 10)]);
        var game = new TestGame(alice: deck, bob: other, carol: seats > 2 ? other : null, dave: seats > 3 ? other : null);
        foreach (var player in game.Players)
            game.SetAgent(player, clientBot
                ? new BotPlayerAgent(player, new BotConfig("Default"))
                : new HeuristicBotAgent());
        game.SetTurn(game.Alice);
        return game;
    }

    private static Card[] Lands(TestGame game, string name, int count) =>
        [.. Enumerable.Range(0, count).Select(_ => game.Place(game.Alice, name, ZoneType.Battlefield))];

    private static async Task CastExpertiseAsync(TestGame game)
    {
        var spell = game.Place(game.Alice, "Rishkar's Expertise", ZoneType.Hand);
        game.AddMana(game.Alice, "4GG");
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();
    }

    // ── at priority ──────────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task Murder_IsNotCast_WhenOnlyItsOwnCreatureCouldDie(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var own = game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield);
        Lands(game, "Swamp", 3);
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);

        await game.ResolveAsync();

        own.Zone.Should().Be(ZoneType.Battlefield);
        murder.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task WalkingBallista_IsNotCast_ForZero(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var ballista = game.Place(game.Alice, "Walking Ballista", ZoneType.Hand);

        await game.ResolveAsync();

        ballista.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task NightsWhisper_IsHeld_AtTwoLife(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats, life: 2);
        Lands(game, "Swamp", 2);
        var whisper = game.Place(game.Alice, "Night's Whisper", ZoneType.Hand);

        await game.ResolveAsync();

        whisper.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task NightsWhisper_IsHeld_WhenFree_AtTwoLife(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats, life: 2);
        var whisper = game.Place(game.Alice, "Night's Whisper", ZoneType.Hand);

        await CastExpertiseAsync(game);

        whisper.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task Pacifism_IsNotCast_WithOnlyItsOwnCreature(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield);
        Lands(game, "Plains", 2);
        var aura = game.Place(game.Alice, "Pacifism", ZoneType.Hand);

        await game.ResolveAsync();

        aura.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task Pacifism_GoesOnAnOpposingCreature(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield);
        var theirs = game.Place(game.Players[seats - 1], "Hill Giant", ZoneType.Battlefield);
        Lands(game, "Plains", 2);
        var aura = (Permanent)game.Place(game.Alice, "Pacifism", ZoneType.Hand);

        await game.ResolveAsync();

        aura.AttachedTo.Should().BeSameAs(theirs);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task Rancor_GoesOnItsOwnCreature_AndIsHeldWithout(bool clientBot, int seats)
    {
        foreach (var owned in new[] { false, true })
        {
            using var game = Seated(clientBot, seats);
            var own = owned ? game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield) : null;
            game.Place(game.Players[seats - 1], "Hill Giant", ZoneType.Battlefield);
            Lands(game, "Forest", 1);
            var aura = (Permanent)game.Place(game.Alice, "Rancor", ZoneType.Hand);

            await game.ResolveAsync();

            if (own is null) aura.Zone.Should().Be(ZoneType.Hand);
            else aura.AttachedTo.Should().BeSameAs(own);
        }
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AFreeAura_GoesOnTheRightSide(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var own = game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield);
        var aura = game.Place(game.Alice, "Pacifism", ZoneType.Hand);

        await CastExpertiseAsync(game);

        aura.Zone.Should().Be(ZoneType.Hand);
        own.Zone.Should().Be(ZoneType.Battlefield);
    }

    // ── cast as something resolves: which way (CR 601.2b, 608.2g) ────────────

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task MurderousRider_WithOnlyItsOwnCreature_EntersAsTheCreature(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var own = game.Place(game.Alice, "Centaur Courser", ZoneType.Battlefield);
        var rider = game.Place(game.Alice, "Murderous Rider", ZoneType.Hand);

        await CastExpertiseAsync(game);

        own.Zone.Should().Be(ZoneType.Battlefield);
        rider.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task MurderousRider_IsSwiftEnd_AgainstAnOpposingCreature(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var own = game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield);
        var theirs = game.Place(game.Players[seats - 1], "Hill Giant", ZoneType.Battlefield);
        var rider = game.Place(game.Alice, "Murderous Rider", ZoneType.Hand);

        await CastExpertiseAsync(game);

        theirs.Zone.Should().Be(ZoneType.Graveyard);
        own.Zone.Should().Be(ZoneType.Battlefield);
        rider.Zone.Should().Be(ZoneType.Exile);
        game.Alice.LifeTotal.Should().Be(18);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task WearAndTear_CastsTheUsefulHalf(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        var own = game.Place(game.Alice, "Bonesplitter", ZoneType.Battlefield);
        var theirs = game.Place(game.Players[seats - 1], "Glorious Anthem", ZoneType.Battlefield);
        var split = game.Place(game.Alice, "Wear // Tear", ZoneType.Hand);

        await CastExpertiseAsync(game);

        theirs.Zone.Should().Be(ZoneType.Graveyard);
        own.Zone.Should().Be(ZoneType.Battlefield);
        split.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ACardTooBigOnItsFront_IsCastTheWayThatFits(bool clientBot, int seats)
    {
        using var game = Seated(clientBot, seats);
        // Beck // Call is a card of mana value 8 in hand (CR 709.4d); Beck alone is 2.
        var split = game.Place(game.Alice, "Beck // Call", ZoneType.Hand);

        await CastExpertiseAsync(game);

        split.Zone.Should().Be(ZoneType.Graveyard);
    }
}
