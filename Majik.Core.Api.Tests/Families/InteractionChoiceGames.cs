using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>When a counter or a turn-wide shield is worth its price to the bots, and what the shield covers.</summary>
[WholeCards.OwnCardRows("The rows are boards on which the engine's bot and the client's bot have to use or keep the ability.")]
public sealed class InteractionChoiceGames
{
    private static readonly bool[] BothBots = [false, true];

    // CR 510.4, 615.1: damage already dealt can't be prevented, and a creature first strike killed deals none.
    [Theory]
    [InlineData("harmless", false), InlineData("lethal", true), InlineData("poison", true)]
    [InlineData("another player is attacked", false), InlineData("own attack", false)]
    [InlineData("already prevented", false), InlineData("can't be prevented", false)]
    [InlineData("double strike", true), InlineData("after first strike", false), InlineData("before regular damage", true)]
    [InlineData("first striker kills the blocker", true), InlineData("first striker blocks", false)]
    public async Task TheBotsFogOnlyTheDamageThatIsStillToCome(string how, bool fogs)
    {
        foreach (var clientBot in BothBots)
        {
            using var game = EnteredThisTurnInAGameTests.NewGame(4);
            var you = game.Alice;
            var frog = game.Place(you, "Spore Frog");
            var attacking = how == "own attack" ? you : game.Players[^1];
            var defending = how is "own attack" or "another player is attacked" ? game.Bob : you;
            if (how == "poison") you.AddPoisonCounters(9);
            else if (how is not ("harmless" or "own attack" or "first striker kills the blocker" or "first striker blocks"))
                defending.LifeTotal = 2;
            if (how == "already prevented") game.Services.Replacements.Register(new PreventAllCombatDamageShield());
            if (how == "can't be prevented") game.Services.Replacements.RegisterSuppressor(new DamageCantBePreventedThisTurn());
            var attacker = (Permanent)game.Place(attacking, how switch
            {
                "poison" => "Blighted Agent",
                "double strike" => "Fencing Ace",
                "after first strike" or "first striker kills the blocker" => "White Knight",
                _ => "Grizzly Bears",
            });
            var blocker = how switch
            {
                "first striker kills the blocker" => (Permanent)game.Place(defending, "Goldnight Redeemer"),
                "first striker blocks" => (Permanent)game.Place(defending, "White Knight"),
                _ => null,
            };
            if (how == "first striker kills the blocker")
                DamageFunnel.Deal(blocker!, blocker!.GetEffectiveToughness() - 1, attacker, bus: game.Services.Replacements);
            game.SetTurn(attacking, StepStateType.DeclareAttackers);
            var combat = LiveAttack.Declare(attacking, defending, attacker);
            var striker = attacker;
            if (how == "before regular damage")
            {
                striker = (Permanent)game.Place(attacking, "White Knight");
                LiveAttack.Declare(attacking, defending, striker);
            }

            if (blocker is null) LiveAttack.NoBlocks(attacking);
            else LiveAttack.Block(blocker, attacker);
            var between = how is "after first strike" or "before regular damage";
            game.SetTurn(attacking, between ? StepStateType.CombatDamage : StepStateType.DeclareBlockers);
            if (between)
            {
                combat.StartFirstStrike([striker.Ref]);
                combat.MarkDamageStepDealt();
            }

            Assert.Equal(fogs, await Uses(game, clientBot) == frog);
        }
    }

    [Fact]
    public async Task TheBotsDoNotSpendASecondAnswerWhileTheFirstWaits()
    {
        foreach (var clientBot in BothBots)
            foreach (var fog in BothBots)
            {
                using var game = EnteredThisTurnInAGameTests.NewGame(4);
                var you = game.Alice;
                var foe = game.Bob;
                foreach (var name in fog ? new[] { "Spore Frog", "Kami of False Hope" } : ["Deathgrip", "Deathgrip"]) game.Place(you, name);
                for (var i = 0; i < 6; i++) game.Place(you, "Swamp");
                game.SetTurn(foe);
                if (fog)
                {
                    you.LifeTotal = 2;
                    var attacker = (Permanent)game.Place(foe, "Hill Giant");
                    LiveAttack.Declare(foe, you, attacker);
                    LiveAttack.NoBlocks(foe);
                    game.SetTurn(foe, StepStateType.DeclareBlockers);
                }
                else await Put(game, foe, "Craw Wurm", "4GG");

                var bot = Bot(you, clientBot);
                var first = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
                game.SetAgent(you, bot);
                Assert.True(await game.ActAsync(you, first));
                Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
            }
    }

    // CR 603.3d: the trigger takes the bot's own spell when nothing else is there.
    [Theory]
    [InlineData("Mystic Snake"), InlineData("Voracious Greatshark")]
    public async Task TheBotsKeepACounteringCreatureForAnOpponentsSpell(string name)
    {
        foreach (var clientBot in BothBots)
            foreach (var caster in new[] { "nobody", "you", "opponent" })
            {
                using var game = EnteredThisTurnInAGameTests.NewGame(4);
                var you = game.Alice;
                for (var i = 0; i < 3; i++) { game.Place(you, "Island"); game.Place(you, "Forest"); }
                var card = game.Place(you, name, ZoneType.Hand);
                game.SetTurn(caster == "opponent" ? game.Bob : you, turn: 6);
                if (caster != "nobody") await Put(game, caster == "you" ? you : game.Bob, "Craw Wurm", "4GG");

                var action = await Bot(you, clientBot).ChoosePriorityActionAsync(game.Context(you));
                Assert.Equal(caster == "opponent", action is PriorityAction.CastSpell cast && cast.Card == card);
            }
    }

    // CR 113.7a: the source of a countered ability can use it again, so only what it cost is gone.
    [Theory]
    [InlineData("Onyx Goblet", false), InlineData("Royal Assassin", true), InlineData("Evolving Wilds", true)]
    public async Task TheBotsCounterAnAbilityThatTookOrTakesACard(string name, bool counters)
    {
        foreach (var clientBot in BothBots)
        {
            using var game = EnteredThisTurnInAGameTests.NewGame(4);
            var you = game.Alice;
            var foe = game.Bob;
            var guildmage = game.Place(you, "Azorius Guildmage");
            var angel = (Permanent)game.Place(you, "Serra Angel");
            angel.Tap();
            for (var i = 0; i < 3; i++) game.Place(you, "Island");
            var source = (Permanent)game.Place(foe, name);
            source.ClearSummoningSickness();
            game.SetTurn(foe);
            object[] targets = name switch { "Royal Assassin" => [angel], "Onyx Goblet" => [you], _ => [] };
            Assert.True(await game.ActivateAsync(foe, source.Abilities.OfType<IActivatedAbility>().First(a => a is not IManaAbility), targets));

            Assert.Equal(counters, await Uses(game, clientBot) == guildmage);
        }
    }

    // CR 615.6: one shield covers every combat of the turn with whatever joins it, and nothing that follows from damage happens.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OneFogCoversBothCombatsAndOnlyThisTurn(int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var frog = (Permanent)game.Place(you, "Spore Frog");
        var lifelinker = (Permanent)game.Place(foe, "Vampire Nighthawk");
        var thief = (Permanent)game.Place(foe, "Scroll Thief");
        var blocked = (Permanent)game.Place(foe, "Hill Giant");
        var blocker = (Permanent)game.Place(you, "Grizzly Bears");
        foreach (var player in new[] { foe, foe, you }) game.Place(player, "Forest", ZoneType.Library);
        game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        game.Script(you).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
            new PriorityAction.ActivateAbility(Assert.Single(frog.Abilities.OfType<IActivatedAbility>()), []));
        Permanent? late = null;
        var combats = 0;
        void Untap()
        {
            foreach (var creature in new[] { lifelinker, thief, blocked })
                if (creature.IsTapped) creature.Untap();
        }
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType != StepStateType.EndOfCombat) return;
            Untap();
            if (++combats != 1) return;
            late = game.Enter(foe, (Permanent)game.Game.CreateCard(foe, "Craw Wurm"));
            late.ClearSummoningSickness();
        });
        for (var i = 0; i < 2; i++)
        {
            game.Script(foe).QueueAttackers(_ => new CombatPlan([.. new[] { lifelinker, thief, blocked, late }.OfType<Permanent>()
                .Select(creature => new AttackerDeclaration(creature, you))]));
            game.Script(you).QueueBlockers(new BlockPlan([new(blocker, blocked)]));
        }

        var life = you.LifeTotal;
        var theirs = foe.LifeTotal;
        var hand = foe.Zones.Hand.Count;
        await game.RunTurnAsync(foe);
        Assert.Equal(2, combats);
        Assert.Equal((life, theirs, hand + 1), (you.LifeTotal, foe.LifeTotal, foe.Zones.Hand.Count));
        Assert.Equal(ZoneType.Battlefield, blocker.Zone);

        Untap();
        game.Script(foe).QueueAttackers(new CombatPlan([new(lifelinker, you)]));
        game.Script(you).QueueBlockers(new BlockPlan([]));
        await game.RunTurnAsync(foe, 6);
        Assert.Equal((life - 2, theirs + 2), (you.LifeTotal, foe.LifeTotal));
    }

    // CR 608.2b, 608.2h: a source that is gone is judged as it was; one removed from combat was no longer blocked (CR 506.4).
    [Theory]
    [InlineData("stays", true), InlineData("dies", true), InlineData("returns", true)]
    [InlineData("removed from combat", false), InlineData("removed from combat, then dies", false)]
    public async Task KnightOfDuskRemembersWhatBlockedIt(string how, bool destroys)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var you = game.Alice;
        var knight = (Permanent)game.Place(you, "Knight of Dusk");
        var other = (Permanent)game.Place(you, "Grizzly Bears");
        var target = (Permanent)game.Place(game.Bob, "Hill Giant");
        var second = (Permanent)game.Place(game.Bob, "Craw Wurm");
        var elsewhere = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(you, StepStateType.DeclareBlockers);
        LiveAttack.Declare(you, game.Bob, knight, other);
        LiveAttack.Block(target, knight);
        LiveAttack.Block(second, knight);
        LiveAttack.Block(elsewhere, other);
        game.AddMana(you, "BB");
        Assert.True(await game.ActivateAsync(you, Assert.Single(knight.Abilities.OfType<IActivatedAbility>()), target));
        Assert.Equal(new object[] { target, second }.ToHashSet(), game.Script(you).TargetRequestsSeen[^1].LegalCandidates.ToHashSet());

        if (how.StartsWith("removed", StringComparison.Ordinal))
            using (game.Game.EnterScope()) knight.RemoveFromCombat();
        if (how is "returns" || how.EndsWith("dies", StringComparison.Ordinal)) ScenarioKit.Leave(game, knight);
        if (how == "returns") game.Services.Zones.MoveCardTo(knight, ZoneType.Battlefield);
        await game.ResolveAsync();

        Assert.Equal(destroys ? ZoneType.Graveyard : ZoneType.Battlefield, target.Zone);
        Assert.All([second, elsewhere], creature => Assert.Equal(ZoneType.Battlefield, creature.Zone));
    }

    // CR 118.3, 602.2b: only an untapped creature pays, and the source already pays {T} itself.
    [Theory]
    [InlineData("Devout Chaplain", "Elite Vanguard", 2, "Mind Stone")]
    [InlineData("Hand of Justice", "Eager Cadet", 3, "Grizzly Bears")]
    public async Task NeitherATappedCreatureNorTheSourceIsOneOfTheOthers(string name, string payer, int needed, string victim)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, name);
        source.ClearSummoningSickness();
        var target = game.Place(game.Bob, victim);
        var ability = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        for (var i = 1; i < needed; i++) game.Place(you, payer);
        ((Permanent)game.Place(you, payer)).Tap();
        Assert.False(await game.ActivateAsync(you, ability, target));
        Assert.False(source.IsTapped);
        game.Script(you).DiscardQueuedAnswers();
        game.Place(you, payer);

        Assert.True(await game.ActivateAsync(you, ability, target));
        await game.ResolveAsync();
        Assert.NotEqual(ZoneType.Battlefield, target.Zone);
    }

    private static IPlayerAgent Bot(Player player, bool clientBot) =>
        clientBot ? BotSeat.Create(player, "Midrange", seed: 1) : new HeuristicBotAgent();

    private static async Task<object?> Uses(TestGame game, bool clientBot) =>
        await Bot(game.Alice, clientBot).ChoosePriorityActionAsync(game.Context(game.Alice)) is PriorityAction.ActivateAbility use
            ? use.Ability.Source : null;

    private static async Task<Spell> Put(TestGame game, Player player, string name, string mana)
    {
        var card = game.Place(player, name, ZoneType.Hand);
        card.AddAbility(new KeywordAbility("Flash", card, player));
        return await CannotBeCounteredGames.Cast(game, player, card, mana);
    }
}
