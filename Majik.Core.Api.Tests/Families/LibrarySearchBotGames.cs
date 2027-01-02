using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[WholeCards.OwnCardRows("Both bots choose when to search and what to take in real games at two and four seats.")]
public sealed class LibrarySearchBotGames
{
    public static TheoryData<string, int, bool> Searches()
    {
        var cases = new TheoryData<string, int, bool>();
        foreach (var name in new[]
        {
            "Manipulate Fate", "Selective Memory", "Mana Severance", "Scouting Trek",
            "Buried Alive", "Demonic Tutor", "Diabolic Intent",
        })
        foreach (var seats in new[] { 2, 4 })
        foreach (var shipped in new[] { false, true })
            cases.Add(name, seats, shipped);

        return cases;
    }

    [Theory]
    [MemberData(nameof(Searches))]
    public async Task BotsChooseUsefulSearches(string name, int seats, bool shipped)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(new TestSeat(), new TestSeat(Life: 3), extra, dave: extra, playersGame: true);
        var you = game.Alice;
        game.Place(you, name, ZoneType.Hand);
        game.Place(you, "Grizzly Bears");
        var attacker = game.Place(you, "Hill Giant");
        game.Place(game.Bob, "Grizzly Bears");
        var token = name == "Diabolic Intent" ? TokenFactory.CreateOnBattlefield(
            new TokenFactory.TokenSpec(1, 1, [CardSubtype.Soldier], Colors: [ManaColor.White]), you, game.Services.Zones) : null;
        foreach (var land in new[] { "Swamp", "Swamp", "Mountain", "Island" })
            game.Place(you, land);

        string[] names = name switch
        {
            "Manipulate Fate" => ["Grizzly Bears", "Forest", "Island"],
            "Buried Alive" => ["Grizzly Bears", "Hill Giant", "Serra Angel", "Llanowar Elves", "Opt", "Mountain"],
            _ => ["Grizzly Bears", "Hill Giant", "Lightning Bolt", "Forest", "Swamp", "Mountain",
                "Island", "Llanowar Elves", "Serra Angel", "Plains", "Opt", "Rune-Scarred Demon"],
        };
        var cards = names.Select(card => game.Place(you, card, ZoneType.Library)).ToArray();
        game.SetTurn(you, turn: 3);
        game.AddMana(you, name switch
        {
            "Selective Memory" => "UUUU",
            "Scouting Trek" => "GG",
            "Mana Severance" or "Manipulate Fate" => "UU",
            "Buried Alive" => "BBB",
            _ => "BB",
        });
        var bot = Seat(game, shipped);

        var action = await bot.ChoosePriorityActionAsync(game.Context(you));
        if (name is not ("Demonic Tutor" or "Diabolic Intent"))
        {
            Assert.IsNotType<PriorityAction.CastSpell>(action);
            return;
        }

        var casts = game.Record<SpellCastEvent>();
        var moves = game.Record<CardMovedEvent>();
        Assert.IsType<PriorityAction.CastSpell>(action);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        if (token is not null)
        {
            Assert.Equal(ZoneType.Battlefield, attacker.Zone);
            Assert.DoesNotContain(token, you.Zones.Battlefield.CardsView);
        }
        var bolt = cards.Single(card => card.Name == "Lightning Bolt");
        Assert.Contains(moves, move => move.Card == bolt && move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Hand);
        Assert.Contains(casts, cast => cast.Spell.Card == bolt);
        Assert.True(game.Bob.HasLost);
    }

    [Theory]
    [InlineData(false, "Doom Blade")]
    [InlineData(true, "Doom Blade")]
    [InlineData(false, "Unsummon")]
    [InlineData(true, "Unsummon")]
    public async Task TutorTakesAnAnswerToNextTurnsLethalAttack(bool shipped, string answer)
    {
        using var game = new TestGame(new TestSeat(Life: 3, Deck: ["Hill Giant", answer, "Forest"]));
        var you = game.Alice;
        var tutor = game.Place(you, "Demonic Tutor", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(you, "Swamp");
        game.Place(you, "Mountain");
        game.Place(you, "Island");
        game.Place(you, "Grizzly Bears");
        game.Place(game.Bob, "Air Elemental");
        game.SetTurn(you, turn: 3);
        game.AddMana(you, "BB");

        var moves = game.Record<CardMovedEvent>();
        var cast = Assert.IsType<PriorityAction.CastSpell>(await Seat(game, shipped).ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(tutor, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Contains(moves, move => move.Card.Name == answer && move.ToZone == ZoneType.Hand);
    }

    [Theory]
    [InlineData("Grim Tutor", false)]
    [InlineData("Grim Tutor", true)]
    [InlineData("Behold the Beyond", false)]
    [InlineData("Behold the Beyond", true)]
    [InlineData("Circuitous Route", false)]
    [InlineData("Circuitous Route", true)]
    [InlineData("Reshape the Earth", false)]
    [InlineData("Reshape the Earth", true)]
    public async Task BotsKeepTheirResourcesWhenTheSearchCannotHelp(string name, bool shipped)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Opt", "Lightning Bolt", "Hill Giant", "Serra Angel"]));
        var you = game.Alice;
        var spell = game.Place(you, name, ZoneType.Hand);
        game.Place(you, "Hill Giant");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var banned = name is "Behold the Beyond" or "Grim Tutor";
        if (banned) game.Services.Effects.Register(RuleEffects.LimitLibrarySearch(blocker, topCards: 0));
        game.Place(you, "Lightning Bolt", ZoneType.Hand);
        game.SetTurn(you, turn: 3);
        game.AddMana(you, banned ? "BBBBBBB" : "GGGGGGGGG");

        var action = await Seat(game, shipped).ChoosePriorityActionAsync(game.Context(you));
        Assert.NotSame(spell, (action as PriorityAction.CastSpell)?.Card);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RampFindsTheColorTheHandNeeds(bool shipped)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest", "Forest", "Forest", "Mountain", "Opt"]));
        var you = game.Alice;
        var spell = game.Place(you, "Circuitous Route", ZoneType.Hand);
        game.Place(you, "Lightning Bolt", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(you, "Forest");

        var action = await Seat(game, shipped).ChoosePriorityActionAsync(game.Context(you));
        Assert.Same(spell, Assert.IsType<PriorityAction.CastSpell>(action).Card);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        Assert.Contains(you.Zones.Battlefield.CardsView, card => card.Name == "Mountain");
    }

    [Fact]
    public async Task TutorFindsTheMissingColorBeforeAnAffordableSpell()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Sign in Blood", "Mountain", "Forest"]));
        var you = game.Alice;
        var tutor = game.Place(you, "Demonic Tutor", ZoneType.Hand);
        game.Place(you, "Lightning Bolt", ZoneType.Hand);
        for (var i = 0; i < 3; i++) game.Place(you, "Swamp");
        game.AddMana(you, "BB");

        var moves = game.Record<CardMovedEvent>();
        var cast = Assert.IsType<PriorityAction.CastSpell>(await Seat(game, false).ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(tutor, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Contains(moves, move => move.Card.Name == "Mountain" && move.ToZone == ZoneType.Hand);
    }

    [Fact]
    public async Task QualifiedTutorIsHeldWhenItsDeckCannotHaveAMatch()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Opt", "Island", "Serra Angel"]));
        var you = game.Alice;
        var tutor = game.Place(you, "Open the Armory", ZoneType.Hand);
        game.AddMana(you, "WW");

        var action = await Seat(game, true).ChoosePriorityActionAsync(game.Context(you));
        Assert.NotSame(tutor, (action as PriorityAction.CastSpell)?.Card);
    }

    [Fact]
    public async Task QualifiedTutorCanFindAChangeling()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Changeling Outcast", "Island", "Opt"]));
        var you = game.Alice;
        Seat(game, true);
        game.Enter(you, "Goblin Matron");

        await game.ResolveAsync();

        Assert.Contains(you.Zones.Hand.CardsView, card => card.Name == "Changeling Outcast");
    }

    public static TheoryData<int, int?, bool, bool> DrawsAfterSearch()
    {
        var cases = new TheoryData<int, int?, bool, bool>();
        foreach (var shipped in new[] { false, true })
        {
            foreach (var size in new[] { 0, 1, 2, 3, 4, 20 }) cases.Add(size, null, false, shipped);
            cases.Add(1, 0, false, shipped);
            cases.Add(0, 0, false, shipped);
            cases.Add(3, 2, false, shipped);
            cases.Add(3, 4, false, shipped);
            cases.Add(4, 4, false, shipped);
            cases.Add(3, null, true, shipped);
        }
        return cases;
    }

    // CR 608.2c, 701.23d, 701.23f, 704.5b. Count only what must be removed before the draw.
    [Theory]
    [MemberData(nameof(DrawsAfterSearch))]
    public async Task ManipulateFateCountsReachableCardsBeforeDrawing(int size, int? cap, bool maniac, bool shipped)
    {
        using var game = new TestGame(new TestSeat(Deck: Enumerable.Repeat("Island", size).ToArray()));
        var you = game.Alice;
        var fate = game.Place(you, "Manipulate Fate", ZoneType.Hand);
        if (cap is int limit)
        {
            var edict = (Permanent)game.Place(game.Bob, "Aven Mindcensor");
            game.Services.Effects.Register(RuleEffects.LimitLibrarySearch(edict, topCards: limit));
        }
        if (maniac) game.Enter(you, "Laboratory Maniac");
        game.AddMana(you, "UU");

        var action = await Seat(game, shipped).ChoosePriorityActionAsync(game.Context(you));
        var removed = Math.Min(3, Math.Min(size, cap ?? size));
        if (!maniac && size <= removed)
        {
            Assert.IsNotType<PriorityAction.CastSpell>(action);
            return;
        }

        Assert.Same(fate, Assert.IsType<PriorityAction.CastSpell>(action).Card);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        Assert.Equal(removed, you.Zones.Exile.Count);
        Assert.Equal(Math.Max(0, size - removed - 1), you.Zones.Library.Count);
        Assert.False(you.HasLost);
        if (maniac) Assert.True(game.Bob.HasLost);
    }

    [Fact]
    public async Task ForcedManipulateFateMustExileThreeBeforeTheDraw()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Swamp", "Opt", "Mountain"]));
        var you = game.Alice;
        var fate = game.Place(you, "Manipulate Fate", ZoneType.Hand);
        game.AddMana(you, "UU");
        Seat(game, true);

        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(fate, [])));
        await game.ResolveAsync();
        Assert.Equal(3, you.Zones.Exile.Count);
        Assert.True(you.HasLost);
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(2, 1)]
    [InlineData(3, 0)]
    public async Task ScoutingTrekStopsStackingTheLibraryOnceItHasEnoughLand(int lands, int found)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Mountain", "Plains", "Island", "Forest", "Swamp", "Opt"]));
        var you = game.Alice;
        var trek = game.Place(you, "Scouting Trek", ZoneType.Hand);
        for (var i = 0; i < lands; i++) game.Place(you, "Forest");
        var bolt = game.Place(you, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(you, "GG");
        var bot = Seat(game, true);

        // At three lands the held Bolt still justifies one Mountain.
        if (found == 0) game.Place(you, "Mountain");
        var action = await bot.ChoosePriorityActionAsync(game.Context(you));
        if (found == 0)
        {
            Assert.NotSame(trek, (action as PriorityAction.CastSpell)?.Card);
            action = new PriorityAction.CastSpell(trek, []);
        }
        var revealed = game.Record<CardRevealedEvent>();
        Assert.Same(trek, Assert.IsType<PriorityAction.CastSpell>(action).Card);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        Assert.Equal(found, revealed.Count(show => show.From == ZoneType.Library));
        if (found == 0) return;
        var top = you.Zones.Library.GetCards().Take(found).ToArray();
        Assert.All(top, card => Assert.IsAssignableFrom<Land>(card));
        Assert.Equal("Mountain", top[0].Name);
        Assert.Equal(ZoneType.Hand, bolt.Zone);
    }

    [Fact]
    public async Task MultiCardTopTutorKeepsTheBestNextDrawAboveTheOtherCards()
    {
        using var game = new TestGame(new TestSeat(Life: 3, Deck: ["Colossal Dreadmaw", "Serra Angel", "Opt"]));
        var you = game.Alice;
        var tutor = game.Place(you, "Congregation at Dawn", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(you, "Forest");
        for (var i = 0; i < 2; i++) game.Place(you, "Plains");
        game.Place(game.Bob, "Air Elemental");
        game.SetTurn(game.Bob, StepStateType.End, turn: 3);
        game.AddMana(you, "GGW");
        Seat(game, true);

        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(tutor, [])));
        await game.ResolveAsync();
        Assert.Equal(new[] { "Serra Angel", "Colossal Dreadmaw" }, you.Zones.Library.GetCards().Take(2).Select(card => card.Name));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task BuriedAliveFillsOnlyTheVisibleReanimationSlots(int payoffs)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Grizzly Bears", "Hill Giant", "Serra Angel", "Opt", "Swamp"]));
        var you = game.Alice;
        var search = game.Place(you, "Buried Alive", ZoneType.Hand);
        for (var i = 0; i < payoffs; i++) game.Place(you, "Zombify", ZoneType.Hand);
        game.AddMana(you, "BBB");

        var action = await Seat(game, false).ChoosePriorityActionAsync(game.Context(you));
        if (payoffs == 0)
        {
            Assert.IsNotType<PriorityAction.CastSpell>(action);
            return;
        }
        Assert.Same(search, Assert.IsType<PriorityAction.CastSpell>(action).Card);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        var dumped = you.Zones.Graveyard.CardsView.Where(card => !ReferenceEquals(card, search)).ToArray();
        Assert.Equal(payoffs, dumped.Length);
        Assert.Contains(dumped, card => card.Name == "Serra Angel");
        game.AddMana(you, "BBBB");
        var reanimate = Assert.IsType<PriorityAction.CastSpell>(await Seat(game, false).ChoosePriorityActionAsync(game.Context(you)));
        Assert.Equal("Zombify", reanimate.Card.Name);
        Assert.True(await game.ActAsync(you, reanimate));
        await game.ResolveAsync();
        Assert.Contains(you.Zones.Battlefield.CardsView, card => dumped.Contains(card));
    }

    [Theory]
    [InlineData(null, ZoneType.Hand, "Serra Angel", false)]
    [InlineData("Zombify", ZoneType.Hand, "Serra Angel", true)]
    [InlineData("Eternal Witness", ZoneType.Hand, "Serra Angel", true)]
    [InlineData("Eternal Witness", ZoneType.Battlefield, "Serra Angel", false)]
    [InlineData("Bonecaller Cleric", ZoneType.Battlefield, "Serra Angel", true)]
    [InlineData("Bishop of Rebirth", ZoneType.Battlefield, "Grizzly Bears", true)]
    [InlineData("Bishop of Rebirth", ZoneType.Battlefield, "Serra Angel", false)]
    public async Task OptionalGraveyardSearchUsesTheSamePayoff(string? reanimation, ZoneType zone, string target, bool searches)
    {
        using var game = new TestGame(new TestSeat(Deck: [target, "Island", "Opt"]));
        var you = game.Alice;
        if (reanimation is not null) game.Place(you, reanimation, zone);
        Seat(game, true);
        var performed = game.Record<ZonesSearchedEvent>();
        game.Enter(you, "Corpse Connoisseur");

        await game.ResolveAsync();
        Assert.Equal(searches ? 1 : 0, performed.Count);
        Assert.Equal(searches, you.Zones.Graveyard.CardsView.Any(card => card.Name == target));
    }

    [Fact]
    public async Task BuriedAliveCanFindAUsePrintedOnTheCardItself()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Corpse Connoisseur", "Serra Angel", "Island"]));
        var you = game.Alice;
        var search = game.Place(you, "Buried Alive", ZoneType.Hand);
        game.AddMana(you, "BBB");
        var cast = Assert.IsType<PriorityAction.CastSpell>(await Seat(game, false).ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(search, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Single(you.Zones.Graveyard.CardsView.Where(card => card != search), card => card.Name == "Corpse Connoisseur");
        Assert.Equal(2, you.Zones.Graveyard.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public async Task ManaSeveranceExilesSurplusLandsAndKeepsTheNeededColor(int extras)
    {
        var deck = new[] { "Forest", "Opt", "Lightning Bolt" }.Concat(Enumerable.Repeat("Island", extras)).ToArray();
        using var game = new TestGame(new TestSeat(Deck: deck));
        var you = game.Alice;
        var search = game.Place(you, "Mana Severance", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(you, "Island");
        game.Place(you, "Llanowar Elves", ZoneType.Hand);
        var land = game.Place(you, "Island", ZoneType.Hand);
        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(land)));
        game.Place(you, "Island", ZoneType.Hand);
        game.AddMana(you, "UU");

        var action = await Seat(game, true).ChoosePriorityActionAsync(game.Context(you));
        if (extras == 0)
        {
            Assert.NotSame(search, (action as PriorityAction.CastSpell)?.Card);
            action = new PriorityAction.CastSpell(search, []);
        }
        Assert.Same(search, Assert.IsType<PriorityAction.CastSpell>(action).Card);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        Assert.Equal(extras, you.Zones.Exile.Count);
        Assert.All(you.Zones.Exile.CardsView, card => Assert.Equal("Island", card.Name));
        Assert.Contains(you.Zones.Library.CardsView, card => card.Name == "Forest");
    }

    [Theory]
    [InlineData(false, 4, 0, true)]
    [InlineData(true, 4, 0, false)]
    [InlineData(true, 0, 1, true)]
    [InlineData(true, 0, 2, false)]
    public async Task TamiyosJournalTradesThreeCluesOnlyWhenTheyCanBeSpared(bool needsDraw, int lands, int treasures, bool shouldTutor)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Lightning Bolt", "Opt", "Mountain", "Island", "Swamp"]));
        var you = game.Alice;
        var journal = (Permanent)game.Place(you, "Tamiyo's Journal");
        for (var i = 0; i < lands; i++) game.Place(you, "Island");
        for (var i = 0; i < treasures; i++) TokenFactory.CreateTreasure(you, game.Services.Zones);
        if (!needsDraw)
        {
            game.Place(you, "Doom Blade", ZoneType.Hand);
            game.Place(you, "Lightning Bolt", ZoneType.Hand);
        }
        var clues = Enumerable.Range(0, 3).Select(_ => TokenFactory.CreateClue(you, game.Services.Zones)).ToArray();
        var moves = game.Record<CardMovedEvent>();
        game.SetTurn(you, turn: 3);
        var action = await Seat(game, false).ChoosePriorityActionAsync(game.Context(you));
        if (!shouldTutor)
        {
            Assert.False(journal.IsTapped);
            Assert.NotSame(journal, (action as PriorityAction.ActivateAbility)?.Ability.Source);
            return;
        }
        Assert.Same(journal, Assert.IsType<PriorityAction.ActivateAbility>(action).Ability.Source);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        Assert.All(clues, clue => Assert.DoesNotContain(clue, you.Zones.Battlefield.CardsView));
        Assert.True(journal.IsTapped);
        Assert.Single(moves, move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Hand);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    public async Task BeholdTheBeyondTakesAsManyCardsAsItCan(int size)
    {
        using var game = new TestGame(new TestSeat(Deck: Enumerable.Repeat("Serra Angel", size).ToArray()));
        var you = game.Alice;
        var tutor = game.Place(you, "Behold the Beyond", ZoneType.Hand);
        game.AddMana(you, "BBBBBBB");
        var cast = new PriorityAction.CastSpell(tutor, []);
        Seat(game, true);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Equal(Math.Min(3, size), you.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public async Task CircuitousRouteStillRampsOntoTheBattlefield(int lands)
    {
        using var game = new TestGame(new TestSeat(Deck: [.. Enumerable.Repeat("Forest", lands), "Opt"]));
        var you = game.Alice;
        var route = game.Place(you, "Circuitous Route", ZoneType.Hand);
        game.AddMana(you, "GGGG");
        Seat(game, false);
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(route, [])));
        await game.ResolveAsync();
        Assert.Equal(Math.Min(2, lands), you.Zones.Battlefield.Count);
        Assert.All(you.Zones.Battlefield.CardsView, card => Assert.True(Assert.IsAssignableFrom<Permanent>(card).IsTapped));
    }

    [Fact]
    public async Task DiabolicIntentKeepsAnAttackerThatCanFinishTheGame()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest", "Opt", "Lightning Bolt"]), new TestSeat(Life: 3));
        var you = game.Alice;
        var intent = game.Place(you, "Diabolic Intent", ZoneType.Hand);
        game.Place(you, "Hill Giant");
        game.SetTurn(you, turn: 3);
        game.AddMana(you, "BB");
        var action = await Seat(game, true).ChoosePriorityActionAsync(game.Context(you));
        Assert.NotSame(intent, (action as PriorityAction.CastSpell)?.Card);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManaSeveranceDecidesFromPublicStateAndItsOwnDeck(bool shipped)
    {
        var deck = new[] { "Island", "Forest", "Lightning Bolt", "Opt", "Grizzly Bears", "Serra Angel" };
        var first = await Decision(deck, "Lightning Bolt");
        var second = await Decision(deck.Reverse().ToArray(), "Grizzly Bears");
        Assert.Equal("Mana Severance", first);
        Assert.Equal(first, second);

        async Task<string?> Decision(string[] order, string hidden)
        {
            using var game = new TestGame(new TestSeat(Deck: order));
            var you = game.Alice;
            game.Place(game.Bob, hidden, ZoneType.Hand);
            var mindcensor = (Permanent)game.Place(game.Bob, "Aven Mindcensor");
            game.Services.Effects.Register(RuleEffects.LimitLibrarySearch(mindcensor, topCards: 4));
            game.Place(you, "Mana Severance", ZoneType.Hand);
            game.Place(you, "Llanowar Elves", ZoneType.Hand);
            for (var i = 0; i < 4; i++) game.Place(you, "Island");
            Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(game.Place(you, "Island", ZoneType.Hand))));
            game.Place(you, "Island", ZoneType.Hand);
            return (await Seat(game, shipped).ChoosePriorityActionAsync(game.Context(you)) as PriorityAction.CastSpell)?.Card.Name;
        }
    }

    [Fact]
    public async Task CompulsoryExileLeavesLethalAndTheOnlyNeededColor()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Lightning Bolt", "Forest", "Opt", "Ponder", "Island"]),
            new TestSeat(Life: 3));
        var you = game.Alice;
        var fate = game.Place(you, "Manipulate Fate", ZoneType.Hand);
        game.Place(you, "Llanowar Elves", ZoneType.Hand);
        game.Place(you, "Mountain");
        game.AddMana(you, "UU");
        var cast = Assert.IsType<PriorityAction.CastSpell>(await Seat(game, true).ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(fate, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Equal(new[] { "Island", "Opt", "Ponder" }, you.Zones.Exile.CardsView.Select(card => card.Name).Order());
    }

    [Theory]
    [InlineData("Manipulate Fate")]
    [InlineData("Selective Memory")]
    [InlineData("Mana Severance")]
    [InlineData("Scouting Trek")]
    [InlineData("Buried Alive")]
    [InlineData("Demonic Tutor")]
    [InlineData("Diabolic Intent")]
    public async Task FourBotGameWithSearchInTheDeckEnds(string name)
    {
        const int seed = 71;
        var ordinary = new TestSeat(Deck: Enumerable.Repeat("Island", 7).ToArray());
        var searchDeck = new TestSeat(Deck: [name, "Grizzly Bears", "Lightning Bolt", "Forest", "Island", "Swamp", "Mountain"]);
        using var game = new TestGame(searchDeck, ordinary, ordinary, seed, dave: ordinary, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, i % 2 == 0 ? BotSeat.Create(player, "Default", seed + i, "heuristic") : new HeuristicBotAgent());
        }
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Swamp");
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Forest");
        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 36).WaitAsync(HangGuard.Bound);

        Assert.NotNull(result.Winner);
        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.Contains(game.Players, player => ReferenceEquals(result.Winner, player));
    }

    private static IPlayerAgent Seat(TestGame game, bool shipped)
    {
        IPlayerAgent bot = shipped ? BotSeat.Create(game.Alice, "Default", 71, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        return bot;
    }
}
