using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Both bots price printed combat rewards against available blockers before damage.")]
public sealed class SacrificeDrawAndPumpInAGameTests
{
    private const string Kor = "Kor, Cause of Vengeance";
    private const string Head = "Whenever you attack";
    private const string Group = "Klingons and Warriors you control get +2/+2 until end of turn";
    private const string Reward = "draw a card, then " + Group;
    private const string Paid = "you may sacrifice another creature. If you do, " + Reward;

    [Fact]
    public void ThePaidInstructionsReadInPrintedOrder()
    {
        var trigger = TriggerProductGame.Frame(Head, Paid);
        var payment = Assert.IsType<EffectDef.MayPay>(trigger.Effect);
        var ordered = Assert.IsType<EffectDef.Instructions>(payment.Then);
        Assert.Collection(ordered.Steps,
            step => Assert.IsType<EffectDef.Draw>(step),
            step => Assert.IsType<EffectDef.ModifyPt>(step));
        Assert.Equal(EffectDef.StepJoin.CommaThen, Assert.Single(ordered.Joins));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task OneOfferForSeveralAttackersAndOneBonusForEachMember(int seats, bool pay)
    {
        using var game = New(seats);
        game.SetTurn(game.Alice);
        var kor = (Permanent)game.Place(game.Alice, Kor);
        var both = Put(game, CardSubtype.Klingon, CardSubtype.Warrior);
        var changeling = (Permanent)game.Place(game.Alice, "Universal Automaton");
        var fodder = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var outsider = (Permanent)game.Place(game.Alice, "Hill Giant");
        var rank = seats == 4 && pay ? Enumerable.Range(0, 100).Select(_ => Put(game, CardSubtype.Warrior)).ToArray() : [];
        var log = new DecisionLog();
        log.Attach(game.Game);
        var korPower = kor.GetEffectivePower();
        var powersAtDraw = new List<int>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(e =>
        {
            if (e.Player == game.Alice) powersAtDraw.Add(both.GetEffectivePower());
        });
        game.Script(game.Alice).QueueYesNo(pay);
        if (pay) game.Script(game.Alice).QueueChoice(candidates =>
        {
            Assert.DoesNotContain(kor, candidates);
            Assert.Contains(fodder, candidates);
            return [fodder];
        });

        var combat = LiveAttack.Announce(LiveAttack.Declare(game.Alice, game.Bob, both, changeling, fodder));
        await game.ResolveAsync();

        Assert.Single(log.Entries, entry => entry.Decision is YesNo { Offer: not null });
        Assert.Equal(pay ? [2] : Array.Empty<int>(), powersAtDraw);
        Assert.Equal(pay ? 4 : 2, both.GetEffectivePower());
        Assert.Equal(pay ? 3 : 1, changeling.GetEffectivePower());
        Assert.Equal(korPower + (pay ? 2 : 0), kor.GetEffectivePower());
        Assert.All(rank, member => Assert.Equal((4, 4), (member.GetEffectivePower(), member.GetEffectiveToughness())));
        Assert.Equal(3, outsider.GetEffectivePower());
        Assert.Equal(!pay, combat.IsAttacking(fodder));
        Assert.Equal(pay ? ZoneType.Graveyard : ZoneType.Battlefield, fodder.Zone);
        Assert.Equal(2, Put(game, CardSubtype.Warrior).GetEffectivePower());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSubtypeOnlyGroupKeepsItsBonusThroughTypeChangesAndTheNextCombat(int seats)
    {
        using var game = New(seats);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Kor);
        var warrior = Put(game, CardSubtype.Warrior);
        var kindred = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(
            CardDefinition.Artifact("Fixture Kindred", "").WithType(CardType.Kindred)
                .WithSubtypes(CardSubtype.Klingon).Build(), game.Alice));
        var first = game.Place(game.Alice, "Grizzly Bears");
        var second = game.Place(game.Alice, "Goblin Piker");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueChoice(_ => [first]);
        Assert.False(kindred.IsEffectivelyCreature());

        LiveAttack.Announce(LiveAttack.Declare(game.Alice, game.Bob, warrior));
        await game.ResolveAsync();

        Assert.Equal(4, warrior.GetEffectivePower());
        game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(warrior));
        Assert.DoesNotContain(CardSubtype.Warrior, warrior.GetEffectiveSubtypes());
        game.Services.Effects.Register(TypeEffects.AddType(kindred, CardType.Creature));
        game.Services.Effects.Register(PtEffects.AnimatedBasePt(kindred, 1, 1));
        Assert.Equal(3, kindred.GetEffectivePower());
        var newWarrior = Put(game, CardSubtype.Warrior);
        Assert.Equal(2, newWarrior.GetEffectivePower());

        LiveAttack.End(game.Alice);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueChoice(_ => [second]);
        LiveAttack.Announce(LiveAttack.Declare(game.Alice, game.Bob, warrior, newWarrior));
        await game.ResolveAsync();

        Assert.Equal(4, warrior.GetEffectivePower());
        Assert.Equal(5, kindred.GetEffectivePower());
        Assert.Equal(4, newWarrior.GetEffectivePower());
        Assert.Equal(ZoneType.Graveyard, second.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheFiringKeepsItsControllerWhenKorIsGoneOrStolen(int seats, bool stolen)
    {
        using var game = New(seats);
        game.SetTurn(game.Alice);
        var kor = (Permanent)game.Place(game.Alice, Kor);
        var warrior = Put(game, CardSubtype.Warrior);
        var fodder = game.Place(game.Alice, "Grizzly Bears");
        var hand = game.Alice.Zones.Hand.Count;
        var power = kor.GetEffectivePower();
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueChoice(_ => [fodder]);

        LiveAttack.Announce(LiveAttack.Declare(game.Alice, game.Bob, warrior));
        using (game.Game.EnterScope())
        {
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        }
        if (stolen) game.Services.Effects.Register(ControlEffects.Gain(kor, game.Bob));
        else game.Leave(kor, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(hand + 1, game.Alice.Zones.Hand.Count);
        Assert.Equal(4, warrior.GetEffectivePower());
        Assert.Equal(ZoneType.Graveyard, fodder.Zone);
        Assert.Equal(power, kor.GetEffectivePower());
    }

    [Theory]
    [InlineData(2, "replaced")]
    [InlineData(2, "forbidden")]
    [InlineData(2, "empty")]
    [InlineData(4, "replaced")]
    [InlineData(4, "forbidden")]
    [InlineData(4, "empty")]
    public async Task TheBonusStillHappensWithoutADraw(int seats, string how)
    {
        using var game = how == "empty"
            ? new TestGame(new TestSeat(Deck: []), carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null)
            : New(seats);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Kor);
        var warrior = how == "empty"
            ? (Permanent)game.Place(game.Bob, "Goblin Piker")
            : Put(game, CardSubtype.Warrior);
        if (how == "empty") game.Services.Effects.Register(ControlEffects.Gain(warrior, game.Alice));
        var lateMember = Put(game, CardSubtype.Bear);
        var bear = game.Place(game.Alice, "Grizzly Bears");
        if (how == "forbidden") game.Services.Replacements.Register(
            new DrawLimitReplacement((Permanent)game.Place(game.Bob, "Mind Stone"), maximum: 0, opponentsOnly: true));
        if (how == "replaced") game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (draw, _) => draw.Player == game.Alice, (_, _) =>
            {
                // This becomes a Warrior during the first instruction, so it must get the second.
                game.Services.Effects.Register(TypeEffects.AddSubtype(lateMember, CardSubtype.Warrior));
                return null;
            }));
        var drawn = game.Record<CardDrawnEvent>();
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueChoice(_ => [bear]);
        var power = 0;
        game.Services.EventBus.Subscribe<PermanentSacrificedEvent>(_ => power = warrior.GetEffectivePower());

        LiveAttack.Announce(LiveAttack.Declare(game.Alice, game.Bob, warrior));
        await game.ResolveAsync();

        Assert.Equal(2, power);
        Assert.Empty(drawn);
        Assert.Equal(4, warrior.GetEffectivePower());
        if (how == "empty") Assert.True(game.Alice.HasLost);
        else Assert.Equal(how == "replaced" ? 4 : 2, lateMember.GetEffectivePower());
    }

    [Theory]
    [InlineData(2, false, true)]
    [InlineData(2, true, true)]
    [InlineData(4, false, false)]
    [InlineData(4, true, false)]
    public async Task BothBotsPriceTheGroupPumpAgainstPossibleBlocks(int seats, bool client, bool shouldPay)
    {
        using var game = New(seats);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Kor);
        var warriors = Enumerable.Range(0, 3).Select(_ => Put(game, CardSubtype.Warrior)).ToArray();
        var fodder = Assert.Single(TokenFactory.CreateCopies((Permanent)game.Place(game.Bob, "Universal Automaton"),
            game.Alice, 1, game.Services.Zones));
        for (var i = 0; i < (shouldPay ? 1 : 3); i++) game.Place(game.Bob, "Colossal Dreadmaw");
        if (!shouldPay) game.Services.Replacements.Register(
            new DrawLimitReplacement((Permanent)game.Place(game.Bob, "Mind Stone"), maximum: 0, opponentsOnly: true));
        game.SetAgent(game.Alice, Bot(game, client));
        var sacrifices = game.Record<PermanentSacrificedEvent>();

        LiveAttack.Announce(LiveAttack.Declare(game.Alice, game.Bob, warriors));
        await game.ResolveAsync();

        if (shouldPay) Assert.Same(fodder, Assert.Single(sacrifices).SacrificedCard);
        else Assert.Empty(sacrifices);
        Assert.All(warriors, warrior => Assert.Equal(shouldPay ? 4 : 2, warrior.GetEffectivePower()));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task BothBotsSeeWhenBloodmistInfiltratorCanAttackForLethal(bool client, bool lethal)
    {
        using var game = New(2);
        var attacker = (Permanent)game.Place(game.Alice, "Bloodmist Infiltrator");
        attacker.ClearSummoningSickness();
        var blocker = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        game.Bob.LifeTotal = lethal ? 3 : 20;
        var fodder = lethal
            ? Assert.Single(TokenFactory.CreateCopies((Permanent)game.Place(game.Bob, "Universal Automaton"), game.Alice, 1, game.Services.Zones))
            : (Permanent)game.Place(game.Alice, "Hill Giant");
        var bot = Bot(game, client);
        var request = new AttackRequest(game.Alice, [attacker], game.Players, game.Services.Effects);
        var plan = await bot.DeclareAttackersAsync(game.Context(game.Alice).Declaring(request), [attacker]);
        game.SetAgent(game.Alice, bot);
        if (lethal)
        {
            Assert.Same(attacker, Assert.Single(plan.Attackers).Attacker);
            var paid = game.Record<PermanentSacrificedEvent>();
            await game.RunTurnAsync(game.Alice);
            Assert.True(game.Bob.HasLost);
            Assert.Same(fodder, Assert.Single(paid).SacrificedCard);
            return;
        }

        // Let the same bot answer the offer even on the unfavorable board.
        game.SetTurn(game.Alice);
        LiveAttack.Declare(game.Alice, game.Bob, attacker);
        game.Services.EventBus.Publish(new CreatureAttacksEvent(attacker, game.Bob));
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        await game.ResolveAsync();
        Assert.Empty(sacrifices);
        Assert.True(BlockLegality.CanBlock(blocker, attacker, game.Services.Effects));
    }

    // CR 802.1: the attack that kills one opponent taps the bot's only creature under the eyes of another.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ThePaidKillIsNotWorthDyingToAnotherOpponent(bool client, bool answered)
    {
        using var game = New(4);
        var attacker = (Permanent)game.Place(game.Alice, "Bloodmist Infiltrator");
        attacker.ClearSummoningSickness();
        TokenFactory.CreateCopies((Permanent)game.Place(game.Bob, "Memnite", ZoneType.Graveyard), game.Alice, 1, game.Services.Zones);
        game.Place(game.Bob, "Colossal Dreadmaw");
        game.Bob.LifeTotal = 3;
        game.Alice.LifeTotal = 12;
        if (answered) for (var i = 0; i < 2; i++) game.Place(game.Carol, "Colossal Dreadmaw");

        var request = new AttackRequest(game.Alice, [attacker], game.Players, game.Services.Effects);
        var plan = await Bot(game, client).DeclareAttackersAsync(game.Context(game.Alice).Declaring(request), [attacker]);

        Assert.Equal(!answered, plan.Attackers.Any(attack => attack.DefendingPlayerOrPlaneswalker == game.Bob));
    }

    // The defender chumps both attackers, keeps its only flying blocker for the flyer, or is dead to the attack without a payment.
    [Theory]
    [InlineData("Trample", "", 8, 5, false)]
    [InlineData("Trample", "", 5, 5, true)]
    [InlineData("Flying", "Reach", 5, 3, false)]
    [InlineData("Flying", "", 5, 3, true)]
    public void AnAttackIsAKillOnlyThroughTheBestBlocks(string attack, string block, int life, int power, bool kills)
    {
        using var game = New(2);
        ((Permanent)game.Place(game.Alice, Kor)).Tap();
        ((Permanent)game.Place(game.Alice, "Memnite")).Tap();
        var first = Sized(game, game.Alice, power == 5 ? 4 : 3, 4, attack);
        var second = Sized(game, game.Alice, power == 5 ? 3 : 4, 3, "");
        Sized(game, game.Bob, 0, block == "Reach" ? 6 : 1, block);
        Sized(game, game.Bob, 0, 1, "");
        game.Bob.LifeTotal = life;
        var request = new AttackRequest(game.Alice, [first, second], game.Players, game.Services.Effects);
        var none = new CombatPlan([]);

        var plan = SacrificeAttackPolicy.Improve(game.Context(game.Alice).Declaring(request), none);

        Assert.Equal(kills ? 2 : 0, plan.Attackers.Count);
    }

    [Fact]
    public void AnAttackThatKillsWithItsOtherTriggersIsLeftAlone()
    {
        using var game = New(4);
        ((Permanent)game.Place(game.Alice, Kor)).Tap();
        ((Permanent)game.Place(game.Alice, "Memnite")).Tap();
        var fighters = Enumerable.Range(0, 4).Select(_ => Put(game, CardSubtype.Warrior)).ToArray();
        game.Bob.LifeTotal = 14;
        var request = new AttackRequest(game.Alice, fighters, game.Players, game.Services.Effects);
        var context = game.Context(game.Alice).Declaring(request);
        var none = new CombatPlan([]);
        Assert.Equal(4, SacrificeAttackPolicy.Improve(context, none).Attackers.Count);

        game.Place(game.Alice, "Shared Animosity");
        foreach (var other in game.Players.Skip(2)) other.LifeTotal = 100;

        Assert.Same(none, SacrificeAttackPolicy.Improve(context, none));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DeathSacrificeAndDrawTriggersWaitForThePump(int seats)
    {
        using var game = New(seats);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Kor);
        var warrior = Put(game, CardSubtype.Warrior);
        var payment = game.Place(game.Alice, "Grizzly Bears");
        var death = game.Place(game.Bob, "Falkenrath Noble");
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        var draw = game.Place(game.Alice, "Psychosis Crawler");
        var sacrifice = game.Place(game.Bob, "Mayhem Devil");
        game.Script(game.Bob).QueueTargets([game.Alice]);
        game.Script(game.Bob).QueueTargets([game.Alice]);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueChoice(_ => [payment]);

        var seen = new List<object>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is not TriggeredAbility a || a.Source != death && a.Source != draw && a.Source != sacrifice)
                return;
            Assert.Equal(4, warrior.GetEffectivePower());
            seen.Add(a.Source);
        });

        LiveAttack.Announce(LiveAttack.Declare(game.Alice, game.Bob, warrior));
        await game.ResolveAsync();

        Assert.Contains(death, seen);
        Assert.Contains(draw, seen);
        Assert.Contains(sacrifice, seen);
        Assert.Equal(3, seen.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfKorsTriggerChoosesAgainAfterKorLeaves(int seats)
    {
        using var game = New(seats);
        game.SetTurn(game.Alice);
        var kor = (Permanent)game.Place(game.Alice, Kor);
        var warrior = Put(game, CardSubtype.Warrior);
        var first = game.Place(game.Alice, "Grizzly Bears");
        var second = game.Place(game.Alice, "Goblin Piker");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueChoice(options => { Assert.Contains(second, options); return [first]; });
        game.Script(game.Alice).QueueChoice(options => { Assert.DoesNotContain(first, options); return [second]; });
        var hand = game.Alice.Zones.Hand.Count;

        LiveAttack.Announce(LiveAttack.Declare(game.Alice, game.Bob, warrior));
        using (game.Game.EnterScope())
        {
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
            var original = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
            OntoTheStack.CopyTriggeredMode(game.Services.Stack, original, game.Alice, game.Services.EventBus);
            game.Leave(kor, ZoneType.Exile);
        }
        await game.ResolveAsync();

        Assert.Equal(hand + 2, game.Alice.Zones.Hand.Count);
        Assert.Equal(6, warrior.GetEffectivePower());
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Brawl-Bash Ogre", false)]
    [InlineData("Brawl-Bash Ogre", true)]
    [InlineData("Ragefire Hellkite", false)]
    [InlineData("Ragefire Hellkite", true)]
    [InlineData("Dire Fleet Warmonger", false)]
    [InlineData("Dire Fleet Warmonger", true)]
    public async Task BothBotsPriceTheOtherPrintedCombatRewards(string source, bool client)
    {
        using var game = New(2);
        var attacker = (Permanent)game.Place(game.Alice, source);
        attacker.ClearSummoningSickness();
        var token = Assert.Single(TokenFactory.CreateCopies(
            (Permanent)game.Place(game.Bob, "Memnite", ZoneType.Graveyard), game.Alice, 1, game.Services.Zones));
        game.Bob.LifeTotal = source == "Dire Fleet Warmonger" ? 3 : attacker.GetEffectivePower() + 1;
        game.Place(game.Bob, "Grizzly Bears");
        game.SetAgent(game.Alice, Bot(game, client));
        if (source == "Dire Fleet Warmonger")
        {
            game.SetTurn(game.Alice, StepStateType.BeginningOfCombat);
            game.Services.EventBus.Publish(new StepStartedEvent(StepStateType.BeginningOfCombat, game.Alice));
        }
        else
        {
            game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
            LiveAttack.Declare(game.Alice, game.Bob, attacker);
            game.Services.EventBus.Publish(new CreatureAttacksEvent(attacker, game.Bob));
        }

        var sacrifices = game.Record<PermanentSacrificedEvent>();
        await game.ResolveAsync();

        Assert.Same(token, Assert.Single(sacrifices).SacrificedCard);
    }

    private static IPlayerAgent Bot(TestGame game, bool client) => client
        ? new BotPlayerAgent(game.Alice, new BotConfig("Burn", Strategy: "heuristic"))
        : new HeuristicBotAgent();

    private static TestGame New(int seats)
    {
        var deck = new TestSeat(Deck: ScenarioKit.Library);
        return new(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
    }

    private static Permanent Sized(TestGame game, Player player, int power, int toughness, string keyword)
    {
        var fighter = CardDefinition.Creature("Fixture Fighter", "", power, toughness).WithSubtypes(CardSubtype.Warrior);
        return (Permanent)game.Place(player, DefinitionBuild.Build(
            (keyword.Length == 0 ? fighter : fighter.WithKeyword(keyword)).Build(), player));
    }

    private static Permanent Put(TestGame game, params CardSubtype[] subtypes) =>
        (Permanent)game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Creature("Fixture Fighter", "", 2, 2)
            .WithSubtypes(subtypes).Build(), game.Alice));
}

[Trait("Category", "Guard")]
public sealed class SacrificeDrawAndPumpProofTests
{
    [Fact]
    public async Task ThePrintedLineDetectsChangesToEitherReward()
    {
        const string Kor = "Kor, Cause of Vengeance";
        var reading = Assert.Single(FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(Kor)).Reading;
        var proof = ProofRunner.For(new TriggeredLineProof());
        await proof.Baseline(reading);
        Assert.True(await proof.KillsLineRemoval(reading));
        foreach (var mutation in proof.Mutations(reading).Cast<LineReading>())
            Assert.True(await proof.Kills(reading, mutation), mutation.Parameters);
    }
}
