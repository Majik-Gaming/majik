using FluentAssertions;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6518 step 3 — "[this spell] deals N damage to each [group]" spells in real games: one damage event for every recipient
/// (CR 120.4), who is a recipient (CR 109.5, 800.4a), what a source's abilities and each recipient's protection do
/// (CR 702.2b, 702.15b, 702.16e, 702.80a, 702.90), and what is counted as the spell resolves (CR 608.2h).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class GroupDamageInAGameTests
{
    private const string Myr = "Darksteel Myr";

    public static TheoryData<string> TargetCards() => new()
    {
        "Blasphemous Act", "Chain Reaction", "Storm's Wrath", "Breath Weapon", "Magmaquake", "Starstorm",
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

    // ── Damage is dealt together, and the deaths follow together ────────

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task BlasphemousAct_DealsEveryCreatureItsShare_BeforeAnyOfThemDies(int seats)
    {
        using var game = Table(seats);
        var creatures = game.Players.SelectMany(seat => new[] { Put(game, seat, "Grizzly Bears"), Put(game, seat, "Ornithopter") }).ToList();
        var myr = Put(game, game.Bob, Myr);
        var karn = await game.EnterAsync(game.Bob, "Karn Liberated");
        var log = new List<string>();
        var hits = new List<DamageDealtEvent>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(e => { hits.Add(e); log.Add("damage"); });
        var moves = new List<CardMovedEvent>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.FromZone != ZoneType.Battlefield) return;
            moves.Add(e);
            log.Add("death");
        });

        await Cast(game, game.Alice, "Blasphemous Act");
        // Lethal damage is already marked on one: it is dealt its share all the same.
        ((Creature)myr).TakeDamage(5);
        await game.ResolveAsync();

        hits.Should().HaveCount(creatures.Count + 1).And.OnlyContain(h => h.Amount == 13 && h.TargetPlayer == null);
        hits.Select(h => h.TargetCard).Should().BeEquivalentTo(creatures.Append(myr), "no planeswalker and no player is named");
        log.IndexOf("death").Should().Be(hits.Count, "every recipient has its damage before anything dies (CR 704.4)");
        moves.Should().HaveCount(creatures.Count);
        moves[0].Simultaneous.Should().NotBeNull("one state-based action check destroys them (CR 704.3)");
        moves.Should().OnlyContain(e => ReferenceEquals(e.Simultaneous, moves[0].Simultaneous));
        myr.Zone.Should().Be(ZoneType.Battlefield, "indestructible (CR 702.12b)");
        karn.Zone.Should().Be(ZoneType.Battlefield);
        game.Players.Select(p => p.LifeTotal).Should().AllBeEquivalentTo(20);
    }

    [Fact]
    public async Task TwoBloodArtists_DamagedToDeathTogether_EachSeeEveryDeath()
    {
        using var game = new TestGame();
        var mine = Put(game, game.Alice, "Blood Artist");
        var theirs = Put(game, game.Bob, "Blood Artist");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        for (var i = 0; i < 3; i++)
        {
            game.Script(game.Alice).QueueTargets([game.Bob]);
            game.Script(game.Bob).QueueTargets([game.Alice]);
        }

        await CastAndResolve(game, game.Alice, "Blasphemous Act");
        await game.ResolveAsync();

        foreach (var dead in new[] { mine, theirs, bears }) dead.Zone.Should().Be(ZoneType.Graveyard, dead.Name);
        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((20, 20), "each drains three times and is drained three times (CR 603.10a)");
    }

    // ── Who is named ────────────────────────────────────────────────────

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task StormsWrath_DealsCreaturesAndPlaneswalkers_AndNoPlayer(int seats)
    {
        using var game = Table(seats);
        var bears = game.Players.Select(seat => Put(game, seat, "Grizzly Bears")).ToList();
        var karns = new List<Permanent>();
        foreach (var seat in game.Players) karns.Add((Permanent)await game.EnterAsync(seat, "Karn Liberated"));
        var land = Put(game, game.Bob, "Forest");
        var loyalty = karns[0].Counters.Count(CounterType.Loyalty);
        var hits = game.Record<DamageDealtEvent>();

        await CastAndResolve(game, game.Alice, "Storm's Wrath");

        hits.Should().HaveCount(bears.Count + karns.Count).And.OnlyContain(h => h.Amount == 4 && h.TargetPlayer == null);
        karns.Should().OnlyContain(k => k.Counters.Count(CounterType.Loyalty) == loyalty - 4);
        bears.Should().OnlyContain(b => b.Zone == ZoneType.Graveyard);
        land.Zone.Should().Be(ZoneType.Battlefield);
        game.Players.Select(p => p.LifeTotal).Should().AllBeEquivalentTo(20);
    }

    [Fact]
    public async Task BreathWeapon_SparesDragons()
    {
        using var game = new TestGame();
        var dragon = Put(game, game.Bob, "Shivan Dragon");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var mine = Put(game, game.Alice, "Elite Vanguard");
        var hits = game.Record<DamageDealtEvent>();

        await CastAndResolve(game, game.Alice, "Breath Weapon");

        hits.Select(h => h.TargetCard).Should().BeEquivalentTo(new ICard[] { bears, mine });
        dragon.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task Magmaquake_DealsXToCreaturesWithoutFlyingAndToPlaneswalkers(int x)
    {
        using var game = new TestGame(carol: new());
        var angel = Put(game, game.Bob, "Serra Angel");
        var giant = Put(game, game.Carol, "Hill Giant");
        var karn = (Permanent)await game.EnterAsync(game.Carol, "Karn Liberated");
        var loyalty = karn.Counters.Count(CounterType.Loyalty);
        var hits = game.Record<DamageDealtEvent>();

        await CastAndResolve(game, game.Alice, "Magmaquake", x);

        hits.Should().HaveCount(x == 0 ? 0 : 2);
        karn.Counters.Count(CounterType.Loyalty).Should().Be(loyalty - x);
        giant.Zone.Should().Be(x == 3 ? ZoneType.Graveyard : ZoneType.Battlefield);
        angel.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 120.3: a permanent that is a creature and a planeswalker is dealt one damage with both results.
    [Theory]
    [InlineData("Storm's Wrath", -1, 4)]
    [InlineData("Magmaquake", 2, 2)]
    public async Task ACreaturePlaneswalker_IsDealtOneDamage_WithBothResults(string name, int x, int amount)
    {
        using var game = new TestGame();
        var karn = (Permanent)await game.EnterAsync(game.Bob, "Karn Liberated");
        game.Services.Effects.Register(TypeEffects.Animation(karn, [], untilEndOfTurn: false));
        game.Services.Effects.Register(PtEffects.AnimatedBasePt(karn, 9, 9, untilEndOfTurn: false));
        karn.IsEffectivelyCreature().Should().BeTrue("the arrange step animated it");
        var loyalty = karn.Counters.Count(CounterType.Loyalty);
        var hits = game.Record<DamageDealtEvent>();

        await CastAndResolve(game, game.Alice, name, x);

        hits.Should().ContainSingle().Which.Amount.Should().Be(amount);
        karn.MarkedDamage.Should().Be(amount);
        karn.Counters.Count(CounterType.Loyalty).Should().Be(loyalty - amount);
    }

    // ── X ───────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task ChainReaction_CountsEverySeatsCreatures_OnceAsItResolves(int seats)
    {
        using var game = Table(seats);
        var walls = game.Players.Select(seat => Put(game, seat, "Wall of Stone")).ToList();
        var stolen = Put(game, game.Bob, "Wall of Stone");
        stolen.ChangeController(game.Alice);
        var leaving = Put(game, game.Bob, "Grizzly Bears");
        await Cast(game, game.Alice, "Chain Reaction");
        // In response: one leaves and two tokens arrive.
        game.Services.Zones.MoveCard(leaving, ZoneType.Battlefield, ZoneType.Exile, game.Bob);
        var tokens = new[] { Token(game, game.Alice), Token(game, game.Bob) };
        var hits = game.Record<DamageDealtEvent>();

        await game.ResolveAsync();

        var count = walls.Count + 1 + tokens.Length;
        hits.Should().HaveCount(count).And.OnlyContain(h => h.Amount == count);
        stolen.MarkedDamage.Should().Be(count);
        tokens.Should().OnlyContain(t => t.Zone != ZoneType.Battlefield, "their deaths do not shrink X");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task Starstorm_DealsTheAnnouncedX(int x)
    {
        using var game = new TestGame(carol: new());
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var angel = Put(game, game.Carol, "Serra Angel");
        var hits = game.Record<DamageDealtEvent>();

        await CastAndResolve(game, game.Alice, "Starstorm", x);

        hits.Select(h => h.Amount).Should().Equal(x == 0 ? [] : [2, 2]);
        bears.Zone.Should().Be(x == 2 ? ZoneType.Graveyard : ZoneType.Battlefield);
        angel.MarkedDamage.Should().Be(x);
    }

    // CR 707.10: a copy keeps the X of the spell it copies.
    [Fact]
    public async Task ACopiedStarstorm_DealsTheSameXAgain()
    {
        using var game = new TestGame(carol: new());
        var wall = Put(game, game.Carol, "Wall of Stone");
        var storm = game.Place(game.Alice, "Starstorm", ZoneType.Hand);
        var twincast = game.Place(game.Bob, "Twincast", ZoneType.Hand);
        game.AddMana(game.Alice, "5RR");
        game.Script(game.Alice).QueueX(3);
        game.SetTurn(game.Alice);
        (await game.CastAsync(game.Alice, storm)).Should().BeTrue();
        game.AddMana(game.Bob, "UU");
        (await game.CastAsync(game.Bob, twincast, game.Services.Stack.Top!)).Should().BeTrue();

        await game.ResolveAsync();

        wall.MarkedDamage.Should().Be(6);
    }

    // ── Each recipient's own protection, shield and source's abilities ──

    // CR 702.16e, 615.7, 615.12.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BlasphemousAct_ProtectionAndShieldsApplyRecipientByRecipient(bool cantBePrevented)
    {
        using var game = new TestGame();
        var knight = Put(game, game.Bob, "Kor Firewalker");
        var shielded = Put(game, game.Bob, "Wall of Stone");
        var plain = Put(game, game.Bob, "Grizzly Bears");
        game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(shielded, 3));
        if (cantBePrevented)
        {
            game.Script(game.Alice).QueueTargets([game.Bob]);
            // Kor Firewalker's "you may gain 1 life" for each red spell.
            game.Script(game.Bob).QueueYesNo(false);
            var crack = game.Place(game.Alice, "Skullcrack", ZoneType.Hand);
            game.AddMana(game.Alice, "1R");
            (await game.CastAsync(game.Alice, crack, game.Bob)).Should().BeTrue();
            await game.ResolveAsync();
        }

        var hits = game.Record<DamageDealtEvent>();
        game.Script(game.Bob).QueueYesNo(false);
        await CastAndResolve(game, game.Alice, "Blasphemous Act");

        var dealt = hits.ToDictionary(h => (ICard)h.TargetCard!, h => h.Amount);
        dealt.GetValueOrDefault(knight).Should().Be(cantBePrevented ? 13 : 0, "protection from red prevents it (CR 702.16e)");
        dealt[shielded].Should().Be(cantBePrevented ? 13 : 10);
        dealt[plain].Should().Be(13);
        knight.Zone.Should().Be(cantBePrevented ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    // A permanent's "it deals 1 damage to each other creature [and each player]", for the source abilities no
    // group-damage spell in the pool can be given (CR 702.2b, 702.15b, 702.80a, 702.90).
    private static Creature Source(TestGame game, string keyword, DamagedPlayers players) =>
        (Creature)DefinitionBuild.Build(CardDefinition.Creature("Test Source", "{R}", 1, 9)
            .WithKeyword(keyword)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(),
                new EffectDef.DealDamage(new Affected.Each(Selector.Permanents(
                    ObjectFilter.Is(CardType.Creature) & ObjectFilter.Other)), new QuantityDef.Fixed(1))
                { Players = players }, Seq<TargetSpec>.Empty))
            .Build(), game.Alice);

    [Theory]
    [InlineData("Lifelink", 2)]
    [InlineData("Lifelink", 4)]
    [InlineData("Deathtouch", 3)]
    [InlineData("Wither", 3)]
    [InlineData("Infect", 3)]
    public async Task ASourcesAbilities_ApplyToEveryRecipient(string keyword, int seats)
    {
        using var game = Table(seats);
        var walls = game.Players.Select(seat => (Creature)Put(game, seat, "Wall of Stone")).ToList();
        var myr = Put(game, game.Bob, Myr);
        var gains = game.Record<LifeChangedEvent>();
        var hits = game.Record<DamageDealtEvent>();

        var source = (Creature)await game.EnterAsync(game.Alice, Source(game, keyword, DamagedPlayers.Opponents));
        await game.ResolveAsync();

        // Every other creature and every opponent, never the source or its controller.
        hits.Should().HaveCount(walls.Count + 1 + seats - 1).And.OnlyContain(h => h.Amount == 1);
        hits.Select(h => h.TargetCard).Should().NotContain(source);
        hits.Select(h => h.TargetPlayer).Should().NotContain(game.Alice);
        var gained = gains.Where(g => g.Player == game.Alice && g.NewLife > g.PreviousLife).ToList();
        if (keyword == "Lifelink")
        {
            gained.Should().ContainSingle("one gain for one damage event (CR 119.9)")
                .Which.NewLife.Should().Be(20 + walls.Count + 1 + seats - 1);
        }
        else
        {
            gained.Should().BeEmpty();
        }
        walls.Should().OnlyContain(w => keyword == "Deathtouch"
            ? w.Zone == ZoneType.Graveyard
            : w.Zone == ZoneType.Battlefield);
        if (keyword is "Wither" or "Infect")
            walls.Should().OnlyContain(w => w.Counters.Count(CounterType.MinusOneMinusOne) == 1 && w.MarkedDamage == 0);
        // -1/-1 counters put a 0/1 to toughness 0, which indestructible does not survive (CR 704.5f).
        myr.Zone.Should().Be(keyword is "Wither" or "Infect" ? ZoneType.Graveyard : ZoneType.Battlefield);
        foreach (var opponent in game.Players.Skip(1))
        {
            opponent.LifeTotal.Should().Be(keyword == "Infect" ? 20 : 19);
            opponent.PoisonCounters.Should().Be(keyword == "Infect" ? 1 : 0);
        }
    }

    // CR 120.4b, 615: a static of a recipient that dies of the same damage still applies to every other recipient.
    [Fact]
    public async Task ARecipientThatProtectsOthers_ProtectsThemFromTheSameEventThatKillsIt()
    {
        using var game = new TestGame();
        var gisela = Put(game, game.Bob, "Gisela, Blade of Goldnight");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var wall = Put(game, game.Bob, "Wall of Stone");
        var hits = game.Record<DamageDealtEvent>();

        await CastAndResolve(game, game.Alice, "Blasphemous Act");

        var dealt = hits.ToDictionary(h => (ICard)h.TargetCard!, h => h.Amount);
        (dealt[gisela], dealt[bears], dealt[wall]).Should().Be((6, 6, 6), "half is prevented, rounded up");
        gisela.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 800.4a, 102.2: "each player" is each player in the game.
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Earthquake_EachPlayerStillInTheGame_AndNoneWhoLeft(int seats)
    {
        using var game = seats == 3
            ? new TestGame(carol: new TestSeat(Life: 0))
            : new TestGame(carol: new TestSeat(Life: 0), dave: new());
        game.CheckStateBasedActions();
        var carol = game.Players.Single(p => p.Name == "Carol");
        carol.HasLost.Should().BeTrue();
        var karn = (Permanent)await game.EnterAsync(game.Bob, "Karn Liberated");
        var loyalty = karn.Counters.Count(CounterType.Loyalty);
        var hits = game.Record<DamageDealtEvent>();

        await CastAndResolve(game, game.Alice, "Earthquake", 2);

        hits.Select(h => h.TargetPlayer).Should().Equal(game.Players.Where(p => p != carol));
        karn.Counters.Count(CounterType.Loyalty).Should().Be(loyalty, "no planeswalker is named");
    }

    // ── Nothing to damage ───────────────────────────────────────────────

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task AnEmptyBoard_ResolvesWithNoEvent_AndNoPrompt(int seats)
    {
        foreach (var name in new[] { "Blasphemous Act", "Chain Reaction", "Storm's Wrath", "Breath Weapon", "Magmaquake", "Starstorm" })
        {
            using var game = Table(seats);
            var hits = game.Record<DamageDealtEvent>();
            var hasX = EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost!.Contains("{X}", StringComparison.Ordinal);
            var card = await Cast(game, game.Alice, name, hasX ? 2 : -1);

            await game.ResolveAsync();

            card.Zone.Should().Be(ZoneType.Graveyard);
            hits.Should().BeEmpty(name);
            game.Players.Select(p => p.LifeTotal).Should().AllBeEquivalentTo(20);
        }
    }
}
