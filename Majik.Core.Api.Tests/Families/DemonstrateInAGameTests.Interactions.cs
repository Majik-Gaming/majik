using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DemonstrateInAGameTests
{
    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 100)]
    [InlineData(true, true, 100)]
    public async Task BotsCompareTheVisiblePayoffsAndTheRecipientRetargets(bool desktopBot, bool worthCopying, int extraCandidates)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var (alice, bob, carol) = (game.Alice, game.Bob, game.Carol);
        game.SetTurn(alice);
        var castTarget = game.Place(alice, "Ornithopter");
        if (worthCopying) game.Place(alice, "Craw Wurm");
        game.Place(bob, "Hill Giant");
        game.Place(carol, "Mountain");
        game.Place(carol, "Grizzly Bears");
        game.Place(game.Players[3], "Craw Wurm");
        for (var i = 0; i < extraCandidates; i++)
            game.Place(alice, "Mountain");
        await ScenarioKit.Cast(game, alice, Technique, "4U", castTarget);
        foreach (var seat in game.Players)
            game.SetAgent(seat, desktopBot ? Majik.Bot.BotSeat.Create(seat, "Burn", seed: 1) : new HeuristicBotAgent());
        var copies = game.Record<SpellCopiedEvent>();

        await game.ResolveAsync();

        if (worthCopying)
        {
            Assert.Equal(new[] { alice, carol }, copies.Select(copy => copy.Spell.Controller));
            Assert.Equal(["Craw Wurm", "Ornithopter"], Tokens(alice).Order(StringComparer.Ordinal));
            Assert.Equal(["Grizzly Bears"], Tokens(carol));
            Assert.Empty(Tokens(bob));
        }
        else
        {
            Assert.Empty(copies);
            Assert.Equal(["Ornithopter"], Tokens(alice));
        }
    }

    [Fact]
    public async Task ATargetlessDemonstrationCarriesNoRetargetRequests()
    {
        using var game = new TestGame(carol: new());
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        var definition = CardDefinition.Sorcery("Fixture", "{U}").WithKeyword(Demonstrate.Keyword)
            .Spell(static _ => { }, new EffectDef.GainLife(QuantityDef.Of(1))).Build();
        var card = game.Place(alice, DefinitionBuild.Build(definition, alice), ZoneType.Hand);
        game.AddMana(alice, "U");
        Assert.True(await game.CastAsync(alice, card));
        game.Script(alice).QueueYesNo(true);
        game.Script(alice).QueueChoice(_ => [bob]);
        var copies = game.Record<SpellCopiedEvent>();
        await game.ResolveAsync();

        Assert.Equal(new[] { alice, bob }, copies.Select(copy => copy.Spell.Controller));
        Assert.Equal(22, alice.LifeTotal);
        Assert.Equal(21, bob.LifeTotal);
        Assert.All(game.Players, seat => Assert.Empty(game.Script(seat).TargetRequestsSeen));
    }

    [Fact]
    public async Task ForksRetainTheCounteredCastAndCanDisagreeAboutDemonstrating()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        var first = game.Place(alice, "Grizzly Bears");
        game.Place(alice, "Hill Giant");
        game.Place(bob, "Ornithopter");
        await ScenarioKit.Cast(game, alice, Technique, "4U", first);
        var original = Assert.IsType<Spell>(game.Services.Stack.Top);
        PutDemonstrateOnStack(game);
        await ScenarioKit.Cast(game, bob, "Counterspell", "UU", original);
        using (game.Game.EnterScope())
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(alice));
        Assert.Equal(ZoneType.Graveyard, original.Card.Zone);

        var accepts = Fork(game.Game, true);
        var declines = Fork(accepts.Game, false);
        foreach (var (fork, accepted) in new[] { (accepts, true), (declines, false) })
        {
            Assert.True(fork.State.IsComplete);
            var copies = new List<SpellCopiedEvent>();
            fork.Bus.Subscribe<SpellCopiedEvent>(copies.Add);
            using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
            Assert.Equal(accepted ? ["Hill Giant"] : Array.Empty<string>(), Tokens(fork.Game.Players[0]));
            Assert.Equal(accepted ? ["Ornithopter"] : Array.Empty<string>(), Tokens(fork.Game.Players[1]));
            Assert.Equal(accepted ? 2 : 0, copies.Count);
            Assert.All(copies, copy =>
            {
                var departed = Assert.IsType<Spell>(copy.Original);
                Assert.Equal(original.Id, departed.Id);
                Assert.NotSame(original, departed);
            });
        }

        Assert.Empty(Tokens(alice));
        Assert.Empty(Tokens(bob));
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);

        static SandboxGame Fork(Majik.Core.Game.Game from, bool accept) =>
            SandboxGame.From(from.Players, new GameRandom(19), _ =>
            {
                var script = new ScriptedAgent
                {
                    PlainAnswers = true,
                    OtherTargets = request => request.LegalCandidates.OfType<Card>()
                        .Where(card => card.Name is "Hill Giant" or "Ornithopter").Take(1).ToArray(),
                };
                script.QueueYesNo(accept);
                return script;
            }, from.Services.Stack, from.Services.TurnState, from.Services.Cards);
    }

    [Fact]
    [SecondEffectCase]
    public async Task AfterAnOpponentsRetargetIsBlinkedOnlyTheCastersCopyAndOriginalResolve()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        var original = game.Place(alice, "Grizzly Bears");
        var ownCopyTarget = game.Place(alice, "Hill Giant");
        var otherTarget = game.Place(bob, "Ornithopter");
        var old = otherTarget.Ref;
        var flicker = game.Place(alice, "Flicker of Fate", ZoneType.Hand);
        await ScenarioKit.Cast(game, alice, Technique, "4U", original);
        game.AddMana(alice, "1W");
        game.Script(alice).QueueYesNo(true);
        game.Script(alice).QueueTargets([ownCopyTarget]);
        game.Script(bob).QueueTargets([otherTarget]);
        game.Services.EventBus.Subscribe<SpellCopiedEvent>(copy =>
        {
            if (!ReferenceEquals(copy.Spell.Controller, bob)) return;
            game.Script(alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                game.Script(alice).QueueTargets([otherTarget]);
                return new PriorityAction.CastSpell(flicker, []);
            });
        });
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, flicker.Zone);
        Assert.NotEqual(old, otherTarget.Ref);
        Assert.Empty(Tokens(bob));
        Assert.Equal(["Grizzly Bears", "Hill Giant"], Tokens(alice).Order(StringComparer.Ordinal));
    }

    /// <summary>CR 601.2i, 707.10. A copy is not cast: "cast or copy" sees each copy for its own controller, "cast" does not.</summary>
    [Fact]
    public async Task CastOrCopySeesEachControllersCopyAndCastSeesOnlyTheOriginal()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var (alice, bob) = (game.Alice, game.Bob);
        game.SetTurn(alice);
        foreach (var seat in game.Players)
        {
            game.Place(seat, "Archmage Emeritus");
            game.Place(seat, "Young Pyromancer");
            for (var i = 0; i < 3; i++) game.Place(seat, "Forest", ZoneType.Library);
        }
        var target = game.Place(alice, "Mountain");
        var opponentTarget = game.Place(bob, "Mountain");
        await ScenarioKit.Cast(game, alice, Technique, "4U", target);
        game.Script(alice).QueueYesNo(true);
        game.Script(alice).QueueTargets([]);
        game.Script(alice).QueueChoice(_ => [bob]);
        game.Script(bob).QueueTargets([opponentTarget]);

        await game.ResolveAsync();

        Assert.Equal([2, 1, 0, 0], game.Players.Select(seat => seat.Zones.Hand.GetCards().Count()));
        Assert.Equal(["Elemental Token", "Mountain", "Mountain"], Tokens(alice).Order(StringComparer.Ordinal));
        Assert.Equal(["Mountain"], Tokens(bob));
    }

    /// <summary>CR 101.2, 707.10. A spell that can't be copied is not offered for copying, and no opponent is chosen.</summary>
    [Fact]
    public async Task ASpellThatCannotBeCopiedAsksNothing()
    {
        using var game = new TestGame(carol: new());
        var alice = game.Alice;
        game.SetTurn(alice);
        var target = game.Place(alice, "Grizzly Bears");
        var card = game.Place(alice, Technique, ZoneType.Hand);
        card.AddAbility(new KeywordAbility(KeywordMarkers.Uncopiable, card, alice));
        game.AddMana(alice, "4U");
        Assert.True(await game.CastAsync(alice, card, target));
        PutDemonstrateOnStack(game);
        var copies = game.Record<SpellCopiedEvent>();
        var asked = Asked(game);

        await game.ResolveAsync();

        Assert.Empty(copies);
        Assert.Empty(asked);
        Assert.Equal(["Grizzly Bears"], Tokens(alice));
    }

    /// <summary>CR 702.144a. The trigger repeats the spell's own effect, so it does not pay for one that can only hit the
    /// bot's own creature.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotDoesNotCastADemonstrateRemovalAtItsOwnCreature(bool desktopBot)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat);
        var alice = game.Alice;
        game.SetTurn(alice);
        game.Place(alice, "Hill Giant");
        var card = game.Place(alice, "Infernal Grasp", ZoneType.Hand);
        card.AddAbility(Demonstrate.Build(card, alice));
        for (var i = 0; i < 3; i++) game.Place(alice, "Swamp");
        game.SetAgent(alice, desktopBot ? Majik.Bot.BotSeat.Create(alice, "Burn", seed: 1) : new HeuristicBotAgent());
        var casts = game.Record<SpellCastEvent>();

        await game.ResolveAsync();
        Assert.Empty(casts);

        game.Place(game.Bob, "Craw Wurm");
        await game.ResolveAsync();
        Assert.Same(card, Assert.Single(casts).Spell.Card);
    }

    private static List<Decision> Asked(TestGame game)
    {
        var asked = new List<Decision>();
        game.Services.Decisions.Decided += entry =>
        {
            if (entry.Decision is YesNo or ChooseOne<Player>) asked.Add(entry.Decision);
        };
        return asked;
    }
}
