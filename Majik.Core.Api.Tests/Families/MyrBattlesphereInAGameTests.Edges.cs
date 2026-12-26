using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class MyrBattlesphereInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LiveTypesVigilanceAndControlDetermineTheOffer(int seats)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Bob, Name);
        source.ChangeController(game.Alice);
        var foe = game.Players[^1];
        var nowMyr = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var lostMyr = (Permanent)game.Place(game.Alice, "Myr Retriever");
        var tapped = (Permanent)game.Place(game.Alice, "Gold Myr");
        var opposing = (Permanent)game.Place(game.Bob, "Silver Myr");
        Permanent? sick = null;
        game.Place(game.Alice, "Furnace of Rath");
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            EffectDef.GrantKeywords.GrantTo(source, "Vigilance");
            game.Services.Effects.Register(TypeEffects.AddSubtype(nowMyr, CardSubtype.Myr));
            game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(lostMyr));
            Fx.Tap(tapped, game.Alice, asCost: false);
            sick = (Permanent)game.Enter(game.Alice, "Iron Myr");
            return PriorityAction.Pass;
        });
        var hits = game.Record<DamageDealtEvent>();
        var combat = game.Record<CombatDamageDealtEvent>();
        var asked = false;
        game.Script(game.Alice).QueueChoice(options =>
        {
            Assert.NotNull(sick);
            Assert.Equal(3, options.Count);
            Assert.All(new[] { source, nowMyr, sick }, candidate => Assert.Contains(candidate, options));
            Assert.True(sick.HasSummoningSickness);
            asked = true;
            return [source, sick];
        });

        await Attack(game, source, foe);

        Assert.True(asked);
        Assert.True(source.IsTapped);
        Assert.True(sick!.IsTapped);
        Assert.False(nowMyr.IsTapped);
        Assert.False(lostMyr.IsTapped);
        Assert.False(opposing.IsTapped);
        Assert.Contains(hits, hit => hit.DamageType == DamageType.Ability && hit.SourceCard == source
            && hit.TargetPlayer == foe && hit.Amount == 4);
        Assert.Contains(combat, hit => hit.SourceCard == source && hit.TargetPlayer == foe && hit.Amount == 12);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCopyEntersAndItsAttackTargetsItsOwnDefender(int seats)
    {
        using var game = Table(seats);
        var original = (Permanent)game.Place(game.Bob, Name);
        Permanent copy;
        using (game.Game.EnterScope())
            copy = (Permanent)TokenFactory.CreateCopies(original, game.Alice, 1, game.Services.Zones).Single();
        await game.ResolveAsync();
        var tokens = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(p => p != copy && p.IsToken && p.GetEffectiveSubtypes().Contains(CardSubtype.Myr)).ToArray();
        Assert.Equal(4, tokens.Length);
        var foe = game.Players[^1];
        var walker = (Planeswalker)game.Place(foe, "Karn, the Great Creator");
        var hits = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueueChoice(_ => [tokens[0]]);

        await Attack(game, copy, walker);

        var hit = Assert.Single(hits, hit => hit.DamageType == DamageType.Ability);
        Assert.Same(copy, hit.SourceCard);
        Assert.Same(walker, hit.TargetCard);
        Assert.Equal(1, hit.Amount);
        Assert.True(tokens[0].IsTapped);
        Assert.All(game.Players, p => Assert.Equal(20, p.LifeTotal));
    }

    [Fact]
    public async Task ATriggerFromATapResolvesAfterBothInstructionsEvenIfItRemovesThePaidMyr()
    {
        using var game = Table(2);
        var source = (Permanent)game.Place(game.Alice, Name);
        var myr = (Permanent)game.Place(game.Alice, "Gold Myr");
        var hits = game.Record<DamageDealtEvent>();
        var combat = game.Record<CombatDamageDealtEvent>();
        var resolved = false;
        using (game.Game.EnterScope())
            game.Services.Triggers.RegisterTriggeredAbility(new TriggeredAbility(myr, game.Alice,
                new EventTriggerCondition<PermanentTappedEvent>((tap, _) => tap.Permanent == myr),
                effects: [new Effect("Sacrifice the tapped Myr", _ =>
                {
                    Assert.Equal(5, source.GetEffectivePower());
                    Assert.Single(hits, hit => hit.DamageType == DamageType.Ability && hit.Amount == 1);
                    game.Leave(myr, ZoneType.Graveyard);
                    resolved = true;
                    return ValueTask.CompletedTask;
                })]));
        game.Script(game.Alice).QueueChoice(_ => [myr]);

        await Attack(game, source, game.Bob);

        Assert.True(resolved);
        Assert.Contains(combat, hit => hit.SourceCard == source && hit.Amount == 5);
    }

    [Fact]
    public async Task AnotherCreaturesEntryAndAttackDoNotTriggerTheBattlesphere()
    {
        using var game = Table(2);
        game.Place(game.Alice, Name);
        var myr = (Permanent)await game.EnterAsync(game.Alice, "Gold Myr");
        await game.ResolveAsync();
        Assert.DoesNotContain(game.Alice.Zones.Battlefield.CardsView, card => card is Permanent { IsToken: true });
        var decisions = new Majik.Core.Decisions.DecisionLog();
        decisions.Attach(game.Game);

        await Attack(game, myr, game.Bob);

        Assert.DoesNotContain(decisions.Entries, entry => entry.Decision is Majik.Core.Decisions.DeclarativeChoice { Request.Tap: not null });
        Assert.Equal(19, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task NoUntappedMyrMeansZeroWithoutAnOffer()
    {
        using var game = Table(2);
        var source = (Permanent)game.Place(game.Alice, Name);
        var decisions = new Majik.Core.Decisions.DecisionLog();
        decisions.Attach(game.Game);

        await Attack(game, source, game.Bob);

        Assert.Equal(16, game.Bob.LifeTotal);
        Assert.DoesNotContain(decisions.Entries, entry => entry.Decision is Majik.Core.Decisions.DeclarativeChoice { Request.Tap: not null });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotKeepsANeededBlockerUnlessTheDamageWins(bool lethal)
    {
        using var game = Table(2);
        var source = (Permanent)game.Place(game.Alice, Name);
        var first = (Permanent)game.Place(game.Alice, "Gold Myr");
        var second = (Permanent)game.Place(game.Alice, "Silver Myr");
        game.Place(game.Bob, "Hill Giant");
        if (lethal) game.Bob.LoseLife(18);
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers, turn: 5);
        source.ClearSummoningSickness();
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Alice, (source, game.Bob));
        game.SetAgent(game.Alice, new Majik.Bot.BotPlayerAgent(game.Alice, new Majik.Bot.BotConfig("Burn", Strategy: "heuristic")));
        var hits = game.Record<DamageDealtEvent>();

        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        await game.ResolveAsync();

        Assert.Equal(lethal ? 2 : 1, new[] { first, second }.Count(myr => myr.IsTapped));
        Assert.Equal(lethal ? 2 : 1, Assert.Single(hits, hit => hit.DamageType == DamageType.Ability).Amount);
    }

    [Theory]
    [InlineData("removed")]
    [InlineData("left")]
    [InlineData("prevented")]
    [InlineData("walker left")]
    [InlineData("walker stolen")]
    [InlineData("redirect to walker")]
    [InlineData("redirect to player")]
    [InlineData("battle")]
    public async Task SecondEffectsUseCurrentCombatAndLastKnownDamageSource(string response)
    {
        using var game = Table(4);
        var source = (Permanent)game.Place(game.Alice, Name);
        var payer = (Permanent)game.Place(game.Alice, "Myr Retriever");
        var collar = (Permanent)game.Place(game.Alice, "Basilisk Collar");
        collar.AttachTo(source);
        var walker = (Permanent)game.Place(game.Carol, "Karn, the Great Creator");
        var signpost = response.StartsWith("redirect") ? game.Place(game.Carol, "Misleading Signpost", ZoneType.Hand) : null;
        var hits = game.Record<DamageDealtEvent>();
        object defender = response.StartsWith("walker") ? walker : game.Bob;
        if (response == "battle")
        {
            game.Script(game.Alice).QueueChoice(_ => [game.Bob]);
            defender = await game.EnterAsync(game.Alice, "Invasion of Gobakhan // Lightshield Array");
            await game.ResolveAsync();
            // The pumped attack defeats the Siege. Decline casting its back face (CR 310.11b).
            game.Script(game.Alice).QueueYesNo(false);
        }
        if (response == "prevented")
            game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
                (intent, _) => intent.Source == source, (_, _) => null, tag: "prevent this creature's damage"));
        game.Script(game.Alice).QueueChoice(_ => [payer]);
        var powerAfter = -1;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            switch (response)
            {
                case "removed": source.RemoveFromCombat(); break;
                case "left": game.Leave(source, ZoneType.Graveyard); break;
                case "walker left": game.Leave(walker, ZoneType.Exile); break;
                case "walker stolen": walker.ChangeController(game.Players[^1]); break;
            }
            return PriorityAction.Pass;
        });
        if (signpost is not null)
        {
            game.Script(game.Carol).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                game.AddMana(game.Carol, "2U");
                game.Script(game.Carol).QueueTargets([source]);
                game.Script(game.Carol).QueueChoice(_ => [response == "redirect to walker" ? (object)walker : game.Players[^1]]);
                return new PriorityAction.CastSpell(signpost, []);
            });
        }
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            powerAfter = source.GetEffectivePower();
            return PriorityAction.Pass;
        });

        await Attack(game, source, defender);

        Assert.True(payer.IsTapped);
        if (response is "battle" or "walker left" or "walker stolen" or "prevented")
            Assert.Equal(5, powerAfter);
        if (response is "left" or "redirect to walker" or "redirect to player")
        {
            var hit = Assert.Single(hits, hit => hit.DamageType == DamageType.Ability);
            Assert.Same(source, hit.SourceCard);
            Assert.Same(response == "left" ? (object)game.Bob : response == "redirect to walker" ? walker : game.Players[^1],
                (object?)hit.TargetCard ?? hit.TargetPlayer);
            Assert.Equal(1, hit.Amount);
            if (response == "left") Assert.Equal(21, game.Alice.LifeTotal);
        }
        else Assert.DoesNotContain(hits, hit => hit.DamageType == DamageType.Ability);
    }
}
