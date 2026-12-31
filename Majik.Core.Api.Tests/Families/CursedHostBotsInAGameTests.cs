using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Tapping a permanent can cost its controller something: an Aura on it may drain
/// or damage them, destroy the land or shrink the creature (CR 603.2e). Both bots
/// count that before they pay with a land or tap a creature by attacking with it.
/// </summary>
[OwnCardRows("how both bots pay, attack and aim around each Aura, which the printed lines do not say")]
public sealed class CursedHostBotsInAGameTests
{
    private static TestSeat Seat(int life = 20) => new(Life: life, Deck: [.. Enumerable.Repeat("Plains", 12)]);

    private static TestGame Table(int seats, int life = 20, int bobLife = 20) => new(Seat(life), Seat(bobLife),
        carol: seats == 4 ? Seat() : null, dave: seats == 4 ? Seat() : null, seed: 7, playersGame: true);

    private static IPlayerAgent Bot(Player seat, bool desktop) => desktop
        ? new BotPlayerAgent(seat, new BotConfig("Default", RandomSeed: 83, Strategy: "heuristic"))
        : new HeuristicBotAgent();

    private static Permanent Attached(TestGame game, Player controller, string name, Permanent host)
    {
        var attachment = (Permanent)game.Place(controller, name);
        using var scope = game.Game.EnterScope();
        if (name == "Hawkeye's Bow") attachment.AttachTo(host); else attachment.AttachAura(host);
        Assert.Same(host, attachment.AttachedTo);
        return attachment;
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ABotKeepsATapPenaltyInHandWhenOnlyItsOwnPermanentsCouldCarryIt(int seats, bool desktop)
    {
        foreach (var name in new[] { "Spreading Algae", "Insolence", "Spirit Shackle", "Lust for War", "Blight",
                     "Psychic Venom", "Chronic Flooding", "Contaminated Ground" })
        {
            using var game = Table(seats);
            game.Place(game.Alice, "Swamp");
            game.Place(game.Alice, "Craw Wurm");
            var aura = game.Place(game.Alice, name, ZoneType.Hand);
            game.SetTurn(game.Alice);
            game.AddMana(game.Alice, "2UBBGR");
            game.SetAgent(game.Alice, Bot(game.Alice, desktop));

            await game.ResolveAsync();

            Assert.True(aura.Zone == ZoneType.Hand, $"{name} is in {aura.Zone}");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AmongEqualLandsTheBiggestThreatIsCursed_ButNotALandAlreadyDoomed(bool desktop)
    {
        using var game = Table(4);
        var threat = game.Players[^1];
        game.Place(game.Bob, "Swamp");
        Attached(game, game.Alice, "Blight", (Permanent)game.Place(threat, "Swamp"));
        var fresh = game.Place(threat, "Swamp");
        for (var i = 0; i < 3; i++) game.Place(threat, "Craw Wurm");
        var aura = (Permanent)game.Place(game.Alice, "Blight", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "BB");
        game.SetAgent(game.Alice, Bot(game.Alice, desktop));

        await game.ResolveAsync();

        Assert.Same(fresh, aura.AttachedTo);
    }

    [Theory]
    [InlineData("Psychic Venom", false)]
    [InlineData("Psychic Venom", true)]
    [InlineData("Contaminated Ground", false)]
    [InlineData("Contaminated Ground", true)]
    [InlineData("Blight", false)]
    [InlineData("Blight", true)]
    public async Task ABotPaysWithTheLandNobodyCursed(string name, bool desktop)
    {
        using var game = Table(2);
        var cursed = (Permanent)game.Place(game.Alice, "Swamp");
        Attached(game, game.Bob, name, cursed);
        var clean = (Permanent)game.Place(game.Alice, "Swamp");
        var spell = game.Place(game.Alice, "Typhoid Rats", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.SetAgent(game.Alice, Bot(game.Alice, desktop));

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, spell.Zone);
        Assert.True(clean.IsTapped);
        Assert.False(cursed.IsTapped);
    }

    [Theory]
    [InlineData("Psychic Venom", false)]
    [InlineData("Psychic Venom", true)]
    [InlineData("Contaminated Ground", false)]
    [InlineData("Contaminated Ground", true)]
    public async Task ABotDoesNotPayItsLastLifeByTappingACursedLand(string name, bool desktop)
    {
        using var game = Table(2, life: 2);
        var cursed = (Permanent)game.Place(game.Alice, "Swamp");
        Attached(game, game.Bob, name, cursed);
        var spell = game.Place(game.Alice, "Typhoid Rats", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.SetAgent(game.Alice, Bot(game.Alice, desktop));

        await game.ResolveAsync();

        Assert.Equal(2, game.Alice.LifeTotal);
        Assert.False(cursed.IsTapped);
        Assert.Equal(ZoneType.Hand, spell.Zone);
    }

    // CR 508.1f: attacking taps the creature, so its Aura answers the attack itself.
    [Theory]
    [InlineData("Insolence", 2, false)]
    [InlineData("Insolence", 2, true)]
    [InlineData("Spirit Shackle", 20, false)]
    [InlineData("Spirit Shackle", 20, true)]
    public async Task ABotKeepsACreatureHomeWhenTappingItWouldLoseTheGameOrTheCreature(string name, int life, bool desktop)
    {
        using var game = Table(2, life);
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Attached(game, game.Bob, name, creature);
        game.SetAgent(game.Alice, Bot(game.Alice, desktop));
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Empty(attacks);
        Assert.False(game.Alice.HasLost);
        Assert.True(creature.IsPresentOnBattlefield);
    }

    // CR 508.1f, 701.8a: the land is a creature for the turn and its own attack destroys it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotKeepsAnAnimatedLandHomeWhenItsAttackWouldDestroyIt(bool desktop)
    {
        using var game = Table(2);
        var land = (Permanent)game.Place(game.Alice, "Dryad Arbor");
        Attached(game, game.Bob, "Blight", land);
        game.SetAgent(game.Alice, Bot(game.Alice, desktop));
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Empty(attacks);
        Assert.True(land.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotAttacksIntoABlockerWhenTheTapItselfWins(bool desktop)
    {
        using var game = Table(2, bobLife: 1);
        Attached(game, game.Alice, "Hawkeye's Bow", (Permanent)game.Place(game.Alice, "Grizzly Bears"));
        game.Place(game.Bob, "Craw Wurm");
        game.SetAgent(game.Alice, Bot(game.Alice, desktop));

        await game.RunTurnAsync(game.Alice);

        Assert.True(game.Bob.HasLost);
    }

    // CR 111.7, 704.5d: the card returns to its owner's hand, a token copy ceases to exist.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyTheCardSpreadingAlgaeComesBack(bool token)
    {
        using var game = Table(4);
        var swamp = (Permanent)game.Place(game.Bob, "Swamp");
        var host = token ? (Permanent)game.Place(game.Carol, "Swamp") : swamp;
        var card = Attached(game, game.Alice, "Spreading Algae", swamp);
        var algae = card;
        if (token)
        {
            algae = await BuildContextAurasInAGameTests.CopyToken(game, card);
            using var scope = game.Game.EnterScope();
            algae.AttachAura(host);
        }

        using (game.Game.EnterScope()) Assert.True(Fx.Tap(host, host.Controller!));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, host.Zone);
        Assert.False(algae.IsPresentOnBattlefield);
        Assert.Equal(!token, game.Alice.Zones.Hand.GetCards().Contains(algae));
        Assert.Equal(token, card.IsPresentOnBattlefield);
    }
}
