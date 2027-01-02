using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class TapOrUntapInAGameTests
{
    [Theory]
    [InlineData(false, "Tap", true)]
    [InlineData(false, "Do nothing", false)]
    [InlineData(true, "Untap", false)]
    [InlineData(true, "Do nothing", true)]
    public async Task PestermiteAsksItsControllerAfterChoosingTheTarget(bool tapped, string action, bool expected)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears", ZoneType.Battlefield);
        if (tapped) target.Tap();
        var spell = game.Place(game.Alice, "Pestermite", ZoneType.Hand);
        game.Place(game.Alice, "Island", ZoneType.Battlefield);
        game.Place(game.Alice, "Island", ZoneType.Battlefield);
        game.Place(game.Alice, "Island", ZoneType.Battlefield);
        var script = game.Script(game.Alice);
        var asked = 0;
        script.QueueTargets([target]);
        script.QueueYesNo(true); // Leave the legacy prompt answered so the missing choice fails an assertion.
        script.QueueChoice(options =>
        {
            asked++;
            options.Should().Equal(tapped ? "Untap" : "Tap", "Do nothing");
            return options.Where(option => Equals(option, action)).ToArray();
        });

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        asked.Should().Be(0, "the ability has not resolved");
        await game.ResolveAsync();

        asked.Should().Be(1);
        target.IsTapped.Should().Be(expected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ToilsChoosesTwoDifferentPermanentsAndSkipsABlinkedTarget(bool blink)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var first = (Permanent)game.Place(game.Bob, "Island");
        var second = (Permanent)game.Place(game.Players[2], "Grizzly Bears");
        second.Tap();
        var script = game.Script(game.Alice);
        script.QueueTargets([first]);
        script.QueueTargetChoice(request =>
        {
            Assert.DoesNotContain(first, request.LegalCandidates);
            Assert.Contains(second, request.LegalCandidates);
            return [second];
        });
        var spell = game.Place(game.Alice, "Toils of Night and Day", ZoneType.Hand);
        game.AddMana(game.Alice, "CCU");
        Assert.True(await game.CastAsync(game.Alice, spell));
        if (blink)
        {
            game.Leave(first, ZoneType.Exile);
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(first, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        }
        if (!blink) script.QueueChoice(options => [Assert.Single(options, option => Equals(option, "Tap"))]);
        script.QueueChoice(options => [Assert.Single(options, option => Equals(option, "Untap"))]);
        await game.ResolveAsync();
        Assert.Equal(!blink, first.IsTapped);
        Assert.False(second.IsTapped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwitchDrawsAfterDecliningButNotWhenItsOnlyTargetLeaves(bool removeTarget)
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Twitch", ZoneType.Hand);
        var drawn = game.Place(game.Alice, "Island", ZoneType.Library);
        game.AddMana(game.Alice, "CCU");
        Assert.True(await game.CastAsync(game.Alice, spell, target));
        if (removeTarget) game.Leave(target, ZoneType.Exile);
        var asked = 0;
        game.Script(game.Alice).QueueChoice(options =>
        {
            asked++;
            return [Assert.Single(options, option => Equals(option, "Do nothing"))];
        });
        await game.ResolveAsync();
        Assert.Equal(removeTarget ? 0 : 1, asked);
        Assert.Equal(removeTarget ? ZoneType.Library : ZoneType.Hand, drawn.Zone);
        Assert.False(target.IsTapped);
    }

    [Fact]
    public async Task TwiddleUsesResolutionStatusAndLetsStunReplaceTheUntap()
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Twiddle", ZoneType.Hand);
        game.AddMana(game.Alice, "U");
        Assert.True(await game.CastAsync(game.Alice, spell, target));
        target.Tap();
        target.Counters.Add(CounterType.Stun);
        var untapped = game.Record<PermanentUntappedEvent>();
        game.Script(game.Alice).QueueChoice(options =>
        {
            options.Should().Equal("Untap", "Do nothing");
            return ["Untap"];
        });
        await game.ResolveAsync();
        Assert.True(target.IsTapped);
        Assert.Equal(0, target.Counters.Count(CounterType.Stun));
        Assert.Empty(untapped);
    }

    [Fact]
    public async Task TheCopyControllerTapsAndTheOriginalControllerCanDeclineToUntap()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var target = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var twiddle = game.Place(game.Alice, "Twiddle", ZoneType.Hand);
        var twincast = game.Place(game.Bob, "Twincast", ZoneType.Hand);
        game.AddMana(game.Alice, "U");
        game.AddMana(game.Bob, "UU");
        Assert.True(await game.CastAsync(game.Alice, twiddle, target));
        var original = Assert.Single(game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>());
        Assert.True(await game.CastAsync(game.Bob, twincast, original));
        game.Script(game.Bob).QueueTargets([target]);
        var answered = new List<string>();
        game.Script(game.Bob).QueueChoice(options =>
        {
            answered.Add("copy");
            return [Assert.Single(options, option => Equals(option, "Tap"))];
        });
        game.Script(game.Alice).QueueChoice(options =>
        {
            answered.Add("original");
            Assert.Equal(["Untap", "Do nothing"], options);
            return ["Do nothing"];
        });
        await game.ResolveAsync();
        Assert.Equal(["copy", "original"], answered);
        Assert.True(target.IsTapped);
    }

    [Fact]
    public async Task AnatomistPutsItsCounterBeforeTheChoiceEvenWithoutItsSource()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var source = (Permanent)game.Place(game.Alice, "Vedalken Anatomist");
        source.ClearSummoningSickness();
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Alice, "CCU");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>()), target));
        game.Leave(source, ZoneType.Exile);
        game.Script(game.Alice).QueueChoice(options =>
        {
            Assert.Equal(1, target.Counters.Count(CounterType.MinusOneMinusOne));
            return ["Do nothing"];
        });
        await game.ResolveAsync();
        Assert.Equal(1, target.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.False(target.IsTapped);
    }

    [Fact]
    public async Task TaskmageNeedsFourSnowPermanentsControlledByItsActivator()
    {
        using var game = new TestGame();
        var taskmage = (Permanent)game.Place(game.Alice, "Rimewind Taskmage");
        taskmage.ClearSummoningSickness();
        var ability = Assert.Single(taskmage.Abilities.OfType<ActivatedAbility>());
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Bob, "Snow-Covered Island");
        game.Place(game.Alice, "Island");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Snow-Covered Island");
        game.AddMana(game.Alice, "C");
        Assert.False(await game.ActivateAsync(game.Alice, ability, target));
        Assert.False(taskmage.IsTapped);
        game.Script(game.Alice).DiscardQueuedAnswers();
        game.Place(game.Alice, "Snow-Covered Forest");
        Assert.True(await game.ActivateAsync(game.Alice, ability, target));
        game.Script(game.Alice).QueueChoice(options => [Assert.Single(options, option => Equals(option, "Tap"))]);
        await game.ResolveAsync();
        Assert.True(taskmage.IsTapped && target.IsTapped);
    }

    [Fact]
    public async Task TheCamCanTapOnEntryAndUntapWhenSacrificedToDraw()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var cam = (Permanent)game.Place(game.Alice, "Sewer-veillance Cam", ZoneType.Hand);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var script = game.Script(game.Alice);
        game.AddMana(game.Alice, "CCCUU");
        script.QueueTargets([target]);
        script.QueueChoice(options => [Assert.Single(options, option => Equals(option, "Tap"))]);
        Assert.True(await game.CastAsync(game.Alice, cam));
        await game.ResolveAsync();
        Assert.True(target.IsTapped);

        var draw = game.Place(game.Alice, "Island", ZoneType.Library);
        var secondDraw = game.Place(game.Alice, "Island", ZoneType.Library);
        script.QueueTargets([target]);
        script.QueueChoice(options => [Assert.Single(options, option => Equals(option, "Untap"))]);
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(cam.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.False(target.IsTapped);
        Assert.Equal(ZoneType.Graveyard, cam.Zone);
        Assert.Equal(ZoneType.Hand, draw.Zone);
        Assert.Equal(ZoneType.Hand, secondDraw.Zone);
    }

    [Fact]
    public async Task ReejereyPumpsOnlyOtherFriendlyMerfolkAndTriggersEvenIfTheirSpellIsCountered()
    {
        using var game = new TestGame(carol: new(), dave: new());
        const string merfolk = "Merfolk of the Pearl Trident";
        var reejerey = (Permanent)game.Place(game.Alice, "Merrow Reejerey");
        var own = (Permanent)game.Place(game.Alice, merfolk);
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var opposing = (Permanent)game.Place(game.Bob, merfolk);
        Assert.Equal((2, 2), (reejerey.GetEffectivePower(), reejerey.GetEffectiveToughness()));
        Assert.Equal((2, 2), (own.GetEffectivePower(), own.GetEffectiveToughness()));
        Assert.Equal((1, 1), (opposing.GetEffectivePower(), opposing.GetEffectiveToughness()));
        Assert.Equal((2, 2), (bears.GetEffectivePower(), bears.GetEffectiveToughness()));

        var script = game.Script(game.Alice);
        script.QueueTargets([opposing]);
        script.QueueChoice(options => [Assert.Single(options, option => Equals(option, "Tap"))]);
        var cast = game.Place(game.Alice, merfolk, ZoneType.Hand);
        game.AddMana(game.Alice, "U");
        Assert.True(await game.CastAsync(game.Alice, cast));
        var spell = Assert.Single(game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>());
        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Bob, "UU");
        Assert.True(await game.CastAsync(game.Bob, counter, spell));
        await game.ResolveAsync();
        Assert.True(opposing.IsTapped);
        Assert.Equal(ZoneType.Graveyard, cast.Zone);

        game.Leave(reejerey, ZoneType.Exile);
        Assert.Equal((1, 1), (own.GetEffectivePower(), own.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFixedStatusInstructionDoesNothingWhenThePermanentAlreadyMatches(bool tap)
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        if (tap) target.Tap();
        var changes = game.Record<PermanentTappedEvent>();
        var untaps = game.Record<PermanentUntappedEvent>();
        var who = new Affected.Target(0);
        EffectDef effect = tap ? new EffectDef.Tap(who) : new EffectDef.Untap(who);
        var definition = CardDefinition.Instant("Status fixture", "{U}")
            .WithSpell(new SpellDef(Seq.Of(TargetSpec.Creature()), effect)).Build();
        var fixture = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "U");
        Assert.True(await game.CastAsync(game.Alice, fixture, target));
        await game.ResolveAsync();
        Assert.Equal(tap, target.IsTapped);
        Assert.Empty(changes);
        Assert.Empty(untaps);
    }

    [Fact]
    public async Task TellerTriggersForEitherSpellTypeAndOnlyOnceForABothTypesSpell()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        game.Place(you, "Teller of Tales");
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");

        CastSpells.Spell[] spells =
        [
            new("{U}", CardType.Instant, [CardSubtype.Arcane]),
            new("{U}", CardType.Instant, [CardSubtype.Spirit, CardSubtype.Arcane], Also: CardType.Kindred),
            new("{U}", CardType.Creature, [CardSubtype.Spirit]),
        ];
        foreach (var printed in spells)
        {
            var script = game.Script(you);
            script.QueueTargets([target]);
            var choices = 0;
            script.QueueChoice(_ =>
            {
                choices++;
                return ["Do nothing"];
            });
            await CastSpells.Cast(game, you, CastSpells.Hold(game, you, printed));
            await game.ResolveAsync();
            Assert.Equal(1, choices);
            Assert.Single(script.TargetRequestsSeen);
            script.TargetRequestsSeen.Clear();
        }
    }
}
