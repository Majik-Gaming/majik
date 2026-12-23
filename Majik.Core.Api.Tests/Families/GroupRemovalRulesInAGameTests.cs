using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The rules around a destroyed or exiled group, on the cards of <see cref="GroupRemovalActivationInAGameTests"/>: who may
/// activate and when (CR 302.6), the mana value of a permanent as it is now (CR 202.3), whose creatures "you don't control"
/// names at two and four seats (CR 109.5), regeneration (CR 701.19c), what returns while the group leaves, commanders
/// (CR 903.9a), and when each bot uses such an ability.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("whether each source may be activated on the turn it enters (CR 302.6), which WholeCards does not ask")]
public sealed class GroupRemovalRulesInAGameTests
{
    private const string Disk = "Nevinyrral's Disk";
    private const string Magus = "Magus of the Disk";
    private const string Teroh = "Major Teroh";

    private static TestGame Table(int seats) => new(new TestSeat(), new TestSeat(),
        seats > 2 ? new TestSeat() : null, dave: seats > 3 ? new TestSeat() : null, playersGame: true);

    private static Permanent Put(TestGame game, Player seat, string name) => (Permanent)game.Place(seat, name);

    private static ActivatedAbility Only(Permanent source) => source.Abilities.OfType<ActivatedAbility>().Single();

    private static async Task CastAndResolve(TestGame game, string name, string mana, params object[] targets)
    {
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        (await game.CastAsync(game.Alice, spell, targets)).Should().BeTrue(name);
        await game.ResolveAsync();
    }

    private static async Task Use(TestGame game, Permanent source, string mana)
    {
        source.ClearSummoningSickness();
        game.AddMana(game.Alice, mana);
        (await game.ActivateAsync(game.Alice, Only(source))).Should().BeTrue(source.Name);
        await game.ResolveAsync();
    }

    // CR 302.6: {T} waits for a creature's controller to begin a turn with it; an artifact does not wait, only untaps.
    [Theory]
    [InlineData(Disk, "1", true)]
    [InlineData(Magus, "1", false)]
    [InlineData("Nova Cleric", "2W", false)]
    [InlineData(Teroh, "3WWW", true)]
    public async Task OnTheTurnItEnters_OnlyATapOfACreatureWaits(string name, string mana, bool activates)
    {
        using var game = Table(2);
        var source = (Permanent)await game.EnterAsync(game.Alice, name);
        source.IsTapped.Should().Be(name is Disk or Magus);
        game.AddMana(game.Alice, mana);
        if (source.IsTapped)
        {
            (await game.ActivateAsync(game.Alice, Only(source))).Should().BeFalse("it is tapped");
            source.Untap();
        }

        (await game.ActivateAsync(game.Alice, Only(source))).Should().Be(activates);
    }

    [Fact]
    public async Task CullingSun_ReadsTheManaValueEachCreatureHasNow()
    {
        using var game = Table(2);
        // {X}{X} is 0 on the battlefield (CR 202.3e), a token with no mana cost is 0 (CR 202.3b, 111.4), a transformed
        // permanent has its front face's (CR 202.3b), and a face-down one is 0 (CR 708.2a).
        var ballista = Put(game, game.Bob, "Walking Ballista");
        ballista.Counters.Add(CounterType.PlusOnePlusOne, 5);
        var token = TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec("Wurm", 6, 6,
            Subtypes: [CardSubtype.Wurm], Colors: [ManaColor.Green]), game.Bob, game.Services.Zones);
        var delver = Put(game, game.Bob, "Delver of Secrets");
        ((Card)delver).MdfcState!.Transform();
        var wurm = Put(game, game.Bob, "Craw Wurm");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        // A copy has the mana value of what it copies: each of these two has the other's (CR 707.2).
        var smallNow = Put(game, game.Bob, "Craw Wurm");
        var bigNow = Put(game, game.Bob, "Grizzly Bears");
        using (game.Game.EnterScope())
        {
            CopyEffects.RegisterCopy(game.Services.Effects, smallNow, bears);
            CopyEffects.RegisterCopy(game.Services.Effects, bigNow, wurm);
        }

        game.Place(game.Bob, "Craw Wurm", ZoneType.Library);
        var exiled = Put(game, game.Bob, "Craw Wurm");
        await CastAndResolve(game, "Reality Shift", "1U", exiled);
        var manifested = game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsFaceDown);

        await CastAndResolve(game, "Culling Sun", "2WWB");

        foreach (var gone in new[] { ballista, delver, bears, smallNow, manifested })
            gone.Zone.Should().Be(ZoneType.Graveyard);
        foreach (var stays in new[] { wurm, bigNow }) stays.Zone.Should().Be(ZoneType.Battlefield);
        game.Bob.Zones.Battlefield.GetCards().Should().NotContain(token).And.HaveCount(2);
    }

    [Fact]
    public async Task Granulate_TakesTreasuresAndCreaturesButNoLandAndNothingAboveFour()
    {
        using var game = Table(4);
        var treasure = TokenFactory.CreateTreasure(game.Carol, game.Services.Zones);
        var ornithopter = Put(game, game.Bob, "Ornithopter");
        var land = Put(game, game.Bob, "Seat of the Synod");
        var lotus = Put(game, game.Carol, "Gilded Lotus");
        var disk = Put(game, game.Alice, Disk);
        var bears = Put(game, game.Bob, "Grizzly Bears");
        // A Metamorph ({3}{U/P}) that is a copy of the Lotus has mana value 5, not 4 (CR 202.3, 707.2).
        game.Script(game.Alice).QueueFromPile(lotus);
        var copy = (Permanent)await game.EnterAsync(game.Alice, "Phyrexian Metamorph");
        game.Services.Effects.Compute(copy).Name.Should().Be("Gilded Lotus");

        await CastAndResolve(game, "Granulate", "2RR");

        foreach (var gone in new[] { ornithopter, disk }) gone.Zone.Should().Be(ZoneType.Graveyard, gone.Name);
        game.Carol.Zones.Battlefield.GetCards().Should().NotContain(treasure);
        foreach (var stays in new[] { land, lotus, bears, copy }) stays.Zone.Should().Be(ZoneType.Battlefield, stays.Name);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PlagueWind_TakesWhatOthersControl_WhoeverOwnsIt_ThroughAShield_NotThroughIndestructible(int seats)
    {
        using var game = Table(seats);
        var last = game.Players[^1];
        var stolenByMe = Put(game, last, "Grizzly Bears");
        var stolenFromMe = Put(game, game.Alice, "Grizzly Bears");
        using (game.Game.EnterScope())
        {
            game.Services.Effects.Register(ControlEffects.Gain(stolenByMe, game.Alice));
            game.Services.Effects.Register(ControlEffects.Gain(stolenFromMe, last));
        }

        var mine = Put(game, game.Alice, "Walking Corpse");
        var theirs = game.Players.Skip(1).Select(seat => Put(game, seat, "Craw Wurm")).ToList();
        foreach (var wurm in theirs) ((Creature)wurm).AddRegenerationShield();
        var myr = Put(game, last, "Darksteel Myr");

        await CastAndResolve(game, "Plague Wind", "7BB");

        stolenByMe.Zone.Should().Be(ZoneType.Battlefield, "its caster controls it");
        mine.Zone.Should().Be(ZoneType.Battlefield);
        myr.Zone.Should().Be(ZoneType.Battlefield, "indestructible (CR 702.12b)");
        game.Alice.Zones.Graveyard.GetCards().Should().Contain(stolenFromMe, "its owner's graveyard (CR 400.3)");
        foreach (var wurm in theirs) wurm.Zone.Should().Be(ZoneType.Graveyard, "it can't be regenerated (CR 701.19c)");
    }

    [Fact]
    public async Task Shatterstorm_IgnoresAShield_TakesArtifactLandsAndItsCastersOwn()
    {
        using var game = Table(4);
        var shielded = (Creature)Put(game, game.Carol, "Ornithopter");
        shielded.AddRegenerationShield();
        var land = Put(game, game.Bob, "Seat of the Synod");
        var mine = Put(game, game.Alice, "Sol Ring");
        var myr = Put(game, game.Players[3], "Darksteel Myr");

        await CastAndResolve(game, "Shatterstorm", "2RR");

        foreach (var gone in new Permanent[] { shielded, land, mine }) gone.Zone.Should().Be(ZoneType.Graveyard, gone.Name);
        myr.Zone.Should().Be(ZoneType.Battlefield);
    }

    // What comes back because the group left was not part of it (CR 608.2c, 610.3, 702.93a).
    [Fact]
    public async Task Disk_WhatReturnsBecauseTheGroupLeft_Stays_AndArtifactWatchersThatLeaveSeeEveryArtifact()
    {
        using var game = Table(2);
        var disk = Put(game, game.Alice, Disk);
        var wolf = Put(game, game.Bob, "Young Wolf");
        var ring = Put(game, game.Bob, "Sol Ring");
        var disciple = Put(game, game.Bob, "Disciple of the Vault");
        var hidden = Put(game, game.Alice, "Craw Wurm");
        game.Script(game.Bob).QueueTargets([hidden]);
        var oblivion = (Permanent)await game.EnterAsync(game.Bob, "Oblivion Ring");
        await game.ResolveAsync();
        hidden.Zone.Should().Be(ZoneType.Exile);
        for (var i = 0; i < 2; i++)
        {
            game.Script(game.Bob).QueueTargets([game.Alice]);
            game.Script(game.Bob).QueueYesNo(true);
        }

        await Use(game, disk, "1");

        foreach (var gone in new[] { disk, ring, disciple, oblivion }) gone.Zone.Should().Be(ZoneType.Graveyard, gone.Name);
        wolf.Zone.Should().Be(ZoneType.Battlefield, "undying");
        wolf.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        hidden.Zone.Should().Be(ZoneType.Battlefield, "Oblivion Ring left");
        game.Alice.LifeTotal.Should().Be(18, "the Disk and the Sol Ring died with the Disciple (CR 603.10a)");
    }

    // A land that is a creature now is destroyed as one (CR 613), and an Aura leaves with what it enchants.
    [Fact]
    public async Task Disk_ReadsTypesAsTheyAreNow()
    {
        using var game = Table(2);
        var disk = Put(game, game.Alice, Disk);
        var vault = Put(game, game.Bob, "Mutavault");
        var idle = Put(game, game.Bob, "Mutavault");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var aura = Put(game, game.Bob, "Pacifism");
        using (game.Game.EnterScope()) aura.AttachTo(bears);
        game.AddMana(game.Bob, "1");
        (await game.ActivateAsync(game.Bob, vault.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility))).Should().BeTrue();
        await game.ResolveAsync();

        await Use(game, disk, "1");

        vault.Zone.Should().Be(ZoneType.Graveyard);
        idle.Zone.Should().Be(ZoneType.Battlefield);
        aura.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 903.9a: each owner is asked once their commander is in the graveyard or exile.
    [Theory]
    [InlineData(Disk, "1", ZoneType.Graveyard)]
    [InlineData(Teroh, "3WWW", ZoneType.Exile)]
    public async Task ACommanderInTheGroup_GoesWhereItsOwnerSays(string card, string mana, ZoneType otherwise)
    {
        const string captain = "Drana, Kalastria Bloodchief";
        static TestSeat Seat() => new(Commanders: [captain]);
        using var game = new TestGame(Seat(), Seat(), Seat(), dave: Seat(), format: GameFormat.Commander);
        var source = Put(game, game.Alice, card);
        var commanders = game.Players.Skip(1).Select(seat => game.Place(seat, (Permanent)game.CommandersOf(seat)[0])).ToList();
        var moved = game.Record<CardMovedEvent>();
        game.Script(game.Bob).QueueYesNo(true);
        game.Script(game.Carol).QueueYesNo(false);
        game.Script(game.Players[3]).QueueYesNo(true);

        await Use(game, source, mana);

        commanders.Select(commander => commander.Zone).Should().Equal(ZoneType.Command, otherwise, ZoneType.Command);
        moved.Where(e => e.FromZone == ZoneType.Battlefield && commanders.Contains(e.Card)).Select(e => e.ToZone)
            .Should().Equal(Enumerable.Repeat(otherwise, 3));
    }

    // The bots use it when it takes more from their opponents than from them, and not otherwise.
    [Theory]
    [Tables]
    public async Task EachBot_ActivatesWhenItsOpponentsLoseMore(bool client, int seats, bool ahead)
    {
        TestSeat Stocked() => new(Deck: [.. Enumerable.Repeat("Island", 12)]);
        using var game = new TestGame(Stocked(), Stocked(), seats > 2 ? Stocked() : null, dave: seats > 3 ? Stocked() : null);
        var disk = Put(game, game.Alice, Disk);
        for (var i = 0; i < 2; i++) Put(game, game.Alice, "Forest");
        var big = ahead ? game.Alice : game.Players[^1];
        for (var i = 0; i < 3; i++) Put(game, big, "Craw Wurm");
        Put(game, ahead ? game.Players[^1] : game.Alice, "Grizzly Bears");
        if (!client)
        {
            // The engine's bot proposes an ability only while the mana for it is floating.
            game.SetTurn(game.Alice);
            game.AddMana(game.Alice, "1");
            var action = await new HeuristicBotAgent().ChoosePriorityActionAsync(game.Context(game.Alice), default);
            (action is PriorityAction.ActivateAbility { Ability.Source: var source } && ReferenceEquals(source, disk)).Should().Be(!ahead);
            return;
        }

        var activated = game.Record<AbilityActivatedEvent>();
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Default")));

        await game.RunTurnAsync(game.Alice);

        activated.Count(e => ReferenceEquals(e.Ability.Source, disk)).Should().Be(ahead ? 0 : 1);
        disk.Zone.Should().Be(ahead ? ZoneType.Battlefield : ZoneType.Graveyard);
    }

    private sealed class TablesAttribute : Xunit.Sdk.DataAttribute
    {
        public override IEnumerable<object[]> GetData(System.Reflection.MethodInfo testMethod) =>
            from client in new[] { true, false }
            from seats in new[] { 2, 4 }
            from ahead in new[] { true, false }
            select new object[] { client, seats, ahead };
    }
}
