using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Rules;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "Enchantment spells you cast from your hand have cascade." (CR 604.1, 601.2i, 702.85a, 702.85c) played in real games
/// through the cast pipeline: Wildsear, Scouring Maw gives each such spell one instance of cascade as it becomes cast,
/// after its costs are paid. The grant is read once, at that moment, from the abilities the sources have then; the trigger
/// it makes is the spell's own, so it outlives the source, the spell and the game it was made in.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(CastFromHandKeywordGrantFamily.FamilyName)]
public sealed partial class WildsearInAGameTests
{
    internal const string Family = "line." + CastFromHandKeywordGrantFamily.FamilyName;
    private static readonly CastFromHandKeywordGrantFamily Reader = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Cards() => Reader.Cards();

    internal const string Wildsear = "Wildsear, Scouring Maw";
    internal const string Courser = "Nyxborn Courser";         // enchantment creature, {1}{W}{W}
    internal const string Anthem = "Anthem of Champions";      // enchantment, {G}{W}
    internal const string Pacifism = "Pacifism";               // Aura, {1}{W}
    internal const string Massacre = "The Meathook Massacre";  // enchantment, {X}{B}{B}
    internal const string Plea = "Ardent Plea";                // enchantment with its own cascade, {1}{W}{U}
    internal const string Bear = "Grizzly Bears";              // creature, {1}{G}
    internal const string Lions = "Savannah Lions";            // creature, {W}

    // The first seat's library is the cards given, top first; the others hold Islands.
    internal static TestGame NewTable(int seats, params string[] library)
    {
        var islands = new TestSeat(Deck: [.. Enumerable.Repeat("Island", 10)]);
        return new TestGame(new TestSeat(Deck: library), islands, seats > 2 ? islands : null);
    }

    internal static TestGame NewTable(params string[] library) => NewTable(2, library);

    internal static string[] Names(IEnumerable<ICard> cards) => [.. cards.Select(card => card.Name)];

    internal static string[] LibraryOf(Player player) => Names(player.Zones.Library.GetCards());

    internal static string[] BattlefieldOf(Player player) => Names(player.Zones.Battlefield.GetCards());

    /// <summary>The cascade triggers that have triggered and not resolved: waiting for the stack, or on it.</summary>
    internal static IReadOnlyList<TriggeredAbility> Cascades(TestGame game) =>
        [.. game.Services.Triggers.WaitingOrDelayed.Concat(game.Services.Stack.GetAll().OfType<ITriggeredAbility>())
            .OfType<TriggeredAbility>().Where(trigger => trigger.KeywordName == "Cascade")];

    internal static string[] CastNames(IEnumerable<SpellCastEvent> casts) => [.. casts.Select(cast => cast.Spell.Card.Name)];

    /// <summary>A permanent with no name of a real card that has the printed grant, so that two of them stand together
    /// under the legend rule.</summary>
    internal static Permanent Grantor(TestGame game, Player player, string name = "Fixture Grantor")
    {
        var definition = CardDefinition.Creature(name, "{2}", 1, 1)
            .WithAbility(new StaticSpellKeywordGrantDef(new CostSpellFilter.Type(CardType.Enchantment), SpellOrigin.Hand,
                GrantedSpellKeyword.Cascade)).Build();
        return (Permanent)game.Place(player, DefinitionBuild.Build(definition, player));
    }

    /// <summary>The cast, then every trigger and spell resolved, with "yes" to each cascade offer.</summary>
    internal static async Task ResolveSayingYes(TestGame game, Player player, int offers)
    {
        for (var i = 0; i < offers; i++) game.Script(player).QueueYesNo(true);
        await game.ResolveAsync();
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task AnEnchantmentSpellCastFromHandCascadesOnceAndTheHitIsCastFree(string name)
    {
        using var game = NewTable("Forest", Bear, "Plains", "Swamp");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        game.Place(you, name);
        var spell = game.Place(you, Courser, ZoneType.Hand);
        game.AddMana(you, "1WW");

        (await game.CastAsync(you, spell)).Should().BeTrue();

        Cascades(game).Should().ContainSingle("one instance of cascade has triggered").Which.Source.Should().BeSameAs(spell);
        await ResolveSayingYes(game, you, 1);

        CastNames(casts).Should().Equal([Courser, Bear], "the nonland card with lesser mana value is cast without paying its cost");
        BattlefieldOf(you).Should().Contain([Wildsear, Courser, Bear]);
        LibraryOf(you).Should().Equal("Plains", "Swamp", "Forest");
        you.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(Courser, "1WW", false, 1)]    // an enchantment creature spell is an enchantment spell (CR 205.2b)
    [InlineData(Anthem, "GW", false, 1)]
    [InlineData(Pacifism, "1W", true, 1)]     // an Aura spell too
    [InlineData(Bear, "1G", false, 0)]
    [InlineData("Lightning Bolt", "R", true, 0)]
    public async Task OnlyAnEnchantmentSpellIsGivenCascade(string name, string mana, bool targeted, int cascades)
    {
        using var game = NewTable("Forest", Lions, "Plains");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        game.Place(you, Wildsear);
        var enemy = game.Place(game.Bob, Bear);
        var spell = game.Place(you, name, ZoneType.Hand);
        game.AddMana(you, mana);

        object[] targets = targeted ? [name == Pacifism ? enemy : game.Bob] : [];
        (await game.CastAsync(you, spell, targets)).Should().BeTrue();

        Cascades(game).Should().HaveCount(cascades);
        await ResolveSayingYes(game, you, cascades);
        CastNames(casts).Should().HaveCount(1 + cascades);
        LibraryOf(you).Length.Should().Be(cascades == 0 ? 3 : 2);
    }

    // CR 202.3e, 702.85a — the value chosen for X is part of the spell's mana value as it is cast: with X = 2 the value is 4
    // and a three-mana card is a hit; with X = 0 it is 2 and the card is passed over.
    [Theory]
    [InlineData(0, Lions)]
    [InlineData(2, Courser)]
    public async Task TheSpellsManaValueAsCastCountsX(int x, string hit)
    {
        using var game = NewTable("Forest", Courser, Lions, "Plains");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        game.Place(you, Wildsear);
        var spell = (Card)game.Place(you, Massacre, ZoneType.Hand);

        await ScenarioKit.CastForX(game, you, spell, x, x == 0 ? "BB" : "2BB");
        await ResolveSayingYes(game, you, 1);

        CastNames(casts).Should().Equal(Massacre, hit);
    }

    [Fact]
    public async Task ACastFromExileIsNotFromYourHand()
    {
        using var game = NewTable("Forest", Lions, "Plains");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        game.Place(you, Wildsear);
        var spell = game.Place(you, Courser, ZoneType.Exile);
        spell.GrantRuntimeExileCast(you, PermittedCastPrice.ItsManaCost);
        game.AddMana(you, "1WW");

        (await game.ActAsync(you, new PriorityAction.CastSpell(spell, [],
            AlternativeCost: new ExileCastAlternativeCost("Wildsear proof", spell.RuntimeExileCastCost!)))).Should().BeTrue();

        Cascades(game).Should().BeEmpty();
        await game.ResolveAsync();
        CastNames(casts).Should().Equal(Courser);
        LibraryOf(you).Should().Equal("Forest", Lions, "Plains");
    }

    // CR 702.85a — the free cast of a cascade is a cast from exile: it has no cascade of its own, and what follows it in
    // the library stays where it is.
    [Fact]
    public async Task AHitCastFromExileIsGivenNoCascadeOfItsOwn()
    {
        using var game = NewTable("Forest", Anthem, Lions, "Plains");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        game.Place(you, Wildsear);
        var spell = game.Place(you, Courser, ZoneType.Hand);
        game.AddMana(you, "1WW");

        (await game.CastAsync(you, spell)).Should().BeTrue();
        await ResolveSayingYes(game, you, 1);

        CastNames(casts).Should().Equal(Courser, Anthem);
        BattlefieldOf(you).Should().Contain([Courser, Anthem]);
        LibraryOf(you).Should().Equal(Lions, "Plains", "Forest");
    }

    [Fact]
    public async Task ADeclinedHitIsPutOnTheBottomAndNothingIsCast()
    {
        using var game = NewTable("Forest", Anthem, Lions, "Plains");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        game.Place(you, Wildsear);
        var spell = game.Place(you, Courser, ZoneType.Hand);
        game.AddMana(you, "1WW");

        (await game.CastAsync(you, spell)).Should().BeTrue();
        game.Script(you).QueueYesNo(false);
        await game.ResolveAsync();

        CastNames(casts).Should().Equal(Courser);
        Cascades(game).Should().BeEmpty();
        LibraryOf(you).Take(2).Should().Equal(Lions, "Plains");
        LibraryOf(you).Skip(2).Should().BeEquivalentTo(["Forest", Anthem], "the exiled cards are put on the bottom, the hit with them");
    }

    // CR 702.85c — each instance of cascade triggers separately: the printed one and one for each source that gives it.
    [Fact]
    public async Task EachGivenInstanceAndThePrintedOneTriggerSeparately()
    {
        using var game = NewTable("Forest", Bear, Lions, Bear, "Plains");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        game.Place(you, Wildsear);
        Grantor(game, you);
        var spell = game.Place(you, Plea, ZoneType.Hand);
        game.AddMana(you, "1WU");

        (await game.CastAsync(you, spell)).Should().BeTrue();

        Cascades(game).Should().HaveCount(3, "the card's own cascade and one for each of the two sources");
        await ResolveSayingYes(game, you, 3);

        CastNames(casts).Should().Equal([Plea, Bear, Lions, Bear], "each of the three cascades found and cast one card");
        LibraryOf(you).Should().BeEquivalentTo(["Plains", "Forest"]);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    // CR 603.3b — the controller puts the triggers of one cast on the stack in the order they choose, the given ones with the
    // spell's own; the engine neither orders nor skips them.
    [Fact]
    public async Task TheGivenTriggersAreOrderedWithTheOnesTheSpellHas()
    {
        using var game = NewTable("Forest", Bear, Lions, Bear, "Plains");
        var you = game.Alice;
        game.Place(you, Wildsear);
        Grantor(game, you);
        var spell = game.Place(you, Plea, ZoneType.Hand);
        game.AddMana(you, "1WU");
        var pushed = game.Record<StackObjectAddedEvent>();

        (await game.CastAsync(you, spell)).Should().BeTrue();
        var triggered = game.Services.Triggers.WaitingOrDelayed.ToList();
        triggered.Should().HaveCount(3).And.OnlyContain(trigger => ReferenceEquals(trigger.Source, spell));
        var chosen = Enumerable.Reverse(triggered).ToList();
        game.Script(you).QueueTriggerOrder(chosen);
        await ResolveSayingYes(game, you, 3);

        pushed.Select(added => added.StackObject).OfType<TriggeredAbility>().Select(trigger => (ITriggeredAbility)trigger)
            .Should().Equal(chosen, "the stack holds them in the order their controller chose");
    }

    // CR 613.1f, 604.1 — a source that has lost its abilities gives nothing, and one that has them again gives it again.
    [Fact]
    public async Task ASourceWithoutItsAbilitiesGivesNothing()
    {
        using var game = NewTable("Forest", Lions, "Plains");
        var you = game.Alice;
        var wildsear = (Permanent)game.Place(you, Wildsear);
        var first = game.Place(you, Anthem, ZoneType.Hand);
        var second = game.Place(you, Anthem, ZoneType.Hand);
        var loss = AbilityEffects.LoseAll(wildsear);
        game.Services.Effects.Register(loss);
        game.AddMana(you, "GW");

        (await game.CastAsync(you, first)).Should().BeTrue();
        Cascades(game).Should().BeEmpty();
        await game.ResolveAsync();

        game.Services.Effects.Unregister(loss);
        game.AddMana(you, "GW");
        (await game.CastAsync(you, second)).Should().BeTrue();
        Cascades(game).Should().ContainSingle();
    }

    [Fact]
    public async Task AFaceDownSourceGivesNothing()
    {
        using var game = NewTable("Forest", Lions, "Plains");
        var you = game.Alice;
        var wildsear = (Permanent)game.Place(you, Wildsear);
        var spell = game.Place(you, Anthem, ZoneType.Hand);
        wildsear.MarkFaceDown();
        game.AddMana(you, "GW");

        (await game.CastAsync(you, spell)).Should().BeTrue();

        Cascades(game).Should().BeEmpty("a face-down permanent has no abilities (CR 708.2)");
    }

    // CR 113.7a, 603.3 — what has triggered does not depend on its source: Wildsear gone after the cast leaves the cascade.
    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation)]
    public async Task ASourceThatLeavesAfterTheCastLeavesTheCascade()
    {
        using var game = NewTable("Forest", Lions, "Plains");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        var wildsear = game.Place(you, Wildsear);
        var spell = game.Place(you, Courser, ZoneType.Hand);
        game.AddMana(you, "1WW");

        (await game.CastAsync(you, spell)).Should().BeTrue();
        ScenarioKit.Leave(game, wildsear);
        Cascades(game).Should().ContainSingle();
        await ResolveSayingYes(game, you, 1);

        CastNames(casts).Should().Equal([Courser, Lions]);
        wildsear.Zone.Should().Be(ZoneType.Graveyard);
    }

    // CR 601.2i — the grant is read once the costs are paid: a source sacrificed to pay for the spell gives it nothing.
    [Fact]
    public async Task ASourceSacrificedToPayForTheSpellGivesNothing()
    {
        using var game = NewTable("Forest", Lions, "Plains");
        var you = game.Alice;
        var wildsear = game.Place(you, Wildsear);
        var altar = game.Place(you, "Phyrexian Altar");
        var plains = game.Place(you, "Plains");
        var second = game.Place(you, "Plains");
        var spell = game.Place(you, Courser, ZoneType.Hand);
        game.Script(you).QueueManaFrom(altar, plains, second);
        game.Script(you).QueueChoice(candidates => [candidates.Single(card => ReferenceEquals(card, wildsear))]);

        (await game.CastAsync(you, spell)).Should().BeTrue();

        wildsear.Zone.Should().Be(ZoneType.Graveyard, "it was sacrificed to the altar while the spell was paid for");
        Cascades(game).Should().BeEmpty();
    }

    // CR 608.2h, 701.6a — a spell countered before its cascade resolves has still been cast with its mana value.
    [Fact]
    public async Task ACounteredSpellStillCascadesWithItsManaValue()
    {
        using var game = NewTable("Forest", Courser, Lions, "Plains");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        game.Place(you, Wildsear);
        var spell = game.Place(you, Massacre, ZoneType.Hand);
        await ScenarioKit.CastForX(game, you, (Card)spell, 2, "2BB");
        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Bob, "UU");
        (await game.CastAsync(game.Bob, counter, game.Services.Stack.GetAll().OfType<Spell>().Single(s => ReferenceEquals(s.Card, spell))))
            .Should().BeTrue();

        await ResolveSayingYes(game, you, 1);

        spell.Zone.Should().Be(ZoneType.Graveyard, "the spell was countered");
        CastNames(casts).Should().Equal([Massacre, "Counterspell", Courser], "the cascade found the card its X = 2 spell allows");
    }

    // CR 109.5 — "you" is the controller of the source now: a stolen Wildsear gives its thief's spells cascade, not its owner's.
    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange)]
    public async Task OnlyTheControllerOfTheSourceCastsWithCascade()
    {
        using var game = NewTable(3, "Forest", Lions, "Plains");
        var owner = game.Alice;
        var thief = game.Carol;
        var casts = game.Record<SpellCastEvent>();
        var wildsear = (Permanent)game.Place(owner, Wildsear);
        game.Services.Effects.Register(ControlEffects.Gain(wildsear, thief));
        var ours = game.Place(owner, Courser, ZoneType.Hand);
        var theirs = game.Place(thief, Courser, ZoneType.Hand);
        var bobs = game.Place(game.Bob, Courser, ZoneType.Hand);
        foreach (var player in new[] { owner, thief, game.Bob }) game.AddMana(player, "1WW");

        (await game.CastAsync(owner, ours)).Should().BeTrue();
        Cascades(game).Should().BeEmpty("the owner no longer controls it");
        await game.ResolveAsync();
        game.SetTurn(game.Bob);
        (await game.CastAsync(game.Bob, bobs)).Should().BeTrue();
        Cascades(game).Should().BeEmpty("an opponent of the controller is not given it");
        await game.ResolveAsync();
        game.SetTurn(thief);
        (await game.CastAsync(thief, theirs)).Should().BeTrue();

        Cascades(game).Should().ContainSingle().Which.Controller.Should().BeSameAs(thief);
        game.Script(thief).QueueYesNo(true);
        await game.ResolveAsync();
        thief.Zones.Library.Count.Should().Be(10, "the controller of the source was the one who cascaded, from their own library");
        owner.Zones.Library.Count.Should().Be(3);
    }

    // CR 707.10 — a copy of an enchantment spell is not cast and is given nothing.
    [Fact]
    public async Task ACopyOfAnEnchantmentSpellIsNotGivenCascade()
    {
        using var game = NewTable("Forest", Lions, Bear, "Plains");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        game.Place(you, Wildsear);
        var spell = game.Place(you, Anthem, ZoneType.Hand);
        game.AddMana(you, "GW");
        (await game.CastAsync(you, spell)).Should().BeTrue();
        var cast = game.Services.Stack.Top!;
        game.PushSpell(you, new Instant("Fixture Twin", "{U}") { Owner = you, Controller = you },
            new Effect("copy that spell", async resolution =>
                await Majik.Core.Services.SpellCopier.PushCopyAsync(resolution, game.Services.Stack, cast)));

        Cascades(game).Should().ContainSingle("the cast spell triggered once");
        await ResolveSayingYes(game, you, 1);

        CastNames(casts).Should().Equal([Anthem, Lions], "the copy was not cast, so it cascaded into nothing");
        LibraryOf(you).Should().Equal([Bear, "Plains", "Forest"]);
    }

    // CR 707.2 — a token that is a copy of Wildsear has the printed ability, and gives it for its own controller.
    [Fact]
    [ProvesFamily(Family, Scenario.Copy)]
    public async Task ATokenCopyOfTheSourceGivesItToItsOwnController()
    {
        using var game = NewTable(3, "Forest", Lions, "Plains");
        var original = (Permanent)game.Place(game.Alice, Wildsear);
        var copy = TokenFactory.CreateCopies(original, game.Carol, zones: game.Services.Zones).Single();
        var theirs = game.Place(game.Carol, Courser, ZoneType.Hand);
        var ours = game.Place(game.Alice, Courser, ZoneType.Hand);
        game.AddMana(game.Carol, "1WW");
        game.AddMana(game.Alice, "1WW");

        game.SetTurn(game.Carol);
        (await game.CastAsync(game.Carol, theirs)).Should().BeTrue();
        Cascades(game).Should().ContainSingle().Which.Controller.Should().BeSameAs(game.Carol);
        await ResolveSayingYes(game, game.Carol, 1);

        game.Leave(original, ZoneType.Graveyard);
        game.Leave(copy, ZoneType.Exile);
        game.SetTurn(game.Alice);
        (await game.CastAsync(game.Alice, ours)).Should().BeTrue();
        Cascades(game).Should().BeEmpty("both the original and its copy have left");
    }

    // CR 109.5, 102.3 — a seat that is neither first nor active controls it; the third seat's cards are not touched.
    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats)]
    public async Task OnlyTheSeatThatControlsTheSourceCascadesAndTheThirdIsUntouched()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var you = Table.Of(game).You;
        you.Should().BeSameAs(game.Carol);
        var others = new[] { game.Alice, game.Bob };
        game.Place(you, Wildsear);
        var theirs = game.Place(you, Courser, ZoneType.Hand);
        var activeOpponents = game.Place(game.Alice, Courser, ZoneType.Hand);
        game.AddMana(you, "1WW");
        game.AddMana(game.Alice, "1WW");

        (await game.CastAsync(game.Alice, activeOpponents)).Should().BeTrue();
        Cascades(game).Should().BeEmpty("the active player's enchantment spell is not given it by another's permanent");
        await game.ResolveAsync();

        game.SetTurn(you);
        var before = Snapshot.Of(game);
        var casts = game.Record<SpellCastEvent>();
        (await game.CastAsync(you, theirs)).Should().BeTrue();
        Cascades(game).Should().ContainSingle().Which.Controller.Should().BeSameAs(you);
        await ResolveSayingYes(game, you, 1);

        CastNames(casts).Should().Equal([Courser, "Grizzly Bears"]);
        var after = Snapshot.Of(game);
        after[2].Library.Should().Be(before[2].Library - 1, "the cascade took the hit from its controller's library and put the five misses on the bottom");
        ScenarioKit.Unchanged(before, after, [.. others.Select(player => game.Players.ToList().IndexOf(player))]);
    }

    // The card as a commander at both table sizes, built as a player's deck is checked and played.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StrictDeckConstructionLetsTheCascadeResolveAtBothTableSizes(int seats)
    {
        const string enchantment = "Elemental Bond";
        DeckListEntry[] deckList = [new(Wildsear, 1, IsCommander: true), new(Bear, 1), new(enchantment, 1), new("Forest", 97)];
        DeckCheck.Problems(deckList, [], GameFormat.Commander, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var deck = new TestSeat(
            Deck: [.. deckList.Where(entry => !entry.IsCommander).SelectMany(entry => Enumerable.Repeat(entry.Name, entry.Count))],
            Commanders: [.. deckList.Where(entry => entry.IsCommander).Select(entry => entry.Name)]);
        using var game = new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        var commander = game.CommandersOf(you).Should().ContainSingle().Which;
        game.AddMana(you, "3RG");

        (await game.CastAsync(you, commander)).Should().BeTrue();
        await game.ResolveAsync();
        commander.Zone.Should().Be(ZoneType.Battlefield);

        var spell = you.Zones.Library.GetCards().Single(card => card.Name == enchantment);
        game.Services.Zones.MoveCard(spell, ZoneType.Library, ZoneType.Hand);
        game.AddMana(you, "2G");

        (await game.CastAsync(you, spell)).Should().BeTrue();
        Cascades(game).Should().ContainSingle();
        await ResolveSayingYes(game, you, 1);

        CastNames(casts).Should().Equal([Wildsear, enchantment, Bear]);
        BattlefieldOf(you).Should().Contain([Wildsear, enchantment, Bear]);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Baseline)]
    public async Task OnlyTheExactEnchantmentCascadeGrantSurvivesTheMutations()
    {
        var proof = ProofRunner.For(new CastFromHandKeywordGrantProof());
        var reading = proof.Cases.Should().ContainSingle().Which;
        await proof.Baseline(reading);
        (await proof.KillsLineRemoval(reading)).Should().BeTrue();
        foreach (var mutant in proof.Mutations(reading))
            (await proof.Kills(reading, mutant)).Should().BeTrue("the printed grant fixes each term, including {0}", mutant);
    }

    [Theory]
    [InlineData("Enchantment spells you cast have cascade.")]
    [InlineData("Enchantment spells you cast from your hand have cascade, if you control a creature.")]
    [InlineData("Creature spells you cast from your hand have cascade.")]
    [InlineData("Instant and sorcery spells you cast from your hand have cascade.")]
    [InlineData("Enchantment spells you cast from your graveyard have cascade.")]
    [InlineData("Enchantment spells your opponents cast from their hands have cascade.")]
    [InlineData("Enchantment spells you cast from your hand have cascade and haste.")]
    [InlineData("Enchantment spells you cast from your hand have storm.")]
    [InlineData("Each enchantment spell you cast from your hand has cascade.")]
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
        var line = "Enchantment spells you cast from your hand have cascade.";
        var row = new CardEntity { Name = "Fixture", TypeLine = type, OracleText = line };
        Reader.Read(row, line).Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheReaderAndWriterUseTheOneOwnedOccurrence(bool ownFirst)
    {
        const string text = "Enchantment spells you cast from your hand have cascade.";
        var quoted = $"Equipped creature has “Flying\n{text}”";
        var row = new CardEntity
        {
            Name = "Fixture",
            TypeLine = "Creature",
            OracleText = ownFirst ? $"{text}\n{quoted}" : $"{quoted}\n{text}",
        };
        Reader.Read(row, text).Should().BeNull();
        var owned = PrintedLines.Of(row).Where(line => Reader.Read(row, line) is not null).Should().ContainSingle().Which;
        owned.Number.Should().Be(ownFirst ? 1 : 3);
        var reading = Reader.Read(row, owned)!;
        Reader.TryRender(reading).Should().Be(text);
        Reader.Uncite(Reader.Cite(reading), row).Should().BeNull();
        Reader.Uncite(Reader.Cite(reading), row, owned).Should().Be(reading);
        var definition = Reader.Define(reading)!.Value.Should().ContainSingle().Which;
        ((IAbilitySourceWriter)Reader).TryWriteAbility(definition, row.Name).Should().NotBeNull();
    }
}

public sealed class CastFromHandKeywordGrantProof : WholeLineProof<CastFromHandKeywordGrantFamily>
{
    protected override CardEntity Host(LineReading node) => EmbeddedCardRepository.Shared.GetByName(WildsearInAGameTests.Wildsear)!;

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Facts["spell"] = scene.Game.Place(scene.You, WildsearInAGameTests.Courser, ZoneType.Hand);
        scene.Game.AddMana(scene.You, "1WW");
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var source = (Permanent)scene.Game.Place(scene.You, WildsearInAGameTests.Wildsear);
        if (omitLine) source.RemoveAbility(source.Abilities.OfType<StaticSpellKeywordGrantDef.Grant>().Single());
        var spell = (ICard)scene.Facts["spell"]!;
        scene.Facts["cast"] = await scene.Game.CastAsync(scene.You, spell);
        scene.Facts["cascades"] = WildsearInAGameTests.Cascades(scene.Game).Count;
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
        yield return node with { Parameters = "creature-cascade" };
        yield return node with { Parameters = "enchantment-cascade-from-anywhere" };
        yield return node with { Parameters = "instant-sorcery-cascade" };
        yield return node with { Parameters = "enchantment-cascade-opponents" };
        yield return node with { Parameters = "enchantment-storm" };
    }
}
