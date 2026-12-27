using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CombatDealerInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CopiesStillMakeTokensWhenTheirDealerWasDestroyed(int seats)
    {
        using var game = NewTable(seats);
        var you = game.Alice;
        var foe = game.Bob;
        var first = PlaceAttacker(game, CardDefinition.Creature("Protected raider", "", 1, 4)
            .WithKeyword("Hexproof").WithAbility(new ColorProtectionDef(ManaColor.White)));
        var second = Attacker(game, "Hexproof");
        await ScenarioKit.CastAndCopy(game, you, you, Card, "CCCW");
        var source = Assert.Single(you.Zones.Graveyard.GetCards(), card => card.Name == Card);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(source, ZoneType.Graveyard, ZoneType.Exile);
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        SandboxGame? fork = null;
        game.Script(foe).QueueAttackers(new CombatPlan([new(first, you), new(second, you)]));
        game.Script(foe).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var entry = Assert.IsType<StackEntry>(game.Services.Stack.TargetableEntries().First());
            var firing = Assert.IsType<RepeatingDelayedTriggeredAbility>(entry.Object);
            Assert.Empty(firing.Targets);
            OntoTheStack.CopyDelayed(game.Services.Stack, entry, foe, game.Services.EventBus);
            fork = SandboxGame.From(game.Players, new GameRandom(104), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
            Assert.True(fork.State.IsComplete);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(foe);

        Assert.Equal(4, firings.Count);
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Tokens(you, 4);
        Tokens(foe, 1);
        Assert.NotNull(fork);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(ZoneType.Graveyard, fork.State.CardMap[first.InstanceId].Zone);
        Assert.Equal(ZoneType.Graveyard, fork.State.CardMap[second.InstanceId].Zone);
        Tokens(fork.Game.Players[0], 4);
        Tokens(fork.Game.Players[1], 1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DoubleStrikeOnlyHitsAgainIfTheDealerSurvivesAndTokensAreDoubled(int seats)
    {
        using var game = NewTable(seats);
        var you = game.Alice;
        var foe = game.Bob;
        var destroyed = Attacker(game, "Double strike");
        var survives = Attacker(game, "Double strike", "Indestructible");
        await ScenarioKit.PutReplacement(game, you, "Anointed Procession");
        await ScenarioKit.Cast(game, you, Card, "CCCW");
        await game.ResolveAsync();

        await CombatDamageHits.Attack(game, foe, [destroyed, survives], 3, () => _ => { }, defender: you);

        Assert.Equal(17, you.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, destroyed.Zone);
        Assert.Equal(ZoneType.Battlefield, survives.Zone);
        Tokens(you, 6);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed.OfType<RepeatingDelayedTriggeredAbility>());
    }

    [Theory]
    [InlineData("blink")]
    [InlineData("sacrifice")]
    [InlineData("change control")]
    public async Task ADealerRemainsTheSameObjectOnlyAcrossAControlChange(string response)
    {
        using var game = NewTable(4);
        var you = game.Alice;
        var foe = game.Bob;
        var dealer = Attacker(game);
        var original = dealer.Ref;
        var blink = game.Place(foe, "Cloudshift", ZoneType.Hand);
        var sacrifice = game.Place(foe, "Village Rites", ZoneType.Hand);
        await ScenarioKit.Cast(game, you, Card, "CCCW");
        await game.ResolveAsync();
        game.Script(foe).QueueAttackers(new CombatPlan([new(dealer, you)]));
        game.Script(foe).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            if (response == "blink")
            {
                game.AddMana(foe, "W");
                game.Script(foe).QueueTargets([dealer]);
                return new PriorityAction.CastSpell(blink, []);
            }
            if (response == "sacrifice")
            {
                game.AddMana(foe, "B");
                game.Script(foe).QueueChoice(_ => [dealer]);
                return new PriorityAction.CastSpell(sacrifice, []);
            }
            dealer.ChangeController(game.Carol);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(foe);

        Assert.Equal(response == "blink" ? ZoneType.Battlefield : ZoneType.Graveyard, dealer.Zone);
        if (response == "blink")
        {
            Assert.Equal(ZoneType.Graveyard, blink.Zone);
            Assert.NotEqual(original, dealer.Ref);
        }
        if (response == "sacrifice") Assert.Equal(ZoneType.Graveyard, sacrifice.Zone);
        Tokens(you, 1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PreventedNoncombatAndOtherRecipientsDoNotCount(int seats)
    {
        using var game = NewTable(seats);
        var you = game.Alice;
        var foe = game.Bob;
        var attacker = Attacker(game);
        var other = Attacker(game);
        var walker = (Permanent)game.Place(you, "Jace Beleren");
        await ScenarioKit.Cast(game, you, Card, "CCCW");
        await game.ResolveAsync();
        using (game.Game.EnterScope())
        {
            DamageFunnel.Deal(you, 2, attacker, combat: false);
            DamageFunnel.Deal(walker, 1, attacker, combat: true);
            if (seats == 4) DamageFunnel.Deal(game.Carol, 1, attacker, combat: true);
        }
        await ScenarioKit.Cast(game, you, "Holy Day", "W");
        await game.ResolveAsync();
        game.Script(foe).QueueAttackers(new CombatPlan([new(attacker, you), new(other, you)]));
        await game.RunTurnAsync(foe);

        Assert.Equal(18, you.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, attacker.Zone);
        Assert.Equal(ZoneType.Battlefield, other.Zone);
        Tokens(you, 0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LethalDamageLeavesNothingForTheDepartedPlayer(int seats)
    {
        using var game = NewTable(seats);
        var you = game.Alice;
        var foe = game.Bob;
        var attacker = Attacker(game);
        using (game.Game.EnterScope()) DamageFunnel.Deal(you, 19, attacker, combat: false);
        await ScenarioKit.Cast(game, you, Card, "CCCW");
        await game.ResolveAsync();
        game.Script(foe).QueueAttackers(new CombatPlan([new(attacker, you)]));

        await game.RunTurnAsync(foe);

        Assert.True(you.HasLost);
        Assert.Equal(ZoneType.Battlefield, attacker.Zone);
        // CR 104.1. A duel ends at the lethal hit, before a further priority round or cleanup.
        if (seats > 2) Assert.Empty(game.Services.Triggers.WaitingOrDelayed.OfType<RepeatingDelayedTriggeredAbility>());
        Tokens(you, 0);
    }

    [Theory]
    [InlineData("heuristic", true, false)]
    [InlineData("heuristic", true, true)]
    [InlineData("heuristic", false, false)]
    [InlineData("mcts", true, false)]
    [InlineData("mcts", true, true)]
    [InlineData("mcts", false, false)]
    public async Task BotsOnlySpendTheSpellOnSurvivableIncomingCombat(string strategy, bool attacking, bool lethal)
    {
        using var game = NewTable(2);
        var you = game.Alice;
        var foe = game.Bob;
        var attacker = Attacker(game);
        if (lethal)
            using (game.Game.EnterScope()) DamageFunnel.Deal(you, 19, attacker, combat: false);
        var spell = game.Place(you, Card, ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(you, "Plains");
        game.SetAgent(you, Majik.Bot.BotSeat.Create(you, "Burn", 1, strategy));
        if (attacking)
            game.Script(foe).QueueAttackers(new CombatPlan([new(attacker, you)]));
        var casts = game.Record<SpellCastEvent>();

        await game.RunTurnAsync(attacking ? foe : you);

        if (attacking && !lethal)
        {
            Assert.Same(spell, Assert.Single(casts).Spell.Card);
            Assert.Equal(ZoneType.Graveyard, attacker.Zone);
            Tokens(you, 1);
        }
        else
        {
            Assert.Empty(casts);
            Tokens(you, 0);
        }
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task BotsCanWaitForABlockToMakeTrampleSurvivable(string strategy)
    {
        using var game = NewTable(2);
        var you = game.Alice;
        var foe = game.Bob;
        var trampler = PlaceAttacker(game, CardDefinition.Creature("Fixture trampler", "", 21, 21)
            .WithKeyword("Trample"));
        game.Services.Effects.Register(AbilityEffects.Grant(trampler, CombatAbilities.AllAbleBlockers));
        var blocker = game.Place(you, "Grizzly Bears");
        var spell = game.Place(you, Card, ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(you, "Plains");
        game.SetAgent(you, Majik.Bot.BotSeat.Create(you, "Burn", 1, strategy));
        game.Script(foe).QueueAttackers(new CombatPlan([new(trampler, you)]));

        await game.RunTurnAsync(foe);

        Assert.Equal(1, you.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, blocker.Zone);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(ZoneType.Graveyard, trampler.Zone);
        Tokens(you, 1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ThePermanentWatchesItsCurrentControllerAndItsFiringOutlivesIt(int seats)
    {
        using var game = NewTable(seats);
        var you = game.Alice;
        var foe = game.Bob;
        var frame = TriggerProductGame.Frame(Head, SpiritInstructions);
        var definition = CardDefinition.Creature("Fixture watcher", "", 2, 4).WithAbility(frame).Build();
        var source = (Permanent)game.Place(foe, DefinitionBuild.Build(definition, foe));
        using (game.Game.EnterScope()) source.ChangeController(you);
        var dealer = Attacker(game);
        game.Script(foe).QueueAttackers(new CombatPlan([new(dealer, you)]));
        game.Script(foe).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Same(you, firing.Controller);
            ScenarioKit.Leave(game, source, ZoneType.Exile);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(foe);

        Assert.Equal(ZoneType.Graveyard, dealer.Zone);
        Assert.Equal(ZoneType.Exile, source.Zone);
        var token = Assert.Single(you.Zones.Battlefield.GetCards().OfType<Permanent>(), card => card.IsToken);
        Assert.Equal((1, 1), (token.GetEffectivePower(), token.GetEffectiveToughness()));
        Assert.Contains(CardSubtype.Spirit, token.Subtypes);
        Assert.True(CombatAbilities.HasFlying(token));
    }

    private const string SpiritInstructions = "destroy that creature. Create a 1/1 white and black Spirit creature token with flying";

    [Fact]
    public void BothPrintedJoinsRoundTripAndTheDelayedFrameHasNoTargets()
    {
        var grammar = Grammar.Engine.Start();
        const string text = "Until end of turn, whenever a creature deals combat damage to you, destroy that creature and create a 2/1 red Klingon Warrior creature token with haste";
        var repeat = grammar.Read<EffectDef.RepeatThisTurn>(NodeKind.Effect, new Phrase(text));
        Assert.NotNull(repeat);
        Assert.Empty(repeat.Trigger.Targets);
        Assert.Equal("until" + text[5..], grammar.Render(NodeKind.Effect, repeat));
        Assert.Null(grammar.Read<EffectDef.RepeatThisTurn>(NodeKind.Effect, new Phrase(text.Replace("combat damage", "damage"))));

        var frame = TriggerProductGame.Frame(Head, SpiritInstructions);
        Assert.Empty(frame.Targets);
        Assert.Equal(Head + ", " + SpiritInstructions + ".", grammar.Render(NodeKind.Ability, frame));
    }

    private static TestGame NewTable(int seats)
    {
        var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        game.SetTurn(game.Bob, turn: 2);
        return game;
    }

    private static Permanent Attacker(TestGame game, params string[] keywords)
    {
        var fixture = CardDefinition.Creature("Fixture Raider", "", 1, 4);
        foreach (var keyword in keywords) fixture.WithKeyword(keyword);
        return PlaceAttacker(game, fixture);
    }

    private static Permanent PlaceAttacker(TestGame game, CardDefinitionBuilder fixture)
    {
        var attacker = (Permanent)game.Place(game.Bob, DefinitionBuild.Build(fixture.Build(), game.Bob));
        attacker.ClearSummoningSickness();
        return attacker;
    }

    private static void Tokens(Player player, int count)
    {
        var tokens = player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(count, tokens.Length);
        Assert.All(tokens, token =>
        {
            Assert.Equal((2, 1), (token.GetEffectivePower(), token.GetEffectiveToughness()));
            Assert.Contains(CardSubtype.Klingon, token.Subtypes);
            Assert.Contains(CardSubtype.Warrior, token.Subtypes);
            Assert.Equal(ManaColor.Red, Assert.Single(token.GetEffectiveColors()));
            Assert.True(CombatAbilities.HasHaste(token));
        });
    }
}
