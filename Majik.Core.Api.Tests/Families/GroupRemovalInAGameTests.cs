using FluentAssertions;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6518 step 1 — "Destroy all / exile all [group]" spells in real games: one event for the whole group (CR 701.8, 603.10a),
/// indestructible and regeneration (CR 702.12b, 701.19), control and ownership (CR 108.3, 109.5), tokens (CR 111.7, 704.5d),
/// mana value (CR 202.3), and what is judged as the spell resolves (CR 608.2h, 613).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class GroupRemovalInAGameTests
{
    private const string Myr = "Darksteel Myr";

    public static TheoryData<string> TargetCards() => new()
    {
        "Vanquish the Horde", "Ruinous Ultimatum", "Day of Judgment", "Wrath of God", "Damnation", "Damning Verdict",
        "Pest Control", "Final Judgment", "Hour of Reckoning", "Winds of Rath", "Gaze of Granite",
    };

    [Theory]
    [MemberData(nameof(TargetCards))]
    public void TheCard_IsPlayable_AndEveryLineOfItsRecordIsProved(string name)
    {
        var repo = EmbeddedCardRepository.Shared;
        foreach (var seats in new[] { 2, 3, 4 })
            CardPlayability.RefusedIn([name], repo, seats).Should().BeEmpty($"{name} at {seats} seats");
        CardRecords.All.Should().ContainKey(name);
        CardRecords.All[name].Lines.Should().OnlyContain(line => line.IsProved, name);
    }

    private static TestGame Table(int seats) => seats switch
    {
        2 => new TestGame(),
        3 => new TestGame(carol: new()),
        _ => new TestGame(carol: new(), dave: new()),
    };

    private static Permanent Put(TestGame game, Player owner, string name) => (Permanent)game.Place(owner, name);

    /// <summary>The land is a 1/1 creature that is still a land (CR 613.1d, 613.4b).</summary>
    private static void Animate(TestGame game, Permanent land)
    {
        game.Services.Effects.Register(TypeEffects.Animation(land, [], untilEndOfTurn: false));
        game.Services.Effects.Register(PtEffects.AnimatedBasePt(land, 1, 1, untilEndOfTurn: false));
        land.IsEffectivelyCreature().Should().BeTrue("the arrange step animated it");
    }

    private static Creature Token(TestGame game, Player controller) =>
        TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec("Bear", 2, 2,
            Subtypes: [CardSubtype.Bear], Colors: [ManaColor.Green]), controller, game.Services.Zones);

    private static async Task<Card> Cast(TestGame game, Player caster, string name, int x = -1)
    {
        var card = game.Place(caster, name, ZoneType.Hand);
        var cost = EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost!;
        game.AddMana(caster, SpellLines.Mana(cost.Replace("{X}", x < 0 ? "" : $"{{{x}}}", StringComparison.Ordinal)));
        if (x >= 0) game.Script(caster).QueueX(x);
        game.SetTurn(caster);
        (await game.CastAsync(caster, card)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(card)?.Reason})");
        return card;
    }

    private static async Task CastAndResolve(TestGame game, Player caster, string name, int x = -1)
    {
        await Cast(game, caster, name, x);
        await game.ResolveAsync();
    }

    private static void Gone(IEnumerable<Permanent> permanents, ZoneType to, string because)
    {
        foreach (var permanent in permanents) permanent.Zone.Should().Be(to, $"{permanent.Name}: {because}");
    }

    private static void Stay(params Permanent[] permanents)
    {
        foreach (var permanent in permanents) permanent.Zone.Should().Be(ZoneType.Battlefield, permanent.Name);
    }

    // ── One event for the group ─────────────────────────────────────────

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task VanquishTheHorde_EveryCreatureOfEverySeat_DiesInOneEvent(int seats)
    {
        using var game = Table(seats);
        var creatures = game.Players.SelectMany(seat => new[] { Put(game, seat, "Grizzly Bears"), Put(game, seat, "Ornithopter") }).ToList();
        var land = Put(game, game.Alice, "Forest");
        var moves = game.Record<CardMovedEvent>();

        await CastAndResolve(game, game.Alice, "Vanquish the Horde");

        Gone(creatures, ZoneType.Graveyard, "CR 701.8a");
        Stay(land);
        var died = moves.Where(e => e.FromZone == ZoneType.Battlefield).ToList();
        died.Should().HaveCount(creatures.Count);
        died[0].Simultaneous.Should().NotBeNull("they are destroyed at the same time (CR 603.10a)");
        died.Should().OnlyContain(e => ReferenceEquals(e.Simultaneous, died[0].Simultaneous));
    }

    // CR 702.12b: indestructible stays under destroy and leaves under exile.
    [Theory]
    [InlineData("Day of Judgment", ZoneType.Battlefield)]
    [InlineData("Wrath of God", ZoneType.Battlefield)]
    [InlineData("Final Judgment", ZoneType.Exile)]
    public async Task Indestructible_StaysWhenDestroyed_AndIsExiled(string name, ZoneType myrEnds)
    {
        using var game = new TestGame();
        var myr = Put(game, game.Bob, Myr);
        var bears = Put(game, game.Bob, "Grizzly Bears");

        await CastAndResolve(game, game.Alice, name);

        myr.Zone.Should().Be(myrEnds);
        bears.Zone.Should().NotBe(ZoneType.Battlefield);
    }

    // CR 701.19a, 701.19c.
    [Theory]
    [InlineData("Day of Judgment", true)]
    [InlineData("Wrath of God", false)]
    [InlineData("Damnation", false)]
    [InlineData("Winds of Rath", false)]
    public async Task ARegenerationShield_SavesUnlessTheTextSaysItCannot(string name, bool saved)
    {
        using var game = new TestGame();
        var bears = Put(game, game.Bob, "Grizzly Bears");
        bears.AddRegenerationShield();

        await CastAndResolve(game, game.Alice, name);

        bears.Zone.Should().Be(saved ? ZoneType.Battlefield : ZoneType.Graveyard);
        bears.IsTapped.Should().Be(saved);
        if (saved) bears.RegenerationShieldCount.Should().Be(0, "the shield is used up (CR 701.19a)");
    }

    [Fact]
    public async Task TwoBloodArtists_EachSeesEveryDeath()
    {
        using var game = new TestGame();
        var mine = Put(game, game.Alice, "Blood Artist");
        var theirs = Put(game, game.Bob, "Blood Artist");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Bob).QueueTargets([game.Alice]);
        game.Script(game.Bob).QueueTargets([game.Alice]);
        game.Script(game.Bob).QueueTargets([game.Alice]);

        await CastAndResolve(game, game.Alice, "Day of Judgment");
        await game.ResolveAsync();

        Gone([mine, theirs, bears], ZoneType.Graveyard, "CR 701.8a");
        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((20, 20), "each drains three times and is drained three times (CR 603.10a)");
    }

    // CR 108.3, 603.10a: the stolen creature goes to its owner's graveyard.
    [Fact]
    public async Task AStolenCreature_GoesToItsOwnersGraveyard()
    {
        using var game = new TestGame(carol: new());
        var bears = Put(game, game.Bob, "Grizzly Bears");
        bears.ChangeController(game.Carol);

        await CastAndResolve(game, game.Alice, "Day of Judgment");

        game.Bob.Zones.Graveyard.GetCards().Should().Contain(bears);
        game.Carol.Zones.Graveyard.GetCards().Should().NotContain(bears);
    }

    // CR 614.6, 903.9a.
    [Fact]
    public async Task RuinousUltimatum_ARestInPeaceDestroyedWithTheCreatures_ExilesThemAll_AndTheCommanderOwnerIsAsked()
    {
        using var game = new TestGame(
            alice: new TestSeat(Commanders: ["Isamaru, Hound of Konda"]),
            bob: new TestSeat(Commanders: ["Ragavan, Nimble Pilferer"]),
            format: Majik.Core.Rules.GameFormat.Commander);
        var rest = Put(game, game.Bob, "Rest in Peace");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var commander = (Permanent)game.CommandersOf(game.Bob)[0];
        game.Services.Zones.MoveCard(commander, ZoneType.Command, ZoneType.Battlefield, game.Bob);
        game.Script(game.Bob).QueueYesNo(true);

        await CastAndResolve(game, game.Alice, "Ruinous Ultimatum");
        game.CheckStateBasedActions();

        Gone([rest, bears], ZoneType.Exile, "Rest in Peace replaces the move to the graveyard (CR 614.6)");
        commander.Zone.Should().Be(ZoneType.Command, "its owner was asked after it was exiled (CR 903.9a)");
    }

    // CR 111.7, 704.5d.
    [Fact]
    public async Task HourOfReckoning_DestroysNontokenCreaturesOnly_AndATokenDeathTriggersUnderDayOfJudgment()
    {
        using var game = new TestGame();
        var token = Token(game, game.Bob);
        var bears = Put(game, game.Bob, "Grizzly Bears");

        await CastAndResolve(game, game.Alice, "Hour of Reckoning");

        Stay(token);
        bears.Zone.Should().Be(ZoneType.Graveyard);

        Put(game, game.Alice, "Blood Artist");
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        await CastAndResolve(game, game.Alice, "Day of Judgment");
        await game.ResolveAsync();

        game.Bob.Zones.Battlefield.GetCards().Should().BeEmpty("the token died");
        game.Bob.Zones.Graveyard.GetCards().Should().NotContain(token, "a token ceases to exist (CR 704.5d)");
        game.Bob.LifeTotal.Should().Be(18, "the Artist's own death and the token's");
    }

    // CR 109.5, 702.16, 702.11: judged by current controller; hexproof and protection do not help against a group.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task RuinousUltimatum_TakesWhatOpponentsControlNow_WhateverProtectsIt(int seats)
    {
        using var game = Table(seats);
        var stolenFromThem = Put(game, game.Bob, "Grizzly Bears");
        stolenFromThem.ChangeController(game.Alice);
        var stolenFromCaster = Put(game, game.Alice, "Serra Angel");
        stolenFromCaster.ChangeController(game.Bob);
        var theirs = game.Players.Skip(1).SelectMany(seat => new[]
        {
            Put(game, seat, "Slippery Bogle"), Put(game, seat, "White Knight"), Put(game, seat, "Sol Ring"),
            Put(game, seat, "Seal of Fire"), Put(game, seat, "Karn Liberated"),
        }).ToList();
        var lands = game.Players.Select(seat => Put(game, seat, "Forest")).ToList();
        var mine = Put(game, game.Alice, "Sol Ring");

        await CastAndResolve(game, game.Alice, "Ruinous Ultimatum");

        Gone(theirs.Append(stolenFromCaster), ZoneType.Graveyard, "an opponent controls it");
        Stay([.. lands, stolenFromThem, mine]);
    }

    // CR 202.3: a token 0, a copy the copied cost, a face-down permanent 0, an X permanent X = 0, a transformed card the front.
    [Fact]
    public async Task PestControl_ReadsManaValueAsItIsNow()
    {
        using var game = new TestGame();
        var token = Token(game, game.Bob);
        var ring = Put(game, game.Bob, "Sol Ring");
        var ringCopy = TokenFactory.CreateCopies(ring, game.Bob, 1, game.Services.Zones).Single();
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var bearsCopy = TokenFactory.CreateCopies(bears, game.Bob, 1, game.Services.Zones).Single();
        var faceDown = Put(game, game.Bob, "Serra Angel");
        faceDown.MarkFaceDown();
        var chalice = Put(game, game.Bob, "Chalice of the Void");
        var aberration = Put(game, game.Bob, "Delver of Secrets // Insectile Aberration");
        ((Card)aberration).MdfcState!.Transform();
        var land = Put(game, game.Bob, "Forest");

        await CastAndResolve(game, game.Alice, "Pest Control");

        Stay(bears, bearsCopy, land);
        Gone([ring, faceDown, chalice, aberration], ZoneType.Graveyard, "mana value 1 or less");
        game.Bob.Zones.Battlefield.GetCards().Should().BeEquivalentTo(new ICard[] { bears, bearsCopy, land });
        token.Zone.Should().NotBe(ZoneType.Battlefield);
        ringCopy.Zone.Should().NotBe(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(5)]
    public async Task GazeOfGranite_DestroysNonlandPermanentsUpToX_AndNeverALand(int x)
    {
        using var game = new TestGame();
        var petal = Put(game, game.Alice, "Lotus Petal");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var angel = Put(game, game.Bob, "Serra Angel");
        var karn = Put(game, game.Bob, "Karn Liberated");
        var forest = Put(game, game.Bob, "Forest");
        var animated = Put(game, game.Bob, "Forest");
        Animate(game, animated);

        await CastAndResolve(game, game.Alice, "Gaze of Granite", x);

        petal.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(x >= 2 ? ZoneType.Graveyard : ZoneType.Battlefield);
        angel.Zone.Should().Be(x >= 5 ? ZoneType.Graveyard : ZoneType.Battlefield);
        Stay(karn, forest, animated);
    }

    // CR 303.4, 122.1.
    [Fact]
    public async Task WindsOfRath_AnAuraSaves_AndEquipmentDoesNot()
    {
        using var game = new TestGame();
        var enchanted = Put(game, game.Bob, "Grizzly Bears");
        Put(game, game.Alice, "Pacifism").AttachTo(enchanted);
        var equipped = Put(game, game.Bob, "Hill Giant");
        Put(game, game.Bob, "Bonesplitter").AttachTo(equipped);

        await CastAndResolve(game, game.Alice, "Winds of Rath");

        Stay(enchanted);
        equipped.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task DamningVerdict_ACounterOfAnyKindSaves()
    {
        using var game = new TestGame();
        var plus = Put(game, game.Bob, "Grizzly Bears");
        plus.Counters.Add(CounterType.PlusOnePlusOne, 1);
        var minus = Put(game, game.Bob, "Hill Giant");
        minus.Counters.Add(CounterType.MinusOneMinusOne, 1);
        var charge = Put(game, game.Bob, "Ornithopter");
        charge.Counters.Add(CounterType.Charge, 1);
        var bare = Put(game, game.Bob, "Serra Angel");

        await CastAndResolve(game, game.Alice, "Damning Verdict");

        Stay(plus, minus, charge);
        bare.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 608.2h, 613: what a permanent is as the spell resolves.
    [Fact]
    public async Task WhatIsACreatureAsTheSpellResolves_IsJudgedThen()
    {
        using var game = new TestGame();
        var animated = Put(game, game.Bob, "Forest");
        var was = Put(game, game.Bob, "Heliod, Sun-Crowned");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        await Cast(game, game.Alice, "Day of Judgment");
        Animate(game, animated);

        await game.ResolveAsync();

        animated.Zone.Should().Be(ZoneType.Graveyard, "it is a creature now");
        bears.Zone.Should().Be(ZoneType.Graveyard);
        Stay(was);
    }

    // CR 109.5: the caster's creatures are untouched by a group of the opponents'.
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task AnEmptyBoard_ResolvesWithNoEvent_AndNoPrompt(int seats)
    {
        foreach (var name in new[] { "Day of Judgment", "Final Judgment", "Ruinous Ultimatum", "Pest Control" })
        {
            using var game = Table(seats);
            var moves = game.Record<CardMovedEvent>();
            var card = await Cast(game, game.Alice, name);

            await game.ResolveAsync();

            card.Zone.Should().Be(ZoneType.Graveyard);
            moves.Where(e => e.FromZone == ZoneType.Battlefield).Should().BeEmpty(name);
        }
    }
}
