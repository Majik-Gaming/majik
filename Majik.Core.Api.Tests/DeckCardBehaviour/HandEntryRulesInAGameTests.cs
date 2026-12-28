using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>The rules around "you may put a card from your hand onto the battlefield" (CR 305.4, 400.2, 608.2d, 614, 616.1),
/// in real games at two and four seats.</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("which cards each printed kind offers, and the question a player reads")]
public sealed class HandEntryRulesInAGameTests
{
    private const string Spiral = "Growth Spiral";
    private const string Scout = "Sakura-Tribe Scout";

    private static TestGame NewGame(int seats, string top = "Plains")
    {
        var seat = new TestSeat(Deck: [top, .. Enumerable.Repeat("Plains", 9)]);
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    private static async Task<Card> CastSpiral(TestGame game, Player caster)
    {
        var spiral = (Card)game.Place(caster, Spiral, ZoneType.Hand);
        game.AddMana(caster, "GU");
        (await game.CastAsync(caster, spiral)).Should().BeTrue();
        return spiral;
    }

    private static async Task<Permanent> UseScout(TestGame game, Player owner, Player user)
    {
        var scout = (Permanent)game.Place(owner, Scout);
        scout.ClearSummoningSickness();
        if (owner != user)
        {
            scout.ChangeController(user);
            scout.ClearSummoningSickness();
        }
        (await game.ActivateAsync(user, scout.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        return scout;
    }

    // 1. CR 305.4: the land is put, not played, so it enters after the land drop and uses none.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GrowthSpiralAfterTheLandDrop_PutsALand_WithoutPlayingIt(int seats)
    {
        using var game = NewGame(seats);
        var played = game.Place(game.Alice, "Island", ZoneType.Hand);
        var put = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var third = game.Place(game.Alice, "Swamp", ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(played))).Should().BeTrue();
        game.Script(game.Alice).QueueFromHand(put);
        var spiral = await CastSpiral(game, game.Alice);
        await game.ResolveAsync();

        put.Zone.Should().Be(ZoneType.Battlefield);
        spiral.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(2, "the third land and the drawn card");
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(third))).Should().BeFalse("the land play was the Island");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GrowthSpiralBeforeTheLandDrop_LeavesTheLandPlay(int seats)
    {
        using var game = NewGame(seats);
        var put = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var later = game.Place(game.Alice, "Island", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(put);
        await CastSpiral(game, game.Alice);
        await game.ResolveAsync();

        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(later))).Should().BeTrue();
        put.Zone.Should().Be(ZoneType.Battlefield);
        later.Zone.Should().Be(ZoneType.Battlefield);
    }

    // 2. CR 608.2c: the draw comes first, so the drawn land may be chosen.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCardTheFirstStepDrew_MayBePut(int seats)
    {
        using var game = NewGame(seats, top: "Forest");
        var drawn = game.Alice.Zones.Library.GetCards().First();
        IReadOnlyList<ICard>? offered = null;
        game.Script(game.Alice).QueueFromHand(options => { offered = options; return options.Single(); });
        await CastSpiral(game, game.Alice);
        await game.ResolveAsync();

        offered.Should().ContainSingle().Which.Should().BeSameAs(drawn);
        drawn.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 608.2b, 608.2c: the target is destroyed, then the land enters; a spell whose only target has left does neither.
    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task BrokenBond_PutsALandOnlyWhenItResolves(int seats, bool targetStays)
    {
        using var game = NewGame(seats);
        var ring = game.Place(game.Bob, "Sol Ring");
        var land = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var bond = game.Place(game.Alice, "Broken Bond", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        game.Script(game.Alice).QueueFromHand(land);
        (await game.CastAsync(game.Alice, bond, ring)).Should().BeTrue();
        if (!targetStays) game.Leave(ring, ZoneType.Hand);
        await game.ResolveAsync();

        ring.Zone.Should().Be(targetStays ? ZoneType.Graveyard : ZoneType.Hand);
        land.Zone.Should().Be(targetStays ? ZoneType.Battlefield : ZoneType.Hand);
        bond.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 603.10a: a card that dies together with the others sees them die. Its own death puts in a creature card whose
    // mana value is 3 or less; the damage is dealt to each opponent.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CurzonDax_DamagesForEachOther_AndPutsACheapCreatureWhenItDies(int seats)
    {
        using var game = NewGame(seats);
        var curzon = (Permanent)game.Place(game.Alice, "Curzon Dax, Bound by Blood");
        var klingon = (Permanent)game.Place(game.Alice, "Warship Flight Crew");
        var warrior = (Permanent)game.Place(game.Alice, "Elvish Warrior");
        var early = (Permanent)game.Place(game.Alice, "Elvish Warrior");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Elvish Warrior");
        var cheap = game.Place(game.Alice, "Centaur Courser", ZoneType.Hand);
        game.Place(game.Alice, "Air Elemental", ZoneType.Hand);
        game.Place(game.Alice, "Forest", ZoneType.Hand);

        Die(game, bear, theirs);
        game.Services.Triggers.PendingCount.Should().Be(0, "neither noun, and another player's Warrior");
        Die(game, early);
        await game.ResolveAsync();
        game.Players.Select(player => player.LifeTotal).Should().Equal(
            [20, .. Enumerable.Repeat(19, seats - 1)], "each opponent, once");

        IReadOnlyList<ICard>? offered = null;
        game.Script(game.Alice).QueueFromHand(options => { offered = options; return options.Single(); });
        Die(game, curzon, klingon, warrior);
        game.Services.Triggers.PendingCount.Should().Be(3, "two others, and its own death");
        await game.ResolveAsync();

        game.Players.Select(player => player.LifeTotal).Should().Equal([20, .. Enumerable.Repeat(17, seats - 1)]);
        offered.Should().Equal(cheap);
        cheap.Zone.Should().Be(ZoneType.Battlefield);
        curzon.Zone.Should().Be(ZoneType.Graveyard);
    }

    private static void Die(TestGame game, params Permanent[] dying)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCardsTo([.. dying.Select(card => new ZoneMove(card, ZoneType.Graveyard, card.Owner!))]);
    }

    // CR 603.2: only its controller's second draw of the turn fires it, once; the card that draw drew may be the land put in.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnTheTrail_PutsALandTapped_AtTheSecondDrawOnly(int seats)
    {
        using var game = NewGame(seats, top: "Forest");
        game.Place(game.Alice, "On the Trail");
        void Draw(Player player, int count)
        {
            using var scope = game.Game.EnterScope();
            Fx.DrawCardsForTests(player, count);
        }

        Draw(game.Bob, 2);
        Draw(game.Alice, 1);
        game.Services.Triggers.PendingCount.Should().Be(0, "another player's draws, and a first draw");
        Draw(game.Alice, 1);
        Draw(game.Alice, 1);
        game.Services.Triggers.PendingCount.Should().Be(1, "the second draw, not the third");
        IReadOnlyList<ICard>? offered = null;
        game.Script(game.Alice).QueueFromHand(options => { offered = options; return options[0]; });
        await game.ResolveAsync();

        offered.Should().HaveCount(3);
        var put = (Permanent)offered![0];
        put.Zone.Should().Be(ZoneType.Battlefield);
        put.IsTapped.Should().BeTrue();
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(2);
    }

    // 3. CR 400.2: an opponent sees the same game whether the hand had no such card or its player declined.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task NoMatchingCard_LooksToTheOpponentsAsADeclineDoes(int seats)
    {
        var none = await ScoutAsSeenByOthers(seats, "Grizzly Bears");
        var declined = await ScoutAsSeenByOthers(seats, "Forest");

        none.Asked.Should().Be(0, "a player with no land card is not asked");
        declined.Asked.Should().Be(1);
        none.Events.Should().NotBeEmpty().And.Equal(declined.Events);
        none.OtherPrompts.Should().NotBeEmpty().And.Equal(declined.OtherPrompts);
        none.Events.Should().NotContain(e => e.Contains("Forest", StringComparison.Ordinal));
        declined.Events.Should().NotContain(e => e.Contains("Forest", StringComparison.Ordinal));
    }

    // CR 608.2d: the question names the kind of card and how it enters, and says that none may be chosen.
    [Theory]
    [InlineData("Sakura-Tribe Scout", "Forest", "You may put a land card from your hand onto the battlefield, or choose none")]
    [InlineData("Terrain Generator", "Forest", "You may put a basic land card from your hand onto the battlefield tapped, or choose none")]
    [InlineData("Didgeridoo", "Minotaur Abomination", "You may put a Minotaur permanent card from your hand onto the battlefield, or choose none")]
    public async Task TheQuestionSaysWhatTheCardIsFor(string source, string held, string question)
    {
        var table = Table(2, new Seat(Hand: [held], Battlefield: [source, "Wastes", "Wastes", "Wastes"]));
        using var live = table.Facade;
        var permanent = (Permanent)table.In(table.Alice, ZoneType.Battlefield, source);
        permanent.ClearSummoningSickness();
        string? asked = null;
        table.ChoiceAnswer = p =>
        {
            if (!IsHandChoice(live, p)) return null;
            asked = p.Label;
            return new ChoiceCommand(p.ChoiceView!.Kind, []);
        };

        var done = false;
        await table.RunAsync(table.InMain(() =>
        {
            if (done) return null;
            done = true;
            return new ActivateAbilityCommand(permanent.InstanceId, permanent.Abilities.OfType<ActivatedAbility>().Last().Id);
        }));

        table.Problems.Should().BeEmpty();
        asked.Should().Be(question);
    }

    private static bool IsHandChoice(GameFacade game, PromptDto p) =>
        game.LiveStack.CurrentlyResolving is not null && p.ChoiceView is not null && p.ExpectedKinds.Contains(nameof(ChoiceCommand));

    private static LiveTable Table(int seats, Seat alice) => seats == 2
        ? LiveTable.Create(alice, new Seat()) : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());

    private static async Task<(int Asked, List<string> Events, List<string> OtherPrompts)> ScoutAsSeenByOthers(int seats, string held)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(11));
        // A first turn draws at more than two seats (CR 103.8), so the library holds no land.
        var table = Table(seats, new Seat(Hand: [held], Battlefield: [Scout],
            Library: [.. Enumerable.Repeat("Lightning Bolt", 8)], Wastes: 0));
        using var live = table.Facade;
        var scout = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Scout);
        scout.ClearSummoningSickness();
        var events = new List<string>();
        var others = new List<string>();
        var asked = 0;
        using var sub = live.Subscribe(e => events.Add(Regex.Replace(JsonSerializer.Serialize(e, e.GetType()),
            "[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}|\"(?i:timestamp|occurredAt|at)\":\"[^\"]*\"", "_")));
        table.ChoiceAnswer = p =>
        {
            if (!IsHandChoice(live, p)) return null;
            asked++;
            return new ChoiceCommand(p.ChoiceView!.Kind, []);
        };
        table.Observe = p =>
        {
            if (p.PlayerId != table.Alice.Id) others.Add($"{live.Seats.ToList().FindIndex(s => s.Id == p.PlayerId)} {string.Join("/", p.ExpectedKinds)}");
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(scout.InstanceId,
            scout.Abilities.OfType<ActivatedAbility>().Single().Id)));
        table.Problems.Should().BeEmpty();
        table.Alice.Zones.Hand.GetCards().Select(c => c.Name).Should().Contain(held);
        return (asked, events, others);
    }

    // Akul: three other creatures pay for one card (CR 118.3), at sorcery speed and once each turn (CR 602.5b, 602.5d).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Akul_SacrificesThreeOthers_AndPutsACreature_OnceATurnAsASorcery(int seats)
    {
        using var game = NewGame(seats);
        var akul = (Permanent)game.Place(game.Alice, "Akul the Unrepentant");
        var ability = akul.Abilities.OfType<ActivatedAbility>().Single();
        var put = game.Place(game.Alice, "Craw Wurm", ZoneType.Hand);
        var fodder = Enumerable.Range(0, 2).Select(_ => game.Place(game.Alice, "Grizzly Bears")).ToList();
        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse("two other creatures and Akul are not three others");
        fodder.Add(game.Place(game.Alice, "Grizzly Bears"));

        game.SetTurn(game.Bob);
        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse("it is not Alice's turn");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueChoice(_ => [.. fodder.Cast<object>()]);
        game.Script(game.Alice).QueueFromHand(put);
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        fodder.Should().OnlyContain(card => card.Zone == ZoneType.Graveyard);
        akul.Zone.Should().Be(ZoneType.Battlefield);
        await game.ResolveAsync();

        put.Zone.Should().Be(ZoneType.Battlefield);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Grizzly Bears");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse("once each turn");
    }

    // 4. CR 608.2d: a decline puts nothing in, and a card that is not of the kind is not offered.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADeclineOrACardOfAnotherKind_PutsNothingIn(int seats)
    {
        using var game = NewGame(seats);
        var land = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var creature = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        IReadOnlyList<ICard>? offered = null;
        game.Script(game.Alice).QueueFromHand(options => { offered = options; return null; });
        await UseScout(game, game.Alice, game.Alice);
        await game.ResolveAsync();

        offered.Should().Equal(land);
        land.Zone.Should().Be(ZoneType.Hand);
        creature.Zone.Should().Be(ZoneType.Hand);
    }

    // CR 400.2: the card is of the printed kind as it is in the hand: the front face only (CR 712.6a), changeling (CR 702.73a),
    // devoid (CR 702.114a) and "a creature card in every zone but the battlefield" counted (CR 604.3).
    [Theory]
    [InlineData("Didgeridoo", "3", "Mistform Ultimus;Universal Automaton;Hurloon Minotaur", "Nameless Inversion;Grizzly Bears")]
    [InlineData("Mindwrack Liege", "UUUU", "Raging Goblin;Zephyr Sprite", "Eldrazi Skyspawner;Watchwolf;Lightning Bolt")]
    [InlineData("Dragon Arch", "2", "Watchwolf", "Grizzly Bears;Lightning Helix;Eldrazi Skyspawner")]
    [InlineData("Sakura-Tribe Scout", "", "Dryad Arbor;Steam Vents", "Bala Ged Recovery;Kazandu Mammoth")]
    [InlineData("Quicksilver Amulet", "4", "Grist, the Hunger Tide;Kazandu Mammoth;Boon Satyr", "Bala Ged Recovery;Sol Ring")]
    [InlineData("Thran Temporal Gateway", "4", "Sol Ring;Emrakul, the Aeons Torn", "Grizzly Bears;Forest")]
    [InlineData("Firebrand Ranger", "G", "Forest;Snow-Covered Forest", "Steam Vents;Dryad Arbor")]
    public async Task OnlyCardsOfThePrintedKindAreOffered(string source, string mana, string of, string others)
    {
        using var game = NewGame(2);
        var permanent = (Permanent)game.Place(game.Alice, source);
        permanent.ClearSummoningSickness();
        var kind = of.Split(';').Select(name => game.Place(game.Alice, name, ZoneType.Hand)).ToList();
        foreach (var name in others.Split(';')) game.Place(game.Alice, name, ZoneType.Hand);
        IReadOnlyList<ICard>? offered = null;
        game.Script(game.Alice).QueueFromHand(options => { offered = options; return null; });
        game.AddMana(game.Alice, mana);
        (await game.ActivateAsync(game.Alice, permanent.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        offered.Should().BeEquivalentTo(kind);
    }

    // 5. CR 202.3e: a card's X is 0 in the hand.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AManaValueLimit_CountsXAsZero(int seats)
    {
        using var game = NewGame(seats);
        var walker = game.Place(game.Alice, "Endless One", ZoneType.Hand);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var giant = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        var node = HandEntryEffectFamily.Read("you may put a creature card with mana value 2 or less from your hand onto the battlefield");
        node.Should().NotBeNull();
        var definition = CardDefinition.Instant("Fixture", "{0}");
        definition.Spell(_ => { }, node!);
        var card = game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice), ZoneType.Hand);
        IReadOnlyList<ICard>? offered = null;
        game.Script(game.Alice).QueueFromHand(options => { offered = options; return bears; });
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        offered.Should().BeEquivalentTo([walker, bears]);
        bears.Zone.Should().Be(ZoneType.Battlefield);
        giant.Zone.Should().Be(ZoneType.Hand);
    }

    // 6. CR 614.12: a land that enters tapped does, and one that asks as it enters asks.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALandThatEntersTapped_EntersTapped(int seats)
    {
        using var game = NewGame(seats);
        var gate = (Permanent)game.Place(game.Alice, "Boros Guildgate", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(gate);
        await UseScout(game, game.Alice, game.Alice);
        await game.ResolveAsync();

        gate.Zone.Should().Be(ZoneType.Battlefield);
        gate.IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALandThatAsksAsItEnters_Asks(int seats)
    {
        using var game = NewGame(seats);
        var cavern = game.Place(game.Alice, "Cavern of Souls", ZoneType.Hand);
        var asked = 0;
        game.Script(game.Alice).QueueChoice(options => { asked++; return [options[0]]; });
        game.Script(game.Alice).QueueFromHand(cavern);
        await UseScout(game, game.Alice, game.Alice);
        await game.ResolveAsync();

        cavern.Zone.Should().Be(ZoneType.Battlefield);
        asked.Should().Be(1, "the creature type is chosen as it enters");
    }

    // 7. CR 616.1: "enters tapped" and "enters untapped" both apply, and the land's controller orders them.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheControllerOrdersTheReplacementsOfTheEntry(int seats)
    {
        var tapped = new List<bool>();
        foreach (var first in new[] { 0, 1 })
        {
            using var game = NewGame(seats);
            game.Place(game.Bob, "Thalia, Heretic Cathar");
            game.Place(game.Alice, "Spelunking");
            var land = (Permanent)game.Place(game.Alice, "Mutavault", ZoneType.Hand);
            game.Script(game.Alice).QueueReplacementOrder(first);
            game.Script(game.Alice).QueueFromHand(land);
            await CastSpiral(game, game.Alice);
            await game.ResolveAsync();
            land.Zone.Should().Be(ZoneType.Battlefield);
            tapped.Add(land.IsTapped);
        }

        tapped.Should().BeEquivalentTo([true, false], "the order chosen decides");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALandPutTapped_EntersUntappedBesideSpelunking(int seats)
    {
        using var game = NewGame(seats);
        game.Place(game.Alice, "Spelunking");
        var land = (Permanent)game.Place(game.Alice, "Forest", ZoneType.Hand);
        var spell = game.Place(game.Alice, "Embrace the Paradox", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(land);
        game.AddMana(game.Alice, "3GU");
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        land.Zone.Should().Be(ZoneType.Battlefield);
        land.IsTapped.Should().BeFalse();
    }

    // 8. CR 303.4f, 303.4g: an Aura put in is attached as its controller chooses; with nothing to enchant it stays.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnAura_IsAttached_OrStaysInTheHand(int seats)
    {
        using (var game = NewGame(seats))
        {
            game.Place(game.Alice, "Kodama of the East Tree");
            game.Place(game.Bob, "Hill Giant");
            var aura = (Permanent)game.Place(game.Alice, "Pacifism", ZoneType.Hand);
            game.Script(game.Alice).QueueFromHand(aura);
            game.Enter(game.Alice, "Grizzly Bears");
            await game.ResolveAsync();

            aura.Zone.Should().Be(ZoneType.Battlefield);
            aura.AttachedTo.Should().NotBeNull();
        }

        using var bare = NewGame(seats);
        bare.Place(bare.Alice, "Kodama of the East Tree");
        var sprawl = bare.Place(bare.Alice, "Utopia Sprawl", ZoneType.Hand);
        bare.Script(bare.Alice).QueueFromHand(sprawl);
        bare.Enter(bare.Alice, "Grizzly Bears");
        await bare.ResolveAsync();

        sprawl.Zone.Should().Be(ZoneType.Hand, "there is no Forest to enchant");
    }

    // 9. CR 614.17: a card that can't enter is not put in. No card of the pool stops an entry from the hand, so the
    // prohibition is registered.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACardThatMayNotEnter_IsNotOfferedAndDoesNotEnter(int seats)
    {
        using var game = NewGame(seats);
        var barred = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var allowed = game.Place(game.Alice, "Island", ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == barred && move.ToZone == ZoneType.Battlefield, (_, _) => null, prohibition: true));
        IReadOnlyList<ICard>? offered = null;
        game.Script(game.Alice).QueueFromHand(options => { offered = options; return null; });
        await UseScout(game, game.Alice, game.Alice);
        await game.ResolveAsync();

        offered.Should().Equal(allowed);
        barred.Zone.Should().Be(ZoneType.Hand);
    }

    // 10. CR 109.5, 707.10: "your hand" is the controller's, of the ability and of a copy of the spell.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStolenScout_PutsFromItsControllersHand(int seats)
    {
        using var game = NewGame(seats);
        var owners = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var theirs = game.Place(game.Bob, "Forest", ZoneType.Hand);
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueFromHand(theirs);
        await UseScout(game, game.Alice, game.Bob);
        await game.ResolveAsync();

        theirs.Zone.Should().Be(ZoneType.Battlefield);
        ((Permanent)theirs).Controller.Should().BeSameAs(game.Bob);
        owners.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfGrowthSpiral_AsksItsOwnController(int seats)
    {
        using var game = NewGame(seats);
        var mine = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var theirs = game.Place(game.Bob, "Island", ZoneType.Hand);
        await CastSpiral(game, game.Alice);
        var copier = game.Place(game.Bob, "Reverberate", ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        game.Script(game.Bob).QueueFromHand(theirs);
        game.Script(game.Alice).QueueFromHand(mine);
        (await game.CastAsync(game.Bob, copier, game.Services.Stack.Top!)).Should().BeTrue();
        await game.ResolveAsync();

        theirs.Zone.Should().Be(ZoneType.Battlefield);
        ((Permanent)theirs).Controller.Should().BeSameAs(game.Bob);
        mine.Zone.Should().Be(ZoneType.Battlefield);
        ((Permanent)mine).Controller.Should().BeSameAs(game.Alice);
    }

    // 11. CR 800.4a: the player asked leaves; nothing enters and the game goes on.
    [Fact]
    public async Task TheChoosingPlayerConcedesWhileAsked_AtFourSeats()
    {
        var table = Table(4, new Seat(Hand: ["Forest"], Battlefield: [Scout]));
        using var live = table.Facade;
        var scout = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Scout);
        scout.ClearSummoningSickness();
        var forest = table.In(table.Alice, ZoneType.Hand, "Forest");
        Task? concession = null;
        PromptDto? retired = null;
        var after = new List<Guid>();
        table.CancelPrompt = p => ReferenceEquals(p, retired);
        table.Observe = p =>
        {
            if (table.Alice.HasLost) after.Add(p.PlayerId);
            if (concession is not null || !IsHandChoice(live, p)) return;
            retired = p;
            concession = live.ConcedeAsync(table.Alice.Id);
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(scout.InstanceId,
            scout.Abilities.OfType<ActivatedAbility>().Single().Id)));

        table.Problems.Should().BeEmpty();
        concession.Should().NotBeNull();
        await concession!.WaitAsync(HangGuard.Bound);
        forest.Zone.Should().NotBe(ZoneType.Battlefield);
        live.LiveStack.IsEmpty.Should().BeTrue();
        after.Should().NotBeEmpty().And.NotContain(table.Alice.Id);
    }

    // 12. A save made with the choice pending resumes to the same game.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASaveWithTheChoicePending_ResumesToTheSameGame(int seats)
    {
        const int seed = 6121;
        LiveTable Position() => Table(seats, new Seat(Hand: ["Forest", "Island"], Battlefield: [Scout]));
        static string Print(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        table.KeepOpeningHands = true;
        using var live = table.Facade;
        var scout = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Scout);
        scout.ClearSummoningSickness();
        GameSnapshot? saved = null;
        PromptDto? savedPrompt = null;
        string? atSave = null, resolved = null;
        table.ChoiceAnswer = p => IsHandChoice(live, p)
            ? new ChoiceCommand(p.ChoiceView!.Kind, [(p.ChoiceOptions?.Single(o => o.Label == "Island").Id
                ?? p.Candidates!.Single(c => c.Name == "Island").InstanceId)])
            : null;
        table.Observe = p =>
        {
            if (saved is null && IsHandChoice(live, p))
            {
                savedPrompt = p;
                atSave = Print(live);
                saved = live.SaveSnapshot();
            }
            else if (saved is not null && p.ExpectedKinds.Contains(nameof(PassPriorityCommand))) resolved ??= Print(live);
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(scout.InstanceId,
            scout.Abilities.OfType<ActivatedAbility>().Single().Id)));
        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();
        resolved.Should().NotBeNull().And.NotBe(atSave);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var restored = await GameFacade.FromSnapshot(snapshot, () =>
            {
                var position = Position();
                ((Permanent)position.In(position.Alice, ZoneType.Battlefield, Scout)).ClearSummoningSickness();
                return position.Facade;
            },
            facade => facade.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        Print(restored).Should().Be(atSave);
        // The replay asks its earlier questions again as it goes: the last one is the question that is open.
        async Task<PromptDto> Next()
        {
            var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            while (prompts.Reader.TryRead(out var later)) next = later;
            return next;
        }

        var prompt = await Next();
        prompt.PlayerId.Should().Be(savedPrompt!.PlayerId);
        prompt.ExpectedKinds.Should().Equal(savedPrompt.ExpectedKinds);
        var island = prompt.ChoiceOptions?.Single(o => o.Label == "Island").Id
            ?? prompt.Candidates!.Single(c => c.Name == "Island").InstanceId;
        await restored.SubmitAsync(new ChoiceCommand(prompt.ChoiceView!.Kind, [island]) { PlayerId = prompt.PlayerId })
            .WaitAsync(HangGuard.Bound);
        prompt = await Next();
        prompt.ExpectedKinds.Should().Contain(nameof(PassPriorityCommand));
        Print(restored).Should().Be(resolved);
    }

    // 12. A copy of the game made with the choice pending holds the hand as it is and shares nothing with the game. A copy
    // made inside a resolution does not carry the ability resolving (no card's own matter), so it is not resumed here; the
    // save above is the way a pending choice is continued.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyMadeWithTheChoicePending_SharesNothingWithTheGame(int seats)
    {
        using var game = NewGame(seats);
        var forest = game.Place(game.Alice, "Forest", ZoneType.Hand);
        SandboxGame? copy = null;
        string? pending = null, after = null;
        string Print() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        game.Script(game.Alice).QueueFromHand(_ =>
        {
            pending = Print();
            copy = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
            after = Print();
            return forest;
        });
        await UseScout(game, game.Alice, game.Alice);
        await game.ResolveAsync();

        after.Should().Be(pending);
        forest.Zone.Should().Be(ZoneType.Battlefield);
        var live = Print();
        var seat = copy!.State.PlayerFor(game.Alice);
        seat.Zones.Hand.GetCards().Should().ContainSingle().Which.Should().NotBeSameAs(forest).And.Subject.As<ICard>().Name
            .Should().Be("Forest");
        using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();
        Print().Should().Be(live);
    }
}
