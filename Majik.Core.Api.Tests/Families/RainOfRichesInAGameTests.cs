using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "The first spell you cast each turn that mana from a Treasure was spent to cast has cascade." (CR 604.1, 601.2h-i,
/// 109.5, 702.85a) played in real games through the cast pipeline with Rain of Riches. The turn's casts are read per
/// caster, whether or not the enchantment was on the battlefield for them.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(FirstTreasureSpellCascadeFamily.FamilyName)]
public sealed partial class RainOfRichesInAGameTests
{
    internal const string Family = "line." + FirstTreasureSpellCascadeFamily.FamilyName;
    private static readonly FirstTreasureSpellCascadeFamily Reader = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Cards() => Reader.Cards();

    internal const string Rain = "Rain of Riches";
    internal const string Bear = "Grizzly Bears";      // {1}{G}
    internal const string Lions = "Savannah Lions";    // {W}
    internal const string Plea = "Ardent Plea";        // enchantment with its own cascade, {1}{W}{U}
    internal const string Line = "The first spell you cast each turn that mana from a Treasure was spent to cast has cascade.";

    // The first seat's library is the cards given, top first; the others hold Islands.
    internal static TestGame NewTable(int seats, params string[] library)
    {
        var islands = new TestSeat(Deck: [.. Enumerable.Repeat("Island", 10)]);
        return new TestGame(new TestSeat(Deck: library), islands, seats > 2 ? islands : null);
    }

    internal static TestGame NewTable(params string[] library) => NewTable(2, library);

    internal static string[] Names(IEnumerable<ICard> cards) => [.. cards.Select(card => card.Name)];

    internal static string[] CastNames(IEnumerable<SpellCastEvent> casts) => [.. casts.Select(cast => cast.Spell.Card.Name)];

    internal static IReadOnlyList<TriggeredAbility> Cascades(TestGame game) =>
        [.. game.Services.Triggers.WaitingOrDelayed.Concat(game.Services.Stack.GetAll().OfType<ITriggeredAbility>())
            .OfType<TriggeredAbility>().Where(trigger => trigger.KeywordName == "Cascade")];

    internal static Permanent[] Treasures(Player player) =>
        [.. player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.Name == "Treasure Token")];

    private static async Task TapAsync(TestGame game, Player player, Permanent treasure, ManaColor color)
    {
        var ability = treasure.Abilities.OfType<IManaAbility>()
            .First(a => ManaUnit.Of(a.ManaGenerated, default, ManaDuration.Step).Single().Color == color);
        (await game.ActAsync(player, new PriorityAction.ActivateManaAbility(treasure, ability))).Should().BeTrue();
    }

    /// <summary>One Treasure made and sacrificed: its mana floats.</summary>
    internal static async Task FloatTreasureAsync(TestGame game, Player player, ManaColor color)
    {
        var treasure = (Permanent)TokenFactory.CreateTreasure(player);
        if (treasure.Zone != ZoneType.Battlefield) game.Place(player, treasure);
        await TapAsync(game, player, treasure, color);
    }

    /// <summary>Casts <see cref="Bear"/> from the hand with one mana from a Treasure and one other.</summary>
    internal static async Task<Card> CastBearWithTreasureAsync(TestGame game, Player player)
    {
        var bear = game.Place(player, Bear, ZoneType.Hand);
        await FloatTreasureAsync(game, player, ManaColor.Green);
        game.AddMana(player, "1");
        (await game.CastAsync(player, bear)).Should().BeTrue();
        return bear;
    }

    private static async Task ResolveSayingYes(TestGame game, Player player, int offers)
    {
        for (var i = 0; i < offers; i++) game.Script(player).QueueYesNo(true);
        await game.ResolveAsync();
    }

    /// <summary>A permanent with no name of a real card that has the printed grant.</summary>
    internal static Permanent Grantor(TestGame game, Player player) => (Permanent)game.Place(player, Rain);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task CastingItAndSpendingItsTreasureOnASpellCascadesOnce(string name)
    {
        using var game = NewTable(Lions, "Plains", "Swamp", "Forest");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        var rain = game.Place(you, name, ZoneType.Hand);
        var bear = game.Place(you, Bear, ZoneType.Hand);
        game.AddMana(you, "3RR");
        (await game.CastAsync(you, rain)).Should().BeTrue();
        await game.ResolveAsync();
        Treasures(you).Should().HaveCount(2);
        game.Place(you, "Forest");

        // The Treasure is sacrificed to pay for the spell; the fact stays on the mana (CR 106.3, 601.2h).
        game.Script(you).QueueManaFrom(Treasures(you)[0], you.Zones.Battlefield.GetCards().Single(c => c.Name == "Forest"));
        (await game.CastAsync(you, bear)).Should().BeTrue();

        Cascades(game).Should().ContainSingle().Which.Source.Should().BeSameAs(bear);
        await ResolveSayingYes(game, you, 1);
        CastNames(casts).Should().Equal(Rain, Bear, Lions);
        Treasures(you).Should().ContainSingle();
    }

    // CR 601.2i — a spell paid with other mana does not use the turn's first Treasure cast.
    [Fact]
    public async Task SpellsPaidWithOtherManaAreNotCounted_AndOnlyTheFirstTreasureSpellCascades()
    {
        using var game = NewTable(Lions, "Forest", "Plains");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        game.Place(you, Rain);
        var land = game.Place(you, Bear, ZoneType.Hand);
        game.AddMana(you, "1G");
        (await game.CastAsync(you, land)).Should().BeTrue();
        Cascades(game).Should().BeEmpty();
        await game.ResolveAsync();

        await CastBearWithTreasureAsync(game, you);
        Cascades(game).Should().ContainSingle();
        await ResolveSayingYes(game, you, 1);

        await CastBearWithTreasureAsync(game, you);
        Cascades(game).Should().BeEmpty("the turn's first Treasure spell has been cast");
        await game.ResolveAsync();
        CastNames(casts).Should().Equal(Bear, Bear, Lions, Bear);
    }

    // The turn's casts are read from the start of the turn: the spell before the enchantment arrived used it up, and
    // that includes the enchantment itself paid with a Treasure. A second or re-entered Rain does not reset it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATreasureSpellCastBeforeItArrivedIsTheFirst(bool theSpellIsRainItself)
    {
        using var game = NewTable(Lions, "Forest", "Plains");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        if (theSpellIsRainItself)
        {
            var rain = game.Place(you, Rain, ZoneType.Hand);
            await FloatTreasureAsync(game, you, ManaColor.Red);
            game.AddMana(you, "3R");
            (await game.CastAsync(you, rain)).Should().BeTrue();
            Cascades(game).Should().BeEmpty("it is not on the battlefield while it is cast");
            await game.ResolveAsync();
        }
        else
        {
            var lions = game.Place(you, Lions, ZoneType.Hand);
            await FloatTreasureAsync(game, you, ManaColor.White);
            (await game.CastAsync(you, lions)).Should().BeTrue();
            await game.ResolveAsync();
            game.Enter(you, (Card)game.Game.CreateCard(you, Rain));
            await game.ResolveAsync();
        }

        await CastBearWithTreasureAsync(game, you);
        Cascades(game).Should().BeEmpty();
        await game.ResolveAsync();

        game.Leave(you.Zones.Battlefield.GetCards().Single(c => c.Name == Rain), ZoneType.Graveyard);
        game.Place(you, Rain);
        await CastBearWithTreasureAsync(game, you);
        Cascades(game).Should().BeEmpty("a new Rain reads the same turn");
    }

    // CR 701.6a — a countered spell was still cast.
    [Fact]
    public async Task ACounteredFirstSpellStillUsedIt_AndStillCascades()
    {
        using var game = NewTable(Lions, "Forest", "Plains");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        game.Place(you, Rain);
        var bear = await CastBearWithTreasureAsync(game, you);
        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Bob, "UU");
        (await game.CastAsync(game.Bob, counter,
            game.Services.Stack.GetAll().OfType<Spell>().Single(s => ReferenceEquals(s.Card, bear)))).Should().BeTrue();
        await ResolveSayingYes(game, you, 1);

        bear.Zone.Should().Be(ZoneType.Graveyard);
        CastNames(casts).Should().Equal(Bear, "Counterspell", Lions);
        await CastBearWithTreasureAsync(game, you);
        Cascades(game).Should().BeEmpty();
    }

    // CR 734.1 — a cast that is backed out at the payment is no cast.
    [Fact]
    public async Task ACancelledCastUsesNothing()
    {
        using var game = NewTable(Lions, "Forest", "Plains");
        var you = game.Alice;
        game.Place(you, Rain);
        var bear = game.Place(you, Bear, ZoneType.Hand);
        await FloatTreasureAsync(game, you, ManaColor.Green);
        game.AddMana(you, "1G");
        game.Script(you).QueueMana(PaymentAnswer.Cancelled);
        await FluentActions.Awaiting(() => game.CastAsync(you, bear)).Should().ThrowAsync<CastCancelledException>();
        game.Services.TurnState.HasCastWithTreasureMana(you).Should().BeFalse();

        game.Script(you).QueueMana(request =>
        {
            var pool = request.Context.Payer.ManaPool.Units;
            return PaymentAnswer.Of(new PaymentPlan([], [
                new(pool.First(u => u.Treasure), CostSymbol.Of(ManaColor.Green)),
                new(pool.First(u => u.Color == ManaColor.Colorless), CostSymbol.Generic)], []));
        });
        (await game.CastAsync(you, bear)).Should().BeTrue();

        Cascades(game).Should().ContainSingle();
    }

    // CR 106.3, 601.2h — a Treasure's mana spent on a filter's activation is not spent on the spell the filter pays for.
    [Fact]
    public async Task TreasureManaThatFundedASignetIsNotSpentOnTheSpell()
    {
        using var game = NewTable(Lions, "Forest", "Plains");
        var you = game.Alice;
        game.Place(you, Rain);
        var signet = (Permanent)game.Place(you, "Boros Signet");
        await FloatTreasureAsync(game, you, ManaColor.White);
        (await game.ActAsync(you, new PriorityAction.ActivateManaAbility(
            signet, signet.Abilities.OfType<IManaAbility>().Single()))).Should().BeTrue();
        var piker = game.Place(you, "Goblin Piker", ZoneType.Hand);

        (await game.CastAsync(you, piker)).Should().BeTrue();

        Cascades(game).Should().BeEmpty();
        await game.ResolveAsync();
        await CastBearWithTreasureAsync(game, you);
        Cascades(game).Should().ContainSingle("the piker spent no Treasure mana, so this is the first");
    }

    // CR 500, 601.2i — each turn has its own first; another player's turn counts too.
    [Fact]
    public async Task EachTurnAndAnotherPlayersTurnHaveTheirOwnFirst()
    {
        using var game = NewTable([.. Enumerable.Repeat(Lions, 12)]);
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        game.Place(you, Rain);
        await CastBearWithTreasureAsync(game, you);
        await ResolveSayingYes(game, you, 1);

        await game.RunTurnAsync(game.Bob, 2);
        game.SetTurn(game.Bob, turn: 2);
        var bolt = game.Place(you, "Lightning Bolt", ZoneType.Hand);
        await FloatTreasureAsync(game, you, ManaColor.Red);
        (await game.CastAsync(you, bolt, game.Bob)).Should().BeTrue();

        Cascades(game).Should().ContainSingle("a new turn, and it is the opponent's");
        await game.ResolveAsync();
    }

    // CR 601.3b — from exile is still cast, with no zone named.
    [Fact]
    public async Task ASpellCastFromExileCascadesToo()
    {
        using var game = NewTable(Lions, "Forest", "Plains");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        game.Place(you, Rain);
        var bear = game.Place(you, Bear, ZoneType.Exile);
        bear.GrantRuntimeExileCast(you, PermittedCastPrice.ItsManaCost);
        await FloatTreasureAsync(game, you, ManaColor.Green);
        game.AddMana(you, "1");

        (await game.ActAsync(you, new PriorityAction.CastSpell(bear, [],
            AlternativeCost: new ExileCastAlternativeCost("proof", bear.RuntimeExileCastCost!)))).Should().BeTrue();

        Cascades(game).Should().ContainSingle();
        await ResolveSayingYes(game, you, 1);
        CastNames(casts).Should().Equal(Bear, Lions);
    }

    // CR 716.3b, 202.3 — the half cast is what has the mana value: Stomp is 2, so only a card of value 1 is found.
    [Fact]
    public async Task AnAdventureHalfCascadesForItsOwnManaValue()
    {
        using var game = NewTable("Forest", Bear, Lions, "Plains");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        game.Place(you, Rain);
        var giant = game.Place(you, "Bonecrusher Giant", ZoneType.Hand);
        await FloatTreasureAsync(game, you, ManaColor.Red);
        game.AddMana(you, "1");
        game.Script(you).QueueTargets([game.Bob]);
        (await game.ActAsync(you, new PriorityAction.CastSpell(giant, [],
            AlternativeCost: new AdventureAlternativeCost(giant.AdventureSpec!)))).Should().BeTrue();

        Cascades(game).Should().ContainSingle();
        await ResolveSayingYes(game, you, 1);

        CastNames(casts).Should().Equal(["Bonecrusher Giant", Lions], "Grizzly Bears costs as much as Stomp and is passed over");
    }

    // CR 202.3e, 702.85a — the value of X is part of the mana value as cast, and its Treasure mana counts.
    [Fact]
    public async Task TheSpellsManaValueAsCastCountsX()
    {
        using var game = NewTable("Forest", "Nyxborn Courser", Lions, "Plains");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        game.Place(you, Rain);
        var spell = (Card)game.Place(you, "The Meathook Massacre", ZoneType.Hand);
        await FloatTreasureAsync(game, you, ManaColor.Black);
        await ScenarioKit.CastForX(game, you, spell, 2, "2B");

        await ResolveSayingYes(game, you, 1);

        CastNames(casts).Should().Equal("The Meathook Massacre", "Nyxborn Courser");
    }

    // CR 702.85c, 603.3b — two Rains, Wildsear and the spell's own cascade each trigger separately, each answered alone.
    [Fact]
    public async Task EveryInstanceTriggersSeparately()
    {
        using var game = NewTable(Bear, Lions, Bear, Lions, "Forest", "Plains");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        game.Place(you, Rain);
        game.Place(you, Rain);
        game.Place(you, "Wildsear, Scouring Maw");
        var plea = game.Place(you, Plea, ZoneType.Hand);
        await FloatTreasureAsync(game, you, ManaColor.White);
        game.AddMana(you, "1U");

        (await game.CastAsync(you, plea)).Should().BeTrue();

        Cascades(game).Should().HaveCount(4).And.OnlyContain(trigger => ReferenceEquals(trigger.Source, plea));
        foreach (var answer in new[] { true, false, true, false }) game.Script(you).QueueYesNo(answer);
        await game.ResolveAsync();
        CastNames(casts).Should().HaveCount(3);
    }

    // CR 613.1f, 604.1 — read after the costs are paid, from what the source has then.
    [Fact]
    public async Task ARainWithoutItsAbilitiesGivesNothing()
    {
        using var game = NewTable(Lions, "Forest", "Plains");
        var you = game.Alice;
        var rain = (Permanent)game.Place(you, Rain);
        game.Services.Effects.Register(AbilityEffects.LoseAll(rain));

        await CastBearWithTreasureAsync(game, you);

        Cascades(game).Should().BeEmpty();
        game.Services.TurnState.HasCastWithTreasureMana(you).Should().BeTrue("the cast is recorded with no source in play");
    }

    // CR 113.7a, 603.3 — what has triggered does not depend on its source.
    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation)]
    public async Task ASourceThatLeavesAfterTheCastLeavesTheCascade()
    {
        using var game = NewTable(Lions, "Forest", "Plains");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        var rain = game.Place(you, Rain);
        await CastBearWithTreasureAsync(game, you);
        ScenarioKit.Leave(game, rain);

        await ResolveSayingYes(game, you, 1);

        CastNames(casts).Should().Equal(Bear, Lions);
        rain.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 109.5 — "you" is the controller of the source as the spell is cast, and each player's casts are counted
    // on their own, before and after the source changes hands.
    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange)]
    public async Task TheControllerAsTheSpellIsCastGetsIt_AndTheCountIsTheirs()
    {
        using var game = NewTable(3, Lions, "Forest", "Plains");
        var owner = game.Alice;
        var thief = game.Carol;
        var rain = (Permanent)game.Place(owner, Rain);
        await CastBearWithTreasureAsync(game, owner);
        Cascades(game).Should().ContainSingle().Which.Controller.Should().BeSameAs(owner);
        game.Services.Effects.Register(ControlEffects.Gain(rain, thief));
        Cascades(game).Should().ContainSingle().Which.Controller.Should().BeSameAs(owner, "the trigger is its caster's");
        await ResolveSayingYes(game, owner, 1);

        game.SetTurn(thief);
        await CastBearWithTreasureAsync(game, thief);

        Cascades(game).Should().ContainSingle("the thief has cast no Treasure spell this turn").Which.Controller
            .Should().BeSameAs(thief);
    }

    [Fact]
    public async Task ACasterWhoSpentTreasureBeforeGainingItGetsNothing()
    {
        using var game = NewTable(3, Lions, "Forest", "Plains");
        var rain = (Permanent)game.Place(game.Alice, Rain);
        game.SetTurn(game.Carol);
        await CastBearWithTreasureAsync(game, game.Carol);
        await game.ResolveAsync();
        game.Services.Effects.Register(ControlEffects.Gain(rain, game.Carol));

        await CastBearWithTreasureAsync(game, game.Carol);

        Cascades(game).Should().BeEmpty();
    }

    // CR 102.3 — each seat has its own first, and the third seat is untouched.
    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats)]
    public async Task EachSeatReadsItsOwnCasts()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var you = Table.Of(game).You;
        you.Should().BeSameAs(game.Carol);
        game.Place(you, Rain);
        game.Place(game.Alice, Rain);
        await CastBearWithTreasureAsync(game, game.Alice);
        Cascades(game).Should().ContainSingle().Which.Controller.Should().BeSameAs(game.Alice);
        await ResolveSayingYes(game, game.Alice, 1);

        game.SetTurn(you);
        var before = Snapshot.Of(game);
        await CastBearWithTreasureAsync(game, you);
        Cascades(game).Should().ContainSingle().Which.Controller.Should().BeSameAs(you);
        await ResolveSayingYes(game, you, 1);
        var after = Snapshot.Of(game);
        ScenarioKit.Unchanged(before, after, [.. new[] { game.Alice, game.Bob }.Select(p => game.Players.ToList().IndexOf(p))]);
    }

    // CR 707.10 — a copy is not cast: it is given nothing and uses nothing.
    [Fact]
    public async Task ACopyOfTheSpellIsNotGivenCascade()
    {
        using var game = NewTable(Lions, Bear, "Forest", "Plains");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        game.Place(you, Rain);
        await CastBearWithTreasureAsync(game, you);
        var cast = game.Services.Stack.Top!;
        game.PushSpell(you, new Instant("Fixture Twin", "{U}") { Owner = you, Controller = you },
            new Effect("copy that spell", async resolution =>
                await Majik.Core.Services.SpellCopier.PushCopyAsync(resolution, game.Services.Stack, cast)));

        Cascades(game).Should().ContainSingle();
        await ResolveSayingYes(game, you, 1);

        CastNames(casts).Should().Equal(Bear, Lions);
    }

    // CR 707.2 — a token copy has the ability and gives it to its own controller.
    [Fact]
    [ProvesFamily(Family, Scenario.Copy)]
    public async Task ATokenCopyOfRainGivesItToItsOwnController()
    {
        using var game = NewTable(3, Lions, "Forest", "Plains");
        var original = (Permanent)game.Place(game.Alice, Rain);
        var copy = TokenFactory.CreateCopies(original, game.Carol, zones: game.Services.Zones).Single();
        await game.ResolveAsync();
        game.Leave(original, ZoneType.Graveyard);
        game.SetTurn(game.Carol);
        await CastBearWithTreasureAsync(game, game.Carol);
        Cascades(game).Should().ContainSingle().Which.Controller.Should().BeSameAs(game.Carol);
        await ResolveSayingYes(game, game.Carol, 1);

        copy.Zone.Should().Be(ZoneType.Battlefield);
        game.SetTurn(game.Alice);
        await CastBearWithTreasureAsync(game, game.Alice);
        Cascades(game).Should().BeEmpty("the original has left and the copy is Carol's");
    }

    // A tax on the free cast that a cascade makes is paid with mana (CR 601.2f-h): the first Treasure spell of the turn
    // may be that one. Rain's cascade then triggers on it, and the spell it finds is never the first.
    [Fact]
    public async Task ATaxedFreeCastPaidWithTreasureManaIsTheFirst_AndTheNextIsNot()
    {
        using var game = NewTable(Bear, Lions, "Forest", "Plains");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        game.Place(you, Rain);
        game.Place(game.Bob, "Sphere of Resistance");
        var plea = game.Place(you, Plea, ZoneType.Hand);
        game.AddMana(you, "2WU");
        (await game.CastAsync(you, plea)).Should().BeTrue();
        Cascades(game).Should().ContainSingle("the Plea was paid with no Treasure");
        await FloatTreasureAsync(game, you, ManaColor.Green);
        await FloatTreasureAsync(game, you, ManaColor.Green);

        await ResolveSayingYes(game, you, 2);

        CastNames(casts).Should().Equal(Plea, Bear, Lions);
    }

    // The card in a Commander deck, strictly built, at both table sizes: a commander cast from the command zone with
    // Treasure mana cascades.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StrictDeckConstructionLetsTheCommanderCascadeAtBothTableSizes(int seats)
    {
        const string wildsear = "Wildsear, Scouring Maw";
        DeckListEntry[] deckList = [new(wildsear, 1, IsCommander: true), new(Rain, 1), new(Bear, 1), new("Forest", 97)];
        DeckCheck.Problems(deckList, [], GameFormat.Commander, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var deck = new TestSeat(
            Deck: [.. deckList.Where(entry => !entry.IsCommander).SelectMany(entry => Enumerable.Repeat(entry.Name, entry.Count))],
            Commanders: [.. deckList.Where(entry => entry.IsCommander).Select(entry => entry.Name)]);
        using var game = new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        var rain = you.Zones.Library.GetCards().Single(card => card.Name == Rain);
        game.Services.Zones.MoveCard(rain, ZoneType.Library, ZoneType.Hand);
        game.AddMana(you, "3RR");
        (await game.CastAsync(you, rain)).Should().BeTrue();
        await game.ResolveAsync();
        var commander = game.CommandersOf(you).Should().ContainSingle().Which;

        await TapAsync(game, you, Treasures(you)[0], ManaColor.Red);
        game.AddMana(you, "3G");
        (await game.CastAsync(you, commander)).Should().BeTrue();

        Cascades(game).Should().ContainSingle();
        await ResolveSayingYes(game, you, 1);
        CastNames(casts).Should().HaveCount(3, "Rain, the commander and the cascade's find");
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Baseline)]
    public async Task OnlyTheExactFirstTreasureCascadeGrantSurvivesTheMutations()
    {
        var proof = ProofRunner.For(new FirstTreasureSpellCascadeProof());
        var reading = proof.Cases.Should().ContainSingle().Which;
        await proof.Baseline(reading);
        (await proof.KillsLineRemoval(reading)).Should().BeTrue();
        foreach (var mutant in proof.Mutations(reading))
            (await proof.Kills(reading, mutant)).Should().BeTrue("the printed grant fixes each term, including {0}", mutant);
    }

    [Theory]
    [InlineData("The first spell you cast each turn has cascade.")]
    [InlineData("Spells you cast that mana from a Treasure was spent to cast have cascade.")]
    [InlineData("The first spell you cast each turn that mana from a Treasure was spent to cast has storm.")]
    [InlineData("The first spell you cast from your hand each turn that mana from a Treasure was spent to cast has cascade.")]
    [InlineData("The first spell you cast each turn that mana from a Treasure was spent to cast has cascade, and haste.")]
    [InlineData("The first spell you cast each turn that mana from a creature was spent to cast has cascade.")]
    [InlineData("The first creature spell you cast each turn that mana from a Treasure was spent to cast has cascade.")]
    [InlineData("The first spell you cast each turn that snow mana was spent to cast has cascade.")]
    public void NearbyGrantsKeepTheirOwnUnprovedWording(string line)
    {
        var row = new CardEntity { Name = "Fixture", TypeLine = "Creature", OracleText = line };
        Reader.Read(row, line).Should().BeNull();
        DefinitionGenerator.Generate(row).Card.Should().BeNull();
    }

    [Theory]
    [InlineData("Instant")]
    [InlineData("Sorcery")]
    public void ASpellCardDoesNotHaveTheStaticAbility(string type)
    {
        var row = new CardEntity { Name = "Fixture", TypeLine = type, OracleText = Line };
        Reader.Read(row, Line).Should().BeNull();
    }

    [Fact]
    public void TheReaderAndWriterAgree()
    {
        var row = EmbeddedCardRepository.Shared.GetByName(Rain)!;
        var line = PrintedLines.Of(row).Single(l => Reader.Read(row, l) is not null);
        var reading = Reader.Read(row, line)!;
        Reader.TryRender(reading).Should().Be(Line);
        Reader.Uncite(Reader.Cite(reading), row, line).Should().Be(reading);
        var definition = Reader.Define(reading)!.Value.Should().ContainSingle().Which;
        ((IAbilitySourceWriter)Reader).TryWriteAbility(definition, row.Name).Should().NotBeNull();
    }
}

public sealed class FirstTreasureSpellCascadeProof : WholeLineProof<FirstTreasureSpellCascadeFamily>
{
    protected override CardEntity Host(LineReading node) => EmbeddedCardRepository.Shared.GetByName(RainOfRichesInAGameTests.Rain)!;

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Facts["spell"] = scene.Game.Place(scene.You, RainOfRichesInAGameTests.Bear, ZoneType.Hand);
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var source = (Permanent)scene.Game.Place(scene.You, RainOfRichesInAGameTests.Rain);
        if (omitLine) source.RemoveAbility(source.Abilities.OfType<StaticSpellKeywordGrantDef.Grant>().Single());
        var spell = (ICard)scene.Facts["spell"]!;
        await RainOfRichesInAGameTests.FloatTreasureAsync(scene.Game, scene.You, ManaColor.Green);
        scene.Game.AddMana(scene.You, "1");
        scene.Facts["cast"] = await scene.Game.CastAsync(scene.You, spell);
        scene.Facts["cascades"] = RainOfRichesInAGameTests.Cascades(scene.Game).Count;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        scene.Facts["cast"].Should().Be(true);
        scene.Facts["cascades"].Should().Be(1);
        ((ICard)scene.Facts["spell"]!).Zone.Should().Be(ZoneType.Stack);
        scene.You.ManaPool.IsEmpty.Should().BeTrue();
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "every-treasure-mana-cascade" };
        yield return node with { Parameters = "first-spell-cascade" };
        yield return node with { Parameters = "treasure-mana-cascade-from-hand" };
        yield return node with { Parameters = "snow-mana-cascade" };
        yield return node with { Parameters = "treasure-mana-storm" };
    }
}
