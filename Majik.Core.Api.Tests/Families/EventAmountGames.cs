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
            game.Services.Replacements.Register(new FiniteDamageShield(reckoner, prevented));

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
        LifeGainEventGame.Gain(game, game.Bob, 2);
        using (game.Game.EnterScope()) game.Alice.LoseLife(1);
        LifeGainEventGame.Gain(game, game.Alice, 0);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        game.Place(game.Alice, "Boon Reflection");

        LifeGainEventGame.Gain(game, game.Alice, 4);
        LifeGainEventGame.Gain(game, game.Alice, 1);
        var firings = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>()
            .Where(firing => firing.Source == bond).ToArray();
        Assert.Equal(new int?[] { 8, 2 }, firings.Select(firing => firing.TriggeringAmount));
        foreach (var opponent in new[] { game.Bob, game.Players[^1] })
            game.Script(game.Alice).QueueTargetChoice(request =>
            {
                Assert.DoesNotContain(game.Alice, request.LegalCandidates);
                return [opponent];
            });
        await game.ResolveAsync();

        Assert.Equal(29, game.Alice.LifeTotal);
        if (seats == 2) Assert.Equal(12, game.Bob.LifeTotal);
        else
            Assert.Equal([2, 8], new[] { 22 - game.Bob.LifeTotal, 20 - game.Players[^1].LifeTotal }.Order());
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
        game.Services.Replacements.Register(new FiniteDamageShield(nest, 2));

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
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsTakeLethalCombatWhenJackalPupCouldTrigger(bool desktop)
    {
        using var game = Table(2);
        var you = game.Alice;
        var pup = (Permanent)game.Place(you, "Jackal Pup");
        var dragon = (Permanent)game.Place(you, "Shivan Dragon");
        game.Place(game.Bob, "Llanowar Elves");
        you.LifeTotal = 1;
        game.Bob.LifeTotal = 5;
        pup.ClearSummoningSickness();
        dragon.ClearSummoningSickness();
        game.SetTurn(you);
        IPlayerAgent bot = desktop ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        var request = new AttackRequest(you, [pup, dragon], game.Players, game.Services.Effects, game.Services.AttackRestrictions);

        var plan = await bot.DeclareAttackersAsync(game.Context(you).Declaring(request), request.Eligible);

        Assert.Contains(plan.Attackers, attack => attack.Attacker == dragon && attack.DefendingPlayerOrPlaneswalker == game.Bob);
    }

    [Theory]
    [InlineData(false, 2, true)]
    [InlineData(true, 2, true)]
    [InlineData(false, 3, false)]
    [InlineData(true, 3, false)]
    [InlineData(false, 4, false)]
    [InlineData(true, 4, false)]
    public async Task BothBotsAccountForWhenCombatEndsBeforeDamageTriggers(bool desktop, int seats, bool attacksWithReaver)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var frame = TriggerProductGame.Frame(DamageDealtSelfEventGame.Head, "you lose that much life");
        var card = CardDefinition.Creature("Fixture Reckless Attacker", "", 4, 4).WithAbility(frame).Build();
        var reaver = (Permanent)game.Place(you, DefinitionBuild.Build(card, you));
        var second = (Permanent)game.Place(you, "Grizzly Bears");
        reaver.ClearSummoningSickness();
        second.ClearSummoningSickness();
        you.LifeTotal = 1;
        foreach (var opponent in game.Players.Skip(1)) opponent.LifeTotal = 6;
        game.SetTurn(you);
        IPlayerAgent bot = desktop ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        var request = new AttackRequest(you, [reaver, second], game.Players, game.Services.Effects, game.Services.AttackRestrictions);

        var plan = await bot.DeclareAttackersAsync(game.Context(you).Declaring(request), request.Eligible);

        Assert.Equal(attacksWithReaver, plan.Attackers.Any(attack => attack.Attacker == reaver));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsUseAnAvailablePermanentBeforeAimingReckonerAtThemselves(bool desktop)
    {
        using var game = Table(2);
        var you = game.Alice;
        game.SetAgent(you, desktop ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent());
        you.LifeTotal = 3;
        var first = Generated(game, "Boros Reckoner");
        var second = Generated(game, "Boros Reckoner");
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(first, "Indestructible"));
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(second, "Indestructible"));
        game.Place(game.Bob, "Leyline of Sanctity");
        var victim = TriggerEventGame.Creature(game, you);

        DamageFunnel.Deal(first, 3, victim);
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(3, you.LifeTotal);
        Assert.Equal(0, second.MarkedDamage);
        Assert.Equal(3, victim.MarkedDamage);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsAvoidLethalDamageFromCoalhaulerSwine(int seats, bool desktop)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var attacker = (Permanent)game.Place(you, "Hill Giant");
        var swine = (Permanent)game.Place(game.Bob, "Coalhauler Swine");
        you.LifeTotal = 3;
        attacker.ClearSummoningSickness();
        game.SetTurn(you);
        IPlayerAgent bot = desktop ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        var request = new AttackRequest(you, [attacker], game.Players, game.Services.Effects, game.Services.AttackRestrictions);

        Assert.Equal(3, DamageEventCombatRisk.ForBlock(you, swine, attacker));
        var plan = await bot.DeclareAttackersAsync(game.Context(you).Declaring(request), request.Eligible);
        if (seats == 2) Assert.Empty(plan.Attackers);
        else Assert.DoesNotContain(plan.Attackers, attack => attack.DefendingPlayerOrPlaneswalker == game.Bob);

        game.Bob.LifeTotal = 3;
        var largerAttacker = (Permanent)game.Place(you, "Hill Giant");
        using (game.Game.EnterScope()) largerAttacker.Counters.Add(Majik.Core.Counters.CounterType.PlusOnePlusOne, 1);
        LiveAttack.Declare(you, game.Bob, largerAttacker);
        IPlayerAgent blockingBot = desktop ? BotSeat.Create(game.Bob, "Midrange", seed: 1) : new HeuristicBotAgent();
        var blocks = await blockingBot.DeclareBlockersAsync(game.Context(game.Bob), [largerAttacker], [swine]);
        Assert.Empty(blocks.Blockers);
    }

    [Theory]
    [InlineData(false, 1, true)]
    [InlineData(true, 1, true)]
    [InlineData(false, 2, false)]
    [InlineData(true, 2, false)]
    public async Task BothBotsSendJackalPupWhenTheAttackWinsThroughEveryBlock(bool desktop, int blockers, bool attacks)
    {
        using var game = Table(2);
        var you = game.Alice;
        var pup = (Permanent)game.Place(you, "Jackal Pup");
        var giant = (Permanent)game.Place(you, "Hill Giant");
        for (var i = 0; i < blockers; i++) game.Place(game.Bob, "Grizzly Bears");
        you.LifeTotal = 1;
        game.Bob.LifeTotal = 2;

        var plan = await AttackOf(game, desktop, pup, giant);

        Assert.Equal(attacks, plan.Attackers.Any(attack => attack.Attacker == pup));
    }

    [Theory]
    [InlineData(false, 1, 2)]
    [InlineData(true, 1, 2)]
    [InlineData(false, 2, 1)]
    [InlineData(true, 2, 1)]
    public async Task BothBotsAddUpWhatTheirAttackersCouldCostTogether(bool desktop, int curs, int blockers)
    {
        using var game = Table(2);
        var attackers = Enumerable.Range(0, curs).Select(_ => (Permanent)game.Place(game.Alice, "Filthy Cur")).ToArray();
        for (var i = 0; i < 3 - blockers; i++) game.Place(game.Bob, "Raging Goblin");
        for (var i = 0; i < blockers; i++) game.Place(game.Bob, "Grizzly Bears");
        game.Alice.LifeTotal = 3;

        var plan = await AttackOf(game, desktop, attackers);

        Assert.Empty(plan.Attackers);
    }

    private static Task<CombatPlan> AttackOf(TestGame game, bool desktop, params Permanent[] attackers)
    {
        var you = game.Alice;
        foreach (var attacker in attackers) attacker.ClearSummoningSickness();
        game.SetTurn(you);
        IPlayerAgent bot = desktop ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        var request = new AttackRequest(you, attackers, game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        return bot.DeclareAttackersAsync(game.Context(you).Declaring(request), request.Eligible);
    }

    // CR 704.5b: the draw is mandatory, and the attack alone is not lethal.
    [Theory]
    [InlineData(false, 2, false)]
    [InlineData(true, 2, false)]
    [InlineData(false, 3, true)]
    [InlineData(true, 3, true)]
    public async Task BothBotsDeclineABlockThatWouldDrawMoreThanTheirLibrary(bool desktop, int library, bool blocks)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Plains", library)]);
        using var game = new TestGame(seat, seat);
        var you = game.Alice;
        var body = (Permanent)game.Place(you, "Body of Knowledge");
        for (var i = 0; i < 6; i++) game.Place(you, "Plains", ZoneType.Hand);
        var attacker = (Permanent)game.Place(game.Bob, "Hill Giant");
        LiveAttack.Declare(game.Bob, you, attacker);
        IPlayerAgent bot = desktop ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();

        var plan = await bot.DeclareBlockersAsync(game.Context(you), [attacker], [body]);

        Assert.Equal(blocks, plan.Blockers.Count == 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsAimBondAtTheOpponentItFinishes(bool desktop)
    {
        using var game = Table(3);
        game.SetAgent(game.Alice, desktop ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());
        game.Place(game.Alice, "Sanguine Bond");
        game.Place(game.Bob, "Shivan Dragon");
        game.Carol.LifeTotal = 4;

        LifeGainEventGame.Gain(game, game.Alice, 4);
        await game.ResolveAsync();

        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.True(game.Carol.HasLost);
    }

    // CR 120.4, 603.2c: a sweep is one event for its source, and one for each creature it hits.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASweepCountsOnceForItsSourceAndOnceForEachCreatureItHits(int seats)
    {
        using var game = Table(seats);
        var card = CardDefinition.Creature("Fixture Sweeper", "", 1, 5)
            .WithAbility(TriggerProductGame.Frame("When this creature enters", "it deals 2 damage to each creature and each player"))
            .WithAbility(TriggerProductGame.Frame(DamageDealtSelfEventGame.Head, "you gain that much life")).Build();
        var nest = (Permanent)game.Place(game.Bob, "Hornet Nest");
        var wall = (Permanent)game.Place(game.Bob, "Wall of Hope");
        var fired = game.Record<StackObjectResolvedEvent>();

        var sweeper = (Permanent)await game.EnterAsync(game.Alice, DefinitionBuild.Build(card, game.Alice));
        await game.ResolveAsync();

        var amounts = fired.Select(resolved => resolved.StackObject).OfType<TriggeredAbility>()
            .Where(firing => firing.TriggeringAmount is not null)
            .ToDictionary(firing => firing.Source, firing => firing.TriggeringAmount);
        Assert.Equal(new Dictionary<object, int?> { [sweeper] = 2 * (3 + seats), [nest] = 2, [wall] = 2 }, amounts);
        Assert.Equal(20 - 2 + 2 * (3 + seats), game.Alice.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task BalefireDragonBurnsOnlyTheCreaturesOfThePlayerItHit()
    {
        using var game = Table(3);
        var dragon = (Permanent)game.Place(game.Alice, "Balefire Dragon");
        dragon.ClearSummoningSickness();
        var own = (Permanent)game.Place(game.Alice, "Colossal Dreadmaw");
        var hit = new[] { "Colossal Dreadmaw", "Colossal Dreadmaw" }.Select(name => (Permanent)game.Place(game.Bob, name)).ToArray();
        var bystander = (Permanent)game.Place(game.Carol, "Colossal Dreadmaw");
        using (game.Game.EnterScope()) dragon.Counters.Add(Majik.Core.Counters.CounterType.MinusOneMinusOne, 1);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(dragon, game.Bob)]));
        List<int> burned = [];
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ => burned.AddRange(hit.Select(creature => creature.MarkedDamage)));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(15, game.Bob.LifeTotal);
        Assert.Equal([5, 5], burned);
        Assert.Equal(20, game.Carol.LifeTotal);
        Assert.All(new[] { own, bystander }, creature => Assert.Equal(0, creature.MarkedDamage));
    }

    [Theory]
    [InlineData("you have seven or more cards in hand", "you gain 7 life")]
    [InlineData("there are four or more card types among cards in your graveyard", "exile target creature an opponent controls")]
    public async Task DamageTriggerChecksItsConditionAtTheEventAndAtResolution(string condition, string words)
    {
        using var game = Table(2);
        var you = game.Alice;
        var frame = TriggerProductGame.Frame(DamageDealtSelfEventGame.Head, $"if {condition}, {words}");
        TriggeredIfWitness.Check(frame, condition);
        var fixture = CardDefinition.Creature("Fixture Source", "", 5, 8).WithAbility(frame).Build();
        var source = (Permanent)game.Place(you, DefinitionBuild.Build(fixture, you));
        var victim = TriggerEventGame.Creature(game, game.Bob);
        var start = you.LifeTotal;
        var state = new TriggeredWords(DamageDealtSelfEventGame.Head, "~", 0, 0, [], null, 0, []) { If = condition };

        DamageFunnel.Deal(game.Bob, 2, source);
        Assert.Equal(0, game.Services.Triggers.PendingCount);

        TriggeredIfWitness.Arrange(game, you, state, source);
        game.Script(you).OtherTargets = _ => [victim];
        DamageFunnel.Deal(game.Bob, 2, source);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        var zone = frame.If is ConditionDef.GraveyardCount ? ZoneType.Graveyard : ZoneType.Hand;
        var cards = zone == ZoneType.Graveyard ? you.Zones.Graveyard.CardsView : you.Zones.Hand.CardsView;
        var card = Assert.IsAssignableFrom<Card>(cards.Last());
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(card, zone, ZoneType.Exile, you);
        await game.ResolveAsync();
        Assert.Equal(start, you.LifeTotal);
        Assert.True(victim.IsPresentOnBattlefield);

        TriggeredIfWitness.Arrange(game, you, state, source);
        DamageFunnel.Deal(game.Bob, 2, source);
        await game.ResolveAsync();
        Assert.Equal(zone == ZoneType.Hand ? start + 7 : start, you.LifeTotal);
        Assert.Equal(zone == ZoneType.Graveyard ? ZoneType.Exile : ZoneType.Battlefield, victim.Zone);
    }

    [Theory]
    [InlineData("it deals 1 damage to you and you draw a card")]
    [InlineData("it deals 1 damage to each opponent and you gain 1 life")]
    public void JoinedPlayerDamageCannotRepeatTheSourcesOwnDamageTrigger(string words) =>
        Assert.Null(TriggerProductGame.TryFrame(DamageDealtSelfEventGame.Head, words));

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
        return new TestGame(seat, seat, seats >= 3 ? seat : null, dave: seats == 4 ? seat : null);
    }

    private static Permanent Generated(TestGame game, string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var result = DefinitionGenerator.GenerateReplacing(card);
        Assert.NotNull(result.Card);
        return (Permanent)game.Place(game.Alice, DefinitionBuild.Build(result.Card.Definition, game.Alice));
    }
}
