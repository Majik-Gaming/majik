using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The family of a paragraph that removes one permanent and gives its controller one instruction. Every card whose only
/// paragraph it is is cast in a real game (<see cref="TargetControllerSpellGame"/>); beside them, what the rules say when the
/// removal does not happen, the controller changes, or a replacement changes what is paid.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(TargetControllerSpellFamily.FamilyName)]
public sealed class TargetControllerSpellInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => TargetControllerSpellGame.Plays(name, Variant.Plain));

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(TargetControllerSpellFamily.FamilyName);

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryCard_PaysOnlyTheTargetsController(string name) => TargetControllerSpellGame.Plays(name, Variant.Plain);

    // CR 702.12b, 608.2c: the permanent stays and its controller still gets what the second sentence says.
    [Theory]
    [InlineData("Beast Within", "2G")]
    [InlineData("Pongify", "U")]
    [InlineData("Rapid Hybridization", "U")]
    public async Task AnIndestructibleTarget_Stays_AndItsControllerStillGetsTheToken(string name, string mana)
    {
        using var game = Start();
        var target = game.Place(game.Bob, "Darksteel Myr");
        await ScenarioKit.Cast(game, game.Alice, name, mana, target);
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Battlefield);
        Tokens(game.Bob).Should().ContainSingle();
        Tokens(game.Alice).Should().BeEmpty();
    }

    // CR 608.2h: "its controller" is read as the permanent leaves, not as the spell was cast.
    [Theory]
    [InlineData("Beast Within", "2G")]
    [InlineData("Pongify", "U")]
    [InlineData("Generous Gift", "2W")]
    public async Task ControlChangedInResponse_TheNewControllerGetsTheToken(string name, string mana)
    {
        using var game = Start();
        var target = game.Place(game.Bob, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, name, mana, target);
        game.Services.Effects.Register(ControlEffects.Gain((Permanent)target, game.Alice));
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.Zones.Graveyard.GetCards().Should().Contain(target, "its owner is unchanged (CR 108.3)");
        Tokens(game.Alice).Should().ContainSingle();
        Tokens(game.Bob).Should().BeEmpty();
    }

    // "Its controller" is the caster for the caster's own permanent (CR 109.5).
    [Theory]
    [InlineData("Beast Within", "2G", "Mind Stone")]
    [InlineData("Generous Gift", "2W", "Grizzly Bears")]
    [InlineData("Sip of Hemlock", "4BB", "Grizzly Bears")]
    [InlineData("Nature's Claim", "G", "Mind Stone")]
    [InlineData("Cleansing Wildfire", "1R", "Plains")]
    public async Task TheCastersOwnPermanent_PaysTheCaster(string name, string mana, string permanent)
    {
        using var game = Start();
        var own = (Permanent)game.Place(game.Alice, permanent);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var debt = TargetControllerSpellGame.Owed(TargetControllerSpellGame.ParagraphOf(row));
        await ScenarioKit.Cast(game, game.Alice, name, mana, own);
        if (debt.SearchesTapped is not null) TargetControllerSpellGame.Searches(game, game.Alice);
        var power = own is Creature creature ? creature.GetEffectivePower() : 0;
        var before = new TargetControllerSpellGame.Before(game);
        await game.ResolveAsync();

        own.Zone.Should().Be(ZoneType.Graveyard);
        TargetControllerSpellGame.Paid(game, before, debt, game.Alice, power);
    }

    [Fact]
    public async Task CleansingWildfire_DrawsForItsCaster_AfterTheLandIsGone()
    {
        using var game = Start();
        var land = game.Place(game.Bob, "Plains");
        game.Script(game.Bob).QueueYesNo(false);
        await ScenarioKit.Cast(game, game.Alice, "Cleansing Wildfire", "1R", land);
        var hands = (game.Alice.Zones.Hand.Count, game.Bob.Zones.Hand.Count);
        await game.ResolveAsync();

        (game.Alice.Zones.Hand.Count, game.Bob.Zones.Hand.Count).Should().Be((hands.Item1 + 1, hands.Item2));
    }

    // CR 701.19c: the shield is not used and the permanent is destroyed.
    [Theory]
    [InlineData("Pongify", "Ape Token")]
    [InlineData("Rapid Hybridization", "Frog Lizard Token")]
    public async Task ARegenerationShield_DoesNotSaveTheTarget(string name, string token)
    {
        using var game = Start();
        var bear = (Creature)game.Place(game.Bob, "Grizzly Bears");
        bear.AddRegenerationShield();
        await ScenarioKit.Cast(game, game.Alice, name, "U", bear);
        await game.ResolveAsync();

        bear.Zone.Should().Be(ZoneType.Graveyard);
        var made = Tokens(game.Bob).Should().ContainSingle().Which.Should().BeOfType<Creature>().Subject;
        made.Name.Should().Be(token);
        (made.Power, made.Toughness).Should().Be((3, 3));
    }

    // CR 701.23a, 608.2d: the controller may search, and chooses not to, or finds nothing.
    [Theory]
    [InlineData("Path to Exile", "W", "Grizzly Bears", false)]
    [InlineData("Assassin's Trophy", "BG", "Grizzly Bears", false)]
    [InlineData("Cleansing Wildfire", "1R", "Seat of the Synod", false)]
    [InlineData("Path to Exile", "W", "Grizzly Bears", true)]
    [InlineData("Assassin's Trophy", "BG", "Grizzly Bears", true)]
    public async Task TheSearch_IsTheControllersChoice_AndMayFindNothing(string name, string mana, string permanent,
        bool searches)
    {
        // With "searches", the library holds no basic land.
        using var game = Start(searches ? ["Grizzly Bears", "Hill Giant", "Shock"] : ScenarioKit.Library);
        var target = game.Place(game.Bob, permanent);
        var library = game.Bob.Zones.Library.GetCards().ToList();
        game.Script(game.Bob).QueueYesNo(searches);
        var shuffles = game.Record<LibraryShuffledEvent>();
        await ScenarioKit.Cast(game, game.Alice, name, mana, target);
        await game.ResolveAsync();

        target.Zone.Should().NotBe(ZoneType.Battlefield);
        game.Bob.Zones.Battlefield.GetCards().Should().BeEmpty();
        game.Bob.Zones.Library.GetCards().Should().BeEquivalentTo(library, "nothing was taken");
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty("the search is the controller's");
        // CR 701.23a: a search that finds nothing still looks and still shuffles; a declined one does neither.
        shuffles.Should().HaveCount(searches ? 1 : 0);
        // The searcher is shown their library though nothing in it may be taken.
        game.Script(game.Bob).LibraryPicksSeen.Should().HaveCount(searches ? 1 : 0);
    }

    [Fact]
    public async Task AssassinsTrophy_IsNotOfferedYourOwnPermanents()
    {
        using var game = Start();
        game.Place(game.Alice, "Grizzly Bears");
        var theirs = game.Place(game.Bob, "Hill Giant");
        var offered = new List<Permanent>();
        game.Script(game.Alice).OtherTargets = request =>
        {
            offered.AddRange(request.LegalCandidates.OfType<Permanent>());
            return [theirs];
        };
        game.Script(game.Bob).QueueYesNo(false);
        var trophy = game.Place(game.Alice, "Assassin's Trophy", ZoneType.Hand);
        game.AddMana(game.Alice, "BG");
        (await game.CastAsync(game.Alice, trophy)).Should().BeTrue();

        offered.Should().Equal((Permanent)theirs);
    }

    // CR 601.2c: only what the words name may be chosen.
    [Theory]
    [InlineData("Nature's Claim", "G", "Mind Stone,Glorious Anthem,Seat of the Synod")]
    [InlineData("Smash to Smithereens", "1R", "Mind Stone,Seat of the Synod")]
    [InlineData("Get Lost", "1W", "Grizzly Bears,Glorious Anthem")]
    [InlineData("Swords to Plowshares", "W", "Grizzly Bears")]
    [InlineData("Stroke of Midnight", "2W", "Grizzly Bears,Mind Stone,Glorious Anthem")]
    [InlineData("Cleansing Wildfire", "1R", "Seat of the Synod,Plains")]
    public async Task OnlyWhatTheWordsNameIsOffered(string name, string mana, string expected)
    {
        using var game = Start();
        foreach (var card in new[] { "Grizzly Bears", "Mind Stone", "Glorious Anthem", "Seat of the Synod", "Plains" })
            game.Place(game.Bob, card);
        var offered = new List<string>();
        game.Script(game.Alice).OtherTargets = request =>
        {
            offered.AddRange(request.LegalCandidates.OfType<Permanent>().Select(p => p.Name));
            return [request.LegalCandidates.OfType<Permanent>().First()];
        };
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();

        offered.Should().BeEquivalentTo(expected.Split(','));
    }

    // CR 608.2h: the power is the creature's as it was exiled, with everything that then modified it.
    [Theory]
    [InlineData("Grizzly Bears", "Giant Growth", "G", 5)]
    [InlineData("Grizzly Bears", null, "", 2)]
    [InlineData("Wall of Omens", null, "", 0)]
    public async Task SwordsToPlowshares_ReadsThePowerAsTheCreatureLeft(string creature, string? response, string mana,
        int gained)
    {
        using var game = Start();
        var bear = game.Place(game.Bob, creature);
        await ScenarioKit.Cast(game, game.Alice, "Swords to Plowshares", "W", bear);
        if (response is not null) await ScenarioKit.Cast(game, game.Bob, response, mana, bear);
        var life = (game.Alice.LifeTotal, game.Bob.LifeTotal);
        await game.ResolveAsync();

        bear.Zone.Should().Be(ZoneType.Exile);
        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((life.Item1, life.Item2 + gained));
    }

    [Fact]
    public async Task SwordsToPlowshares_ReadsAPowerThatTheLayersDefine()
    {
        using var game = Start();
        foreach (var card in new[] { "Shock", "Grizzly Bears", "Divination" }) game.Place(game.Bob, card, ZoneType.Graveyard);
        var goyf = game.Place(game.Bob, "Tarmogoyf");
        await ScenarioKit.Cast(game, game.Alice, "Swords to Plowshares", "W", goyf);
        var life = game.Bob.LifeTotal;
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(life + 3, "three card types were in graveyards as it left (CR 613.4a)");
    }

    // CR 119.3: a life total is not lowered by gaining a negative amount.
    [Fact]
    public async Task SwordsToPlowshares_OnANegativePower_ChangesNoLife()
    {
        using var game = Start();
        game.Place(game.Bob, "Glorious Anthem");
        var wall = game.Place(game.Bob, "Wall of Omens");
        await ScenarioKit.Cast(game, game.Alice, "Swords to Plowshares", "W", wall);
        await ScenarioKit.Cast(game, game.Bob, "Ulcerate", "1B", wall);
        var life = game.Bob.LifeTotal;
        await game.ResolveAsync();

        // Ulcerate resolves first and leaves the 0/4 Wall, 1/5 under the Anthem, at -2/2; it takes its caster's 3 life.
        wall.Zone.Should().Be(ZoneType.Exile);
        game.Bob.LifeTotal.Should().Be(life - 3);
    }

    // CR 614, 119.6: the life its controller gains is doubled by their own replacement.
    [Theory]
    [InlineData("Nature's Claim", "G", "Mind Stone", 8)]
    [InlineData("Swords to Plowshares", "W", "Grizzly Bears", 4)]
    public async Task ALifeGainReplacement_OfTheController_Applies(string name, string mana, string target, int gained)
    {
        using var game = Start();
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.LifeGainReplacement);
        var permanent = game.Place(game.Bob, target);
        await ScenarioKit.Cast(game, game.Alice, name, mana, permanent);
        var life = game.Bob.LifeTotal;
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(life + gained);
    }

    // CR 614, 111.2: the tokens are the controller's to create, so the controller's doublers apply.
    [Theory]
    [InlineData("Get Lost", "1W", "Anointed Procession", 4)]
    [InlineData("Beast Within", "2G", "Parallel Lives", 2)]
    public async Task ATokenDoubler_OfTheController_Applies(string name, string mana, string doubler, int tokens)
    {
        using var game = Start();
        await ScenarioKit.PutReplacement(game, game.Bob, doubler);
        var bear = game.Place(game.Bob, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, name, mana, bear);
        await game.ResolveAsync();

        Tokens(game.Bob).Should().HaveCount(tokens);
        Tokens(game.Alice).Should().BeEmpty();
    }

    // CR 615, 120.7: the damage is the spell's and can be prevented; the artifact is destroyed all the same.
    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 0)]
    public async Task SmashToSmithereens_ItsDamageCanBePrevented(bool prevented, int lost)
    {
        using var game = Start();
        var stone = game.Place(game.Bob, "Mind Stone");
        var smash = await ScenarioKit.Cast(game, game.Alice, "Smash to Smithereens", "1R", stone);
        if (prevented) game.Services.Replacements.Register(new PreventAllDamageToYouAndYourPermanentsShield(game.Bob));
        var damage = game.Record<DamageDealtEvent>();
        var life = (game.Alice.LifeTotal, game.Bob.LifeTotal);
        await game.ResolveAsync();

        stone.Zone.Should().Be(ZoneType.Graveyard);
        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((life.Item1, life.Item2 - lost));
        if (!prevented) damage.Should().ContainSingle().Which.SourceCard.Should().BeSameAs(smash);
    }

    // CR 120.7, 109.5: the spell deals the damage, so "a source you control" is its caster's.
    [Theory]
    [InlineData(true, 6)]
    [InlineData(false, 3)]
    public async Task SmashToSmithereens_ItsDamageIsTheCasters(bool caster, int lost)
    {
        using var game = Start();
        game.Place(caster ? game.Alice : game.Bob, "Angrath's Marauders");
        var stone = game.Place(game.Bob, "Mind Stone");
        await ScenarioKit.Cast(game, game.Alice, "Smash to Smithereens", "1R", stone);
        var life = game.Bob.LifeTotal;
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(life - lost);
    }

    // What a bot gives up for a removal is weighed against the best permanent the spell may name and would move.
    [Theory]
    [InlineData("Death Bomb", "Serra Angel", "Grizzly Bears", true)]
    [InlineData("Death Bomb", "Sengir Vampire", "Grizzly Bears", false)]
    [InlineData("Death Bomb", "Darksteel Colossus", "Grizzly Bears", false)]
    [InlineData("Death Bomb", "Grizzly Bears", "Serra Angel", false)]
    [InlineData("Launch Party", "Sengir Vampire", "Grizzly Bears", true)]
    [InlineData("Launch Party", "Grizzly Bears", "Serra Angel", false)]
    public void ABot_PricesTheSacrificeByWhatTheSpellRemoves(string name, string theirs, string fodder, bool worthIt)
    {
        using var game = Start();
        game.Place(game.Bob, theirs);
        var given = (Permanent)game.Place(game.Alice, fodder);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);

        var worth = SacrificeGain.OfSpell(spell, game.Alice, game.Players, given);
        (worth > SacrificeTradePolicy.GiveUpValue(given)).Should().Be(worthIt);
    }

    // The second sentence pays the target's controller, so no bot aims the removal at its own permanent for it.
    [Theory]
    [InlineData("Pongify", "U", true)]
    [InlineData("Pongify", "U", false)]
    [InlineData("Swords to Plowshares", "W", true)]
    [InlineData("Swords to Plowshares", "W", false)]
    [InlineData("Beast Within", "2G", true)]
    [InlineData("Beast Within", "2G", false)]
    public async Task ABot_RemovesAFoesPermanent(string name, string mana, bool client)
    {
        using var game = Start();
        game.Place(game.Alice, "Serra Angel");
        var theirs = game.Place(game.Bob, "Grizzly Bears");
        game.SetAgent(game.Alice, client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false))
            : new HeuristicBotAgent());
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        theirs.Zone.Should().NotBe(ZoneType.Battlefield);
    }

    // CR 202.3a, 601.2c: a land has mana value 0, so the bot's own land scores like a foe's. It takes the foe's.
    [Theory]
    [InlineData("Cleansing Wildfire", false)]
    [InlineData("Poison the Well", false)]
    [InlineData("Spreading Rot", false)]
    [InlineData("Victorious Destruction", false)]
    [InlineData("Stone Rain", false)]
    [InlineData("Poison the Well", true)]
    [InlineData("Stone Rain", true)]
    public async Task ABot_TakesAFoesLand_NotItsOwn(string name, bool client)
    {
        using var game = Start();
        var own = new[] { "Plains", "Island", "Swamp", "Mountain", "Forest", "Swamp" }.Select(land => game.Place(game.Alice, land)).ToList();
        var theirs = game.Place(game.Bob, "Island");
        game.SetAgent(game.Alice, client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false))
            : new HeuristicBotAgent());
        game.SetAgent(game.Bob, new HeuristicBotAgent());
        (await game.CastAsync(game.Alice, game.Place(game.Alice, name, ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        theirs.Zone.Should().Be(ZoneType.Graveyard);
        own.Should().OnlyContain(land => land.Zone == ZoneType.Battlefield);
    }

    // CR 608.2b: a target that is still there but may no longer be named is illegal too. Nothing happens to anyone, a later
    // "Draw a card" included.
    [Theory]
    [InlineData("Stroke of Midnight", "2W", "Grizzly Bears")]
    [InlineData("Cleansing Wildfire", "1R", "Plains")]
    [InlineData("Geomancer's Gambit", "2R", "Plains")]
    [InlineData("Price of Freedom", "1R", "Mind Stone")]
    [InlineData("Swords to Plowshares", "W", "Grizzly Bears")]
    [InlineData("Smash to Smithereens", "1R", "Mind Stone")]
    public async Task ATargetGivenHexproofInResponse_NothingHappens(string name, string mana, string permanent)
    {
        using var game = Start();
        var target = game.Place(game.Bob, permanent);
        await ScenarioKit.Cast(game, game.Alice, name, mana, target);
        await ScenarioKit.Cast(game, game.Bob, "Tamiyo's Safekeeping", "G", target);
        var hands = game.Players.Select(p => p.Zones.Hand.Count).ToList();
        await game.ResolveAsync();

        game.Bob.Zones.Battlefield.GetCards().Should().Equal(target);
        game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((20, 22), "only Tamiyo's Safekeeping gave life");
        game.Players.Select(p => p.Zones.Hand.Count).Should().Equal(hands);
        game.Script(game.Bob).YesNoAsked.Should().BeEmpty();
    }

    // CR 608.2b: "an opponent controls" is asked again as the spell resolves.
    [Theory]
    [InlineData("Assassin's Trophy", "BG")]
    [InlineData("Price of Freedom", "1R")]
    public async Task ATargetItsCasterTookInResponse_NothingHappens(string name, string mana)
    {
        using var game = Start();
        var target = (Permanent)game.Place(game.Bob, "Mind Stone");
        await ScenarioKit.Cast(game, game.Alice, name, mana, target);
        game.Services.Effects.Register(ControlEffects.Gain(target, game.Alice));
        var hand = game.Alice.Zones.Hand.Count;
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.Zones.Hand.Count.Should().Be(hand);
        game.Players.SelectMany(p => game.Script(p).YesNoAsked).Should().BeEmpty();
    }

    // CR 111.10, 109.5: the token's own ability works for the player who got it.
    [Theory]
    [InlineData("Get Lost", "1W", "Map Token", "1")]
    [InlineData("Emergency Eject", "2W", "Lander Token", "2")]
    [InlineData("Zuko's Exile", "5", "Clue Token", "2")]
    public async Task ItsControllerUsesTheTokenTheyGot(string name, string mana, string token, string price)
    {
        using var game = Start();
        var target = game.Place(game.Bob, "Grizzly Bears");
        var giant = game.Place(game.Bob, "Hill Giant");
        await ScenarioKit.Cast(game, game.Alice, name, mana, target);
        await game.ResolveAsync();

        var made = Tokens(game.Bob).First();
        made.Name.Should().Be(token);
        game.SetTurn(game.Bob, turn: 2);
        game.AddMana(game.Bob, price);
        var hand = game.Bob.Zones.Hand.Count;
        if (token == "Lander Token") game.Script(game.Bob).QueueLibraryPick(cards => cards.First(card => card.Name == "Forest"));
        var ability = made.Abilities.OfType<Majik.Core.Abilities.IActivatedAbility>().Single();
        (await game.ActivateAsync(game.Bob, ability, token == "Map Token" ? [giant] : [])).Should().BeTrue();
        await game.ResolveAsync();

        made.Zone.Should().NotBe(ZoneType.Battlefield, "its cost sacrifices it");
        if (token == "Lander Token")
            game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.Name == "Forest").IsTapped.Should().BeTrue();
        else // The Clue draws; the Giant explores the Mountain on top into the hand (CR 701.44a).
            game.Bob.Zones.Hand.Count.Should().Be(hand + 1);
    }

    private static TestGame Start(IReadOnlyList<string>? library = null)
    {
        var game = Table.New(Variant.Plain, [.. library ?? ScenarioKit.Library]);
        game.SetTurn(game.Alice);
        return game;
    }

    private static IEnumerable<Permanent> Tokens(Player player) =>
        player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken);
}
