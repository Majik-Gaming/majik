using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Target [kind] spell" is a filter read from the spell on the stack (CR 115.1a): the face it was cast as, its
/// announced X, and a copy's own controller. The words are a label.</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class SpellOnTheStackTargetsInAGameTests
{
    private static TestGame Seats(int seats)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray());
        return new TestGame(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null);
    }

    // Alice casts the counterspell at the spell; where it can't be named, nothing is cast (CR 601.2c).
    private static async Task Answer(TestGame game, string counter, string mana, Spell spell, bool legal, int? x = null)
    {
        var card = game.Place(game.Alice, counter, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        if (x is { } announced) game.Script(game.Alice).QueueX(announced);
        (await (legal ? game.CastAsync(game.Alice, card, spell) : game.CastAsync(game.Alice, card))).Should().Be(legal, $"{counter} at {spell.Card.Name}");
        await game.ResolveAsync();
        card.Zone.Should().Be(legal ? ZoneType.Graveyard : ZoneType.Hand);
    }

    [Theory]
    [InlineData("Sol Ring", "{1}", true)]
    [InlineData("Isamaru, Hound of Konda", "{W}", true)]
    [InlineData("Fixture Saga", "{1}", true)]
    [InlineData("Grizzly Bears", "{1}{G}", false)]
    public async Task TheStackTargetReadsArtifactLegendaryAndSaga(string name, string mana, bool historic)
    {
        using var game = Seats(2);
        game.SetTurn(game.Bob);
        var card = name == "Fixture Saga"
            ? game.Place(game.Bob, DefinitionBuild.Build(CardDefinition.Enchantment(name, mana)
                .WithSubtype(CardSubtype.Saga).Build(), game.Bob), ZoneType.Hand)
            : game.Place(game.Bob, name, ZoneType.Hand);
        var spell = await CannotBeCounteredGames.Cast(game, game.Bob, card, mana);
        const string words = "target historic spell";
        var spec = Assert.IsType<TargetSpec>(StackTargetPhrase.Read(words));
        StackTargetPhrase.Print(spec).Should().Be(words);
        var chooser = new TargetChooser(game.Alice);
        var candidates = TargetEvaluator.Candidates(spec, game.Context(game.Alice), chooser);
        if (historic)
            candidates.Should().Equal(spell);
        else
            candidates.Should().BeEmpty();
    }

    // CR 716.3, 720.3b: Stomp is a red instant spell of mana value 2; its card is a creature card of mana value 3.
    [Theory]
    [InlineData(2, "Remove Soul", "1U", false)]
    [InlineData(4, "Remove Soul", "1U", false)]
    [InlineData(2, "Launch Mishap", "2U", false)]
    [InlineData(2, "Flash Counter", "1U", true)]
    [InlineData(4, "Flash Counter", "1U", true)]
    [InlineData(2, "Scatter Arc", "3U", true)]
    [InlineData(2, "Highly Illogical", "1U", true)]
    [InlineData(2, "Gainsay", "1U", false)]
    public async Task AnAdventure_IsTheSpellItWasCastAs(int seats, string counter, string mana, bool legal)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Bob);
        var giant = (Card)game.Place(game.Bob, "Bonecrusher Giant", ZoneType.Hand);
        game.AddMana(game.Bob, "1R");
        game.Script(game.Bob).QueueTargets([game.Alice]);
        (await game.ActAsync(game.Bob, new PriorityAction.CastSpell(
            giant, [], AlternativeCost: new AdventureAlternativeCost(giant.AdventureSpec!)))).Should().BeTrue();

        await Answer(game, counter, mana, (Spell)game.Services.Stack.Top!, legal);

        giant.Zone.Should().Be(legal ? ZoneType.Graveyard : ZoneType.Exile);
        game.Alice.LifeTotal.Should().Be(legal ? 20 : 18);
    }

    // CR 708.4: a face-down spell is a colourless creature spell of mana value 0, whatever its card is.
    [Theory]
    [InlineData(2, "Remove Soul", "1U", true)]
    [InlineData(4, "Launch Mishap", "2U", true)]
    [InlineData(2, "Minor Misstep", "U", true)]
    [InlineData(2, "Frazzle", "3U", true)]
    [InlineData(2, "Gainsay", "1U", false)]
    [InlineData(2, "Scatter Arc", "3U", false)]
    public async Task AFaceDownSpell_IsAColorlessCreatureSpell(int seats, string counter, string mana, bool legal)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Bob);
        // The printed morph of a card, on a blue creature that is playable.
        var morph = game.Game.CreateCard(game.Bob, "Akroma, Angel of Fury").Abilities.OfType<FaceDownCastAbility>().Single();
        var merfolk = (Creature)game.Place(game.Bob, "Merfolk of the Pearl Trident", ZoneType.Hand);
        merfolk.AddAbility(morph.Definition.CreateAbility(merfolk, game.Bob));
        game.AddMana(game.Bob, "3");
        (await game.ActAsync(game.Bob, new PriorityAction.CastSpell(
            merfolk, [], AlternativeCost: FaceDownCastCost.Of(merfolk)))).Should().BeTrue();

        await Answer(game, counter, mana, (Spell)game.Services.Stack.Top!, legal);

        merfolk.Zone.Should().Be(legal ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    // CR 202.3e: Blaze {X}{R} with X = 3 has mana value 4 on the stack. CR 107.3a: Spell Blast's X is its own.
    [Theory]
    [InlineData(2, "Spell Blast", "4U", 4, true)]
    [InlineData(4, "Spell Blast", "4U", 4, true)]
    [InlineData(2, "Spell Blast", "3U", 3, false)]
    [InlineData(2, "Spell Blast", "1U", 1, false)]
    [InlineData(2, "Thoughtbind", "2U", null, true)]
    [InlineData(2, "Minor Misstep", "U", null, false)]
    public async Task AManaValue_CountsTheAnnouncedX(int seats, string counter, string mana, int? x, bool legal)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Bob);
        var blaze = game.Place(game.Bob, "Blaze", ZoneType.Hand);
        game.Script(game.Bob).QueueX(3);
        var spell = await CannotBeCounteredGames.Cast(game, game.Bob, blaze, "3R", game.Alice);

        await Answer(game, counter, mana, spell, legal, x);

        game.Alice.LifeTotal.Should().Be(legal ? 20 : 17);
    }

    // CR 109.5, 707.10: a copy of Bob's spell that Alice made is hers, though it shares his card. The words beside the
    // filter are a label: nothing reads them.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyIsItsOwnControllers_AndTheLabelIsNotRead(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Bob);
        var opt = await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand), "U");
        var copier = game.Place(game.Alice, ScenarioKit.SpellCopier, ZoneType.Hand);
        await CannotBeCounteredGames.Cast(game, game.Alice, copier, "RR", opt);
        using (game.Game.EnterScope())
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
        var copy = (Spell)game.Services.Stack.Top!;
        copy.IsCopy.Should().BeTrue();

        var chooser = new TargetChooser(game.Alice);
        IReadOnlyList<object> Named(TargetSpec spec) => TargetEvaluator.Candidates(spec, game.Context(game.Alice), chooser);
        var theirs = StackTargetPhrase.Read("target blue instant spell you don't control")!;
        Named(theirs).Should().Equal(opt);
        Named(theirs with { Description = "target creature" }).Should().Equal(opt);
        TargetEvaluator.StillLegal(theirs, opt, game.Context(game.Alice), chooser).Should().BeTrue();
        TargetEvaluator.StillLegal(theirs, copy, game.Context(game.Alice), chooser).Should().BeFalse();
        Named(StackTargetPhrase.Read("target creature spell")! with { Description = "target spell" }).Should().BeEmpty();
        Named(StackTargetPhrase.Read("target spell")!).Should().BeEquivalentTo([opt, copy]);

        await game.ResolveAsync();
        TargetEvaluator.StillLegal(theirs, opt, game.Context(game.Alice), chooser).Should().BeFalse("it has left the stack");
    }
}
