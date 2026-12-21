using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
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
/// "Enchantment spells you cast from your hand have cascade." (CR 604.1, 601.2i, 702.85a, 702.85b) played in real games
/// through the cast pipeline: Wildsear, Scouring Maw gives each such spell one instance of cascade as it becomes cast,
/// after its costs are paid. The grant is read once, at that moment, from the abilities the sources have then; the trigger
/// it makes is the spell's own, so it outlives the source, the spell and the game it was made in.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class WildsearInAGameTests
{
    internal const string Wildsear = "Wildsear, Scouring Maw";
    internal const string Courser = "Nyxborn Courser";         // enchantment creature, {1}{W}{W}
    internal const string Anthem = "Anthem of Champions";      // enchantment, {G}{W}
    internal const string Pacifism = "Pacifism";               // Aura, {1}{W}
    internal const string Massacre = "The Meathook Massacre";  // enchantment, {X}{B}{B}
    internal const string Plea = "Ardent Plea";                // enchantment with its own cascade, {1}{W}{U}
    internal const string Bear = "Grizzly Bears";              // creature, {1}{G}
    internal const string Lions = "Savannah Lions";            // creature, {W}

    // The first seat's library is the cards given, top first; the others hold Islands.
    internal static TestGame Table(int seats, params string[] library)
    {
        var islands = new TestSeat(Deck: [.. Enumerable.Repeat("Island", 10)]);
        return new TestGame(new TestSeat(Deck: library), islands, seats > 2 ? islands : null);
    }

    internal static TestGame Table(params string[] library) => Table(2, library);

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

    [Fact]
    public async Task AnEnchantmentSpellCastFromHandCascadesOnceAndTheHitIsCastFree()
    {
        using var game = Table("Forest", Bear, "Plains", "Swamp");
        var you = game.Alice;
        var casts = game.Record<SpellCastEvent>();
        game.Place(you, Wildsear);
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
    [InlineData(Courser, "1WW", false, 1)]    // an enchantment creature spell is an enchantment spell (CR 205.4)
    [InlineData(Anthem, "GW", false, 1)]
    [InlineData(Pacifism, "1W", true, 1)]     // an Aura spell too
    [InlineData(Bear, "1G", false, 0)]
    [InlineData("Lightning Bolt", "R", true, 0)]
    public async Task OnlyAnEnchantmentSpellIsGivenCascade(string name, string mana, bool targeted, int cascades)
    {
        using var game = Table("Forest", Lions, "Plains");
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
        using var game = Table("Forest", Courser, Lions, "Plains");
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
        using var game = Table("Forest", Lions, "Plains");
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
        using var game = Table("Forest", Anthem, Lions, "Plains");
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
        using var game = Table("Forest", Anthem, Lions, "Plains");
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

    // CR 702.85b — each instance of cascade triggers separately: the printed one and one for each source that gives it.
    [Fact]
    public async Task EachGivenInstanceAndThePrintedOneTriggerSeparately()
    {
        using var game = Table("Forest", Bear, Lions, Bear, "Plains");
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
        using var game = Table("Forest", Bear, Lions, Bear, "Plains");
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
        using var game = Table("Forest", Lions, "Plains");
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
        using var game = Table("Forest", Lions, "Plains");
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
    public async Task ASourceThatLeavesAfterTheCastLeavesTheCascade()
    {
        using var game = Table("Forest", Lions, "Plains");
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
        using var game = Table("Forest", Lions, "Plains");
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
        using var game = Table("Forest", Courser, Lions, "Plains");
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
    public async Task OnlyTheControllerOfTheSourceCastsWithCascade()
    {
        using var game = Table(3, "Forest", Lions, "Plains");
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
        using var game = Table("Forest", Lions, Bear, "Plains");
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
    public async Task ATokenCopyOfTheSourceGivesItToItsOwnController()
    {
        using var game = Table(3, "Forest", Lions, "Plains");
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
}
