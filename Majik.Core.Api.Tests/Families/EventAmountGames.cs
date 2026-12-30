using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class EventAmountGames
{
    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 0)]
    [InlineData(2, 2)]
    [InlineData(4, 2)]
    public async Task ReckonerAnswersTwoSimultaneousHitsOnceForTheSumAfterItDies(int seats, int prevented)
    {
        using var game = Table(seats);
        var foe = game.Players[^1];
        var reckoner = Generated(game, "Boros Reckoner");
        var first = TriggerEventGame.Creature(game, foe);
        var second = TriggerEventGame.Creature(game, foe);
        var damage = game.Record<DamageDealtEvent>();
        var before = foe.LifeTotal;
        game.Script(game.Alice).QueueTargets([foe]);
        if (prevented > 0)
            game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(reckoner, prevented));

        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(reckoner, 3, first);
            DamageFunnel.Deal(reckoner, 4, second);
        }

        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Graveyard, reckoner.Zone);
        var firing = Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>(),
            candidate => candidate.Source == reckoner);
        Assert.Equal(7 - prevented, firing.TriggeringAmount);
        await game.ResolveAsync();

        Assert.Equal(before - (7 - prevented), foe.LifeTotal);
        Assert.Equal(7 - prevented, Assert.Single(damage, hit => hit.SourceCard == reckoner).Amount);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BondIgnoresPreventedGainAndKeepsTwoDoubledGainsSeparate(int seats)
    {
        using var game = Table(seats);
        var bond = Generated(game, "Sanguine Bond");
        var lockout = game.Place(game.Bob, "Rampaging Ferocidon");
        LifeGainEventGame.Gain(game, game.Alice, 4);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        game.Leave(lockout, ZoneType.Exile);
        game.Place(game.Alice, "Boon Reflection");

        LifeGainEventGame.Gain(game, game.Alice, 4);
        LifeGainEventGame.Gain(game, game.Alice, 1);
        var firings = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>()
            .Where(firing => firing.Source == bond).ToArray();
        Assert.Equal(new int?[] { 8, 2 }, firings.Select(firing => firing.TriggeringAmount));
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueTargets([game.Players[^1]]);
        await game.ResolveAsync();

        Assert.Equal(30, game.Alice.LifeTotal);
        if (seats == 2) Assert.Equal(10, game.Bob.LifeTotal);
        else
            Assert.Equal(new[] { 12, 18 }, new[] { game.Bob.LifeTotal, game.Players[^1].LifeTotal }.Order());
    }

    [Fact]
    public async Task BondDoesNotDrainAnotherSeatWhenItsTargetLeaves()
    {
        using var game = Table(4);
        var bond = game.Place(game.Alice, "Sanguine Bond");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _context =>
        {
            Assert.Same(bond, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);
            _ = game.Game.ConcedeWhenNextChecked(game.Bob);
            return PriorityAction.Pass;
        });
        LifeGainEventGame.Gain(game, game.Alice, 4);

        await game.ResolveAsync();

        Assert.True(game.Bob.HasLost);
        Assert.Equal(24, game.Alice.LifeTotal);
        Assert.All(game.Players.Skip(1), player => Assert.Equal(20, player.LifeTotal));
    }

    [Fact]
    public async Task OnlyTheRecipientOfRedirectedDamageGetsAFiring()
    {
        using var game = Table(4);
        var nest = (Permanent)game.Place(game.Alice, "Hornet Nest");
        var other = (Permanent)game.Place(game.Alice, "Boros Reckoner");
        var dealer = TriggerEventGame.Creature(game, game.Bob);
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => intent.TargetCreature == other,
            (intent, _) => intent with { TargetCreature = nest }, oneShot: true, tag: "redirect to Nest"));

        DamageFunnel.Deal(other, 3, dealer);
        var firing = Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>());
        Assert.Same(nest, firing.Source);
        await game.ResolveAsync();

        Assert.Equal(0, other.MarkedDamage);
        Assert.Equal(3, game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ElHajjajGainsOnceForTwoRecipientsAndAgainForAnotherEvent(int seats)
    {
        using var game = Table(seats);
        var dealer = Generated(game, "El-Hajjâj");
        var foe = game.Players[^1];
        var victim = TriggerEventGame.Creature(game, foe);
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(victim, 3, dealer);
            DamageFunnel.Deal(foe, 4, dealer);
        }
        DamageFunnel.Deal(foe, 1, dealer);

        Assert.Equal(new int?[] { 7, 1 }, game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>()
            .Where(firing => firing.Source == dealer).Select(firing => firing.TriggeringAmount));
        await game.ResolveAsync();
        Assert.Equal(28, game.Alice.LifeTotal);
        Assert.Equal(15, foe.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HornetNestCreatesTokensOnlyForDamageTheReplacementsLeft(int seats)
    {
        using var game = Table(seats);
        var nest = Generated(game, "Hornet Nest");
        var foe = game.Players[^1];
        var dealer = TriggerEventGame.Creature(game, foe);
        game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(nest, 2));

        DamageFunnel.Deal(nest, 0, dealer);
        DamageFunnel.Deal(nest, 5, dealer);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, nest.Zone);
        var insects = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(3, insects.Length);
        Assert.All(insects, insect =>
        {
            Assert.Equal(1, insect.GetEffectivePower());
            Assert.Equal(1, insect.GetEffectiveToughness());
            Assert.True(insect.HasEffectiveKeyword("Flying"));
            Assert.True(insect.HasEffectiveKeyword("Deathtouch"));
        });
    }

    [Fact]
    public async Task ThreeCapturedAmountAbilitiesResolveInASeededFourBotGame()
    {
        const int seed = 472;
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        for (var index = 0; index < game.Players.Count; index++)
        {
            var player = game.Players[index];
            game.SetAgent(player, index % 2 == 0 ? BotSeat.Create(player, "Midrange", seed: seed + index)
                : new HeuristicBotAgent());
        }

        var reckoner = (Permanent)game.Place(game.Alice, "Boros Reckoner");
        var nest = (Permanent)game.Place(game.Bob, "Hornet Nest");
        var bond = game.Place(game.Carol, "Sanguine Bond");
        var dealer = TriggerEventGame.Creature(game, game.Players[^1]);
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(reckoner, 2, dealer);
            DamageFunnel.Deal(nest, 3, dealer);
        }
        LifeGainEventGame.Gain(game, game.Carol, 4);

        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 8).WaitAsync(HangGuard.Bound);

        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.True(result.TurnsPlayed >= 4);
        Assert.Contains(fired, occurrence => occurrence.Ability.Source == reckoner);
        Assert.Contains(fired, occurrence => occurrence.Ability.Source == nest);
        Assert.Contains(fired, occurrence => occurrence.Ability.Source == bond);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsDeclineToAimTheReturnedDamageAtTheirOwnIndestructibleReckoner(bool desktop)
    {
        using var game = Table(2);
        game.SetAgent(game.Alice, desktop ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());
        var reckoner = Generated(game, "Boros Reckoner");
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(reckoner, "Indestructible"));
        var dealer = TriggerEventGame.Creature(game, game.Bob);

        DamageFunnel.Deal(reckoner, 1, dealer);
        await game.ResolveAsync();

        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.Equal(1, reckoner.MarkedDamage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsKeepAnAttackerHomeWhenAnOpposingReckonerCouldReturnLethalDamage(bool desktop)
    {
        using var game = Table(2);
        var attacker = (Permanent)game.Place(game.Alice, "Colossal Dreadmaw");
        game.Place(game.Bob, "Boros Reckoner");
        game.Alice.LifeTotal = 3;
        attacker.ClearSummoningSickness();
        game.SetTurn(game.Alice);
        IPlayerAgent bot = desktop ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent();
        var request = new AttackRequest(game.Alice, [attacker], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        var plan = await bot.DeclareAttackersAsync(game.Context(game.Alice).Declaring(request), request.Eligible);

        Assert.Empty(plan.Attackers);
    }

    [Theory]
    [InlineData("Whenever this creature attacks, it deals that much damage to any target.")]
    [InlineData("Whenever you gain life, draw that many cards.")]
    [InlineData("Whenever this creature is dealt damage, it deals half that much damage to any target.")]
    [InlineData("Whenever this creature deals damage, you gain that much life minus 1.")]
    public void UnboundOrUnprovedAmountWordsStayRefused(string line) =>
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, TriggeredLineFamily.Host("this creature"), out _));

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        return new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
    }

    private static Permanent Generated(TestGame game, string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var result = DefinitionGenerator.GenerateReplacing(card);
        Assert.NotNull(result.Card);
        return (Permanent)game.Place(game.Alice, DefinitionBuild.Build(result.Card.Definition, game.Alice));
    }
}
