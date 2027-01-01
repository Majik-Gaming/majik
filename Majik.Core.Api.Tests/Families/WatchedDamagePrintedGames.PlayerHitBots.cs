using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class WatchedDamagePrintedGames
{
    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task BothBotsCastSigilOnTheirOwnDealer(int seats, bool engineBot)
    {
        using var game = Table.New(deck: Library, atLeast: seats);
        var you = game.Alice;
        var attacker = new WatchedCreatureFixtures.Creature(Power: 4).Place(game, you);
        attacker.ClearSummoningSickness();
        attacker.AddAbility(new KeywordAbility("Flying", attacker, you));
        var other = new WatchedCreatureFixtures.Creature(Power: 2).Place(game, you);
        other.ClearSummoningSickness();
        var foe = new WatchedCreatureFixtures.Creature(Power: 6).Place(game, game.Bob);
        var aura = game.Place(you, Printed(game, you, "Sigil of Sleep"), ZoneType.Hand);
        game.AddMana(you, "{U}");
        game.SetTurn(you);
        var bot = DamageBot(game, engineBot);

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(aura, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Same(attacker, ((Permanent)aura).AttachedTo);

        DamageFunnel.Deal(game.Bob, 1, attacker);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, foe.Zone);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task BothBotsHoldAnActivationThatCanOnlyDealPreventedDamage(int seats, bool engineBot)
    {
        using var game = Table.New(deck: Library, atLeast: seats);
        var you = game.Alice;
        var dragon = Ready(game, you, "Niv-Mizzet, Dracogenius");
        new WatchedCreatureFixtures.Creature(Toughness: 5).Place(game, game.Bob);
        new WatchedCreatureFixtures.Creature().Place(game, you);
        foreach (var player in game.Players)
            game.Place(player, "Forest", ZoneType.Library);
        game.AddMana(you, "{U}{R}");
        game.SetTurn(you, StepStateType.PreCombatMain);
        var bot = DamageBot(game, engineBot);
        var prevention = new LambdaReplacement<DamageIntent>((hit, _) => hit.Source == dragon, (_, _) => null);
        game.Services.Replacements.Register(prevention);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        game.Services.Replacements.Unregister(prevention);

        var drawn = game.Record<CardDrawnEvent>();
        var ping = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(dragon, ping.Ability.Source);
        Assert.True(await game.ActAsync(you, ping));
        await game.ResolveAsync();
        Assert.Same(you, Assert.Single(drawn).Player);
        Assert.Contains(game.Players.Where(player => player != you), player => player.LifeTotal == 19);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BothBotsLeaveTheLastCardForTheirNextTurn(bool engineBot)
    {
        using var game = Table.New(deck: ["Colossal Dreadmaw"], atLeast: 4);
        var optional = Ready(game, game.Alice, "Vedalken Heretic");
        var mandatory = Ready(game, game.Alice, "Thieving Otter");
        DamageBot(game, engineBot);

        DamageFunnel.Deal(game.Bob, 1, optional);
        await game.ResolveAsync();
        Assert.Single(game.Alice.Zones.Library.CardsView);
        Assert.Empty(game.Alice.Zones.Hand.CardsView);

        DamageFunnel.Deal(game.Bob, 1, mandatory);
        await game.ResolveAsync();
        Assert.Empty(game.Alice.Zones.Library.CardsView);
        Assert.Single(game.Alice.Zones.Hand.CardsView);
        Assert.False(game.Alice.HasLost);

        DamageFunnel.Deal(game.Bob, 1, mandatory);
        await game.ResolveAsync();
        Assert.True(game.Alice.HasLost);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task BothBotsBlockTheSmallerAttackerWhenItsPoisonWouldBeLethal(int seats, bool engineBot)
    {
        using var game = Table.New(deck: Library, atLeast: seats);
        var viper = Ready(game, game.Bob, "Marsh Viper");
        var large = new WatchedCreatureFixtures.Creature(Power: 5, Toughness: 5).Place(game, game.Bob);
        new WatchedCreatureFixtures.Creature(Power: 0, Toughness: 1).Place(game, game.Alice);
        game.Alice.AddPoisonCounters(8);
        viper.ClearSummoningSickness();
        large.ClearSummoningSickness();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(viper, game.Alice), new(large, game.Alice)]));
        var hits = game.Record<CombatDamageDealtEvent>();
        DamageBot(game, engineBot);

        await game.RunTurnAsync(game.Bob);

        Assert.False(game.Alice.HasLost);
        Assert.Equal(8, game.Alice.PoisonCounters);
        Assert.DoesNotContain(hits, hit => hit.SourceCard == viper && hit.TargetPlayer == game.Alice);
        Assert.Contains(hits, hit => hit.SourceCard == large && hit.TargetPlayer == game.Alice);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnOptionalBounceDoesNotGiveTheOpponentAnotherEntry(bool engineBot)
    {
        using var game = Table.New(deck: Library, atLeast: 4);
        var bearer = new WatchedCreatureFixtures.Creature().Place(game, game.Alice);
        var value = game.Place(game.Bob, "Elvish Visionary");
        var spell = game.Place(game.Alice, Printed(game, game.Alice, "Arm with Aether"), ZoneType.Hand);
        game.AddMana(game.Alice, "{2}{U}");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();
        DamageBot(game, engineBot);

        DamageFunnel.Deal(game.Bob, 1, bearer);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, value.Zone);
    }

    [Theory]
    [InlineData(37, true, "Thieving Otter", "Island")]
    [InlineData(71, false, "Hypnotic Specter", "Swamp")]
    public async Task ASeededFourBotGameCastsAndConnectsWithThePrintedDealer(
        int seed, bool engineBot, string name, string land)
    {
        var home = new TestSeat(Deck: Enumerable.Repeat(land, 16).ToArray());
        var away = new TestSeat(Life: 6, Deck: Enumerable.Repeat("Forest", 8).ToArray());
        using var game = new TestGame(home, away, away, seed, dave: away);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, (i % 2 == 0) == engineBot ? new HeuristicBotAgent()
                : new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, PrioritySearchEnabled: false)));
            new WatchedCreatureFixtures.Creature(Power: 1, Toughness: 1).Place(game, player);
            if (player != game.Alice) continue;
            for (var j = 0; j < 3; j++) game.Place(player, land);
        }

        var dealer = game.Place(game.Alice, Printed(game, game.Alice, name), ZoneType.Hand);
        var cast = game.Record<SpellCastEvent>();
        var damage = game.Record<CombatDamageDealtEvent>();
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        using var faults = EngineDiagnostics.Collect();
        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 36).WaitAsync(HangGuard.Bound);

        Assert.Empty(faults.Faults);
        Assert.NotNull(result.Winner);
        Assert.Contains(cast, entry => entry.Spell.Card == dealer && entry.Spell.Controller == game.Alice);
        Assert.Contains(damage, hit => hit.SourceCard == dealer && hit.TargetPlayer != null && hit.Amount > 0);
        Assert.Contains(firings, firing => firing.Ability.Source == dealer);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task BothBotsSendStalwartsDrawAwayFromTheirOwnEmptyLibrary(int seats, bool engineBot)
    {
        using var game = Table.New(deck: Library, atLeast: seats);
        var source = Ready(game, game.Alice, "Saltwater Stalwart");
        DamageBot(game, engineBot);
        var drawn = game.Record<CardDrawnEvent>();

        DamageFunnel.Deal(game.Bob, 2, source);
        await game.ResolveAsync();
        Assert.Same(game.Alice, Assert.Single(drawn).Player);

        foreach (var card in game.Alice.Zones.Library.GetCards().ToArray())
            game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Exile, game.Alice);
        DamageFunnel.Deal(game.Bob, 2, source);
        await game.ResolveAsync();

        Assert.False(game.Alice.HasLost);
        Assert.Equal(2, drawn.Count);
        Assert.NotSame(game.Alice, drawn[^1].Player);
    }

    [Theory]
    [InlineData("Goblin Lackey", true)]
    [InlineData("Goblin Lackey", false)]
    [InlineData("Warren Instigator", true)]
    [InlineData("Warren Instigator", false)]
    public async Task BothBotsPutInTheirBestGoblinFirst(string name, bool engineBot)
    {
        using var game = Table.New(deck: Library, atLeast: 4);
        var source = Ready(game, game.Alice, name);
        var small = game.Place(game.Alice, "Goblin Piker", ZoneType.Hand);
        var large = game.Place(game.Alice, "Siege-Gang Commander", ZoneType.Hand);
        DamageBot(game, engineBot);

        DamageFunnel.Deal(game.Bob, 1, source);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, large.Zone);
        Assert.Equal(ZoneType.Hand, small.Zone);

        DamageFunnel.Deal(game.Bob, 1, source);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, small.Zone);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task BothBotsSpendALandToKnockAPlayerOut(int seats, bool engineBot)
    {
        using var game = Table.New(deck: Library, atLeast: seats);
        game.Bob.LifeTotal = 5;
        for (var i = 0; i < 4; i++)
        {
            game.Place(game.Alice, "Mountain");
            new WatchedCreatureFixtures.Creature(Power: 4, Toughness: 4).Place(game, game.Bob).Tap();
        }
        var minotaur = Ready(game, game.Alice, "Ruinous Minotaur");
        minotaur.ClearSummoningSickness();
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        var bot = DamageBot(game, engineBot);

        var plan = await bot.DeclareAttackersAsync(game.Context(game.Alice), [minotaur]);

        var attack = Assert.Single(plan.Attackers);
        Assert.Same(minotaur, attack.Attacker);
        Assert.Same(game.Bob, attack.DefendingPlayerOrPlaneswalker);
    }

    private static IPlayerAgent DamageBot(TestGame game, bool engineBot)
    {
        IPlayerAgent bot = engineBot ? new HeuristicBotAgent()
            : new BotPlayerAgent(game.Alice, new BotConfig("Default", PrioritySearchEnabled: false));
        game.SetAgent(game.Alice, bot);
        return bot;
    }
}
