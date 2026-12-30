using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Targeting;

public class TargetChangeOfferTests
{
    [Fact]
    public async Task ACopyOffersOnlyPlayersWhoseCreatureCanCompleteThePair()
    {
        using var game = new TestGame(carol: new());
        var bobTarget = game.Place(game.Bob, "Grizzly Bears");
        var carolTarget = game.Place(game.Carol, "Centaur Courser");
        var blaze = game.Place(game.Alice, "Searing Blaze", ZoneType.Hand);
        game.AddMana(game.Alice, "RR");
        var agent = game.Script(game.Alice);
        agent.QueueTargets([game.Bob]);
        agent.QueueTargets([bobTarget]);
        (await game.CastAsync(game.Alice, blaze)).Should().BeTrue();
        var stack = game.Services.Stack;
        var original = (Spell)stack.Top!;

        agent.TargetRequestsSeen.Clear();
        agent.QueueTargets([game.Carol]);
        agent.QueueTargets([carolTarget]);
        await SpellCopier.PushCopyOfTopSpellAsync(stack, original, AgentDecisions.Of(agent), game.Context());
        agent.TargetRequestsSeen[0].LegalCandidates.Should().BeEquivalentTo(new object[] { game.Bob, game.Carol });
        agent.TargetRequestsSeen[1].LegalCandidates.Should().Equal(carolTarget);
        ((Spell)stack.Top!).ChosenTargets.Should().Equal(game.Carol, carolTarget);
        original.ChosenTargets.Should().Equal(game.Bob, bobTarget);
    }

    [Fact]
    public async Task ACopyKeepingAnAbsentPlaneswalkerCanRetargetACreatureOfItsLastController()
    {
        using var game = new TestGame(carol: new());
        var walker = (Permanent)await game.EnterAsync(game.Alice, "Karn Liberated");
        var originalCreature = game.Place(game.Bob, "Grizzly Bears");
        var replacement = game.Place(game.Bob, "Centaur Courser");
        game.Place(game.Carol, "Hill Giant");
        using (game.Game.EnterScope())
            game.Services.Effects.Register(ControlEffects.Gain(walker, game.Bob));

        var blaze = game.Place(game.Alice, "Searing Blaze", ZoneType.Hand);
        game.AddMana(game.Alice, "RR");
        (await game.CastAsync(game.Alice, blaze, walker, originalCreature)).Should().BeTrue();
        var stack = game.Services.Stack;
        var original = (Spell)stack.Top!;
        game.Leave(walker, ZoneType.Exile);

        var agent = game.Script(game.Alice);
        agent.TargetRequestsSeen.Clear();
        agent.QueueTargets([]);
        agent.QueueTargets([replacement]);
        await SpellCopier.PushCopyOfTopSpellAsync(stack, original, AgentDecisions.Of(agent), game.Context());

        agent.TargetRequestsSeen[1].LegalCandidates.Should().BeEquivalentTo(new[] { originalCreature, replacement });
        ((Spell)stack.Top!).ChosenTargets.Should().Equal(walker, replacement);
        original.ChosenTargets.Should().Equal(walker, originalCreature);
    }

    [Fact]
    public async Task DifferentManaValuesCanSwapWithoutOfferingADuplicateValue()
    {
        using var game = new TestGame();
        var first = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var second = game.Place(game.Alice, "Centaur Courser", ZoneType.Graveyard);
        var otherThree = game.Place(game.Alice, "Trained Armodon", ZoneType.Graveyard);
        var awakening = game.Place(game.Alice, "Agadeem's Awakening", ZoneType.Hand);
        game.AddMana(game.Alice, "3BBB");
        var agent = game.Script(game.Alice);
        agent.QueueX(3);
        agent.QueueTargets([first, second]);
        (await game.CastAsync(game.Alice, awakening)).Should().BeTrue();
        var stack = game.Services.Stack;
        var original = (Spell)stack.Top!;

        agent.TargetRequestsSeen.Clear();
        agent.QueueTargets([otherThree]);
        agent.QueueTargets([first]);
        await SpellCopier.PushCopyOfTopSpellAsync(stack, original, AgentDecisions.Of(agent), game.Context());
        agent.TargetRequestsSeen[1].LegalCandidates.Should().Equal(first);
        ((Spell)stack.Top!).ChosenTargets.Should().Equal(otherThree, first);
    }

    [Fact]
    public async Task SpellskiteRedirectsAnotherSeatsTriggerAwayFromAThirdSeatsCreature()
    {
        using var game = new TestGame(carol: new());
        var bears = game.Place(game.Carol, "Grizzly Bears");
        var skite = (Creature)game.Place(game.Bob, "Spellskite");
        game.AddMana(game.Bob, "U");
        game.Script(game.Alice).QueueTargets([bears]);
        game.Enter(game.Alice, "Ravenous Chupacabra");
        var agents = game.Players.ToDictionary(p => p, p => (IPlayerAgent)game.Script(p));
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice, agents, game.Context());
        var firing = game.Services.Stack.TargetableEntries().Single();
        (await game.ActivateAsync(game.Bob, skite.Abilities.OfType<ActivatedAbility>().Single(), firing)).Should().BeTrue();
        await game.ResolveAsync();
        skite.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }
}
