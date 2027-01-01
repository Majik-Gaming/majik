using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GroupDamageTogetherInAGameTests
{
    private static void Seat(TestGame game, bool client) => game.SetAgent(game.Alice, client
        ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 173))
        : new HeuristicBotAgent());

    public static TheoryData<int, bool> Tables => new() { { 2, false }, { 2, true }, { 4, false }, { 4, true } };

    // Converge (CR 106.1, 601.2h): the bot pays an entry ability's colors as it does a sorcery's, with more lands than it needs.
    [Theory]
    [MemberData(nameof(Tables))]
    public async Task ABotSpendsEveryColorOnRadiantEpicure(int seats, bool client)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var epicure = game.Place(game.Alice, "Radiant Epicure", ZoneType.Hand);
        foreach (var land in new[] { "Swamp", "Swamp", "Swamp", "Swamp", "Plains", "Island", "Mountain", "Forest" })
            game.Place(game.Alice, land);
        Seat(game, client);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, epicure.Zone);
        Assert.Equal(25, game.Alice.LifeTotal);
        Assert.All(game.Players.Skip(1), player => Assert.Equal(15, player.LifeTotal));
    }

    // The bot casts a sweep that takes more from the other side than from its own, and holds one that does not.
    [Theory]
    [MemberData(nameof(Tables))]
    public async Task ABotCastsASweepOnlyWhenTheOtherSideLosesMore(int seats, bool client)
    {
        foreach (var (card, mana) in new[]
        {
            ("Kaervek's Hex", "BBBB"), ("Hail Storm", "GGG"), ("Baki's Curse", "UUUU"), ("Corpse Explosion", "BRR"),
            ("Calamitous Cave-In", "RRRR"), ("Structural Assault", "RRRRR"), ("Skyreaping", "GG"),
        })
        {
            Assert.True(await Casts(seats, client, card, mana, theirs: true), card + " is held with their side to hit");
            Assert.False(await Casts(seats, client, card, mana, theirs: false), card + " is cast at the bot's own side");
        }
    }

    // One side has the creatures the sentence names; Hail Storm's are the ones attacking, so without an attack it only
    // hits the bot.
    private static async Task<bool> Casts(int seats, bool client, string card, string mana, bool theirs)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, card, ZoneType.Hand);
        var owner = theirs ? Other(game, seats) : game.Alice;
        var creatures = new[] { "First", "Second" }.Select(name => Creature(game, owner, name, toughness: 1,
            keywords: card == "Skyreaping" ? ["Flying"] : [])).ToArray();
        if (card == "Skyreaping") game.Place(game.Alice, "Leatherback Baloth");
        if (card == "Corpse Explosion") game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        if (card == "Calamitous Cave-In")
            Fixture(game, game.Alice, Majik.Core.Definitions.CardDefinition.Land("Fixture Cave")
                .WithSubtype(Majik.Core.Cards.Types.CardSubtype.Cave));
        if (card == "Structural Assault") game.Place(game.Bob, "Ornithopter");
        if (card == "Baki's Curse")
            foreach (var creature in creatures) ((Permanent)game.Place(game.Alice, "Pacifism")).AttachTo(creature);
        if (card == "Hail Storm" && theirs) game.SetTurn(owner, Majik.Core.StateMachine.StepStateType.DeclareAttackers);
        game.AddMana(game.Alice, mana);
        Seat(game, client);

        if (card == "Hail Storm" && theirs)
        {
            var combat = game.Game.BeginCombat(owner);
            combat.DeclareAttackers([.. creatures.Select(attacker => new AttackerDeclaration(attacker, game.Alice))]);
        }
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        return spell.Zone != ZoneType.Hand;
    }

    // The colors are chosen for the trade: one damage takes their creatures and leaves the bot's, three would not.
    [Theory]
    [MemberData(nameof(Tables))]
    public async Task ABotSpendsOnlyTheColorsThatSpareItsOwnCreature(int seats, bool client)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, "Radiant Flames", ZoneType.Hand);
        foreach (var land in new[] { "Mountain", "Plains", "Island", "Mountain", "Mountain" }) game.Place(game.Alice, land);
        var own = Creature(game, game.Alice, "Own", toughness: 2);
        var theirs = new[] { "First", "Second" }.Select(name => Creature(game, Other(game, seats), name, toughness: 1)).ToArray();
        Seat(game, client);

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(ZoneType.Battlefield, own.Zone);
        Assert.All(theirs, creature => Assert.Equal(ZoneType.Graveyard, creature.Zone));
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task ABotPaysTheXThatTakesTheirFlyers(int seats, bool client)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, "Tropical Storm", ZoneType.Hand);
        var flyer = Creature(game, Other(game, seats), "Flyer", toughness: 3, keywords: "Flying");
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Forest");
        Seat(game, client);

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal((ZoneType.Graveyard, ZoneType.Graveyard), (spell.Zone, flyer.Zone));
    }

    // The player whose creatures are hit is the opponent who loses the most, and never the bot.
    [Theory]
    [MemberData(nameof(Tables))]
    public async Task ABotTargetsThePlayerWhoLosesTheMost(int seats, bool client)
    {
        foreach (var (card, mana) in new[]
        {
            ("Simoon", "RG"), ("Radiating Lightning", "RRRR"), ("Chandra's Fury", "RRRRR"), ("Seismic Wave", "RRR"),
        })
        {
            using var game = Table(seats);
            game.SetTurn(game.Alice);
            var spell = game.Place(game.Alice, card, ZoneType.Hand);
            var own = Creature(game, game.Alice, "Own", toughness: 1);
            var few = Creature(game, game.Bob, "Few", toughness: 1);
            var many = seats == 4 ? new[] { "First", "Second" }.Select(name => Creature(game, game.Carol, name, toughness: 1)).ToArray()
                : [few];
            game.AddMana(game.Alice, mana);
            Seat(game, client);

            await game.ResolveAsync().WaitAsync(HangGuard.Bound);

            Assert.True(spell.Zone == ZoneType.Graveyard, card + " is not cast");
            Assert.All(many, creature => Assert.True(creature.Zone == ZoneType.Graveyard, card + " spares the most creatures"));
            Assert.True(own.Zone == ZoneType.Battlefield, card + " hits the bot's creature");
        }
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task ABotHoldsSimoonWithNothingToTake(int seats, bool client)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, "Simoon", ZoneType.Hand);
        Creature(game, game.Alice, "Own", toughness: 1);
        Creature(game, game.Bob, "Large", toughness: 5);
        game.AddMana(game.Alice, "RG");
        Seat(game, client);

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(ZoneType.Hand, spell.Zone);
    }

    // Brigid's tap is spent on the attackers it takes, and on nothing outside combat.
    [Theory]
    [MemberData(nameof(Tables))]
    public async Task ABotTapsBrigidOnlyForCreaturesItTakes(int seats, bool client)
    {
        foreach (var attacks in new[] { true, false })
        {
            using var game = Table(seats);
            var foe = Other(game, seats);
            var brigid = (Permanent)game.Place(game.Alice, "Brigid, Hero of Kinsbaile");
            brigid.ClearSummoningSickness();
            var attackers = new[] { "First", "Second" }.Select(name => Creature(game, foe, name, toughness: 2)).ToArray();
            game.SetTurn(foe, Majik.Core.StateMachine.StepStateType.DeclareAttackers);
            if (attacks)
                game.Game.BeginCombat(foe).DeclareAttackers([.. attackers.Select(attacker => new AttackerDeclaration(attacker, game.Alice))]);
            Seat(game, client);

            await game.ResolveAsync().WaitAsync(HangGuard.Bound);

            Assert.Equal(attacks, brigid.IsTapped);
            Assert.All(attackers, creature => Assert.Equal(attacks ? ZoneType.Graveyard : ZoneType.Battlefield, creature.Zone));
        }
    }
}
