using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class BoundTokenCountsInAGameTests
{
    [Theory]
    [InlineData(2, false, 3)]
    [InlineData(4, false, 3)]
    [InlineData(2, true, 1)]
    [InlineData(4, true, 1)]
    public async Task KrenkoCountsPowerAfterPlacementOrFromItsOldIncarnation(int seats, bool blink, int count)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var krenko = (Permanent)game.Place(you, "Krenko, Tin Street Kingpin");
        var original = krenko.Ref;
        game.Place(you, "Hardened Scales");
        krenko.ClearSummoningSickness();
        game.SetTurn(you);

        await DefendingPlayerDamageInAGameTests.Declare(game, you, (krenko, foe));
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        if (blink)
        {
            game.Leave(krenko, ZoneType.Exile);
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(krenko, ZoneType.Exile, ZoneType.Battlefield, you);
            Assert.NotEqual(original, krenko.Ref);
        }
        await game.ResolveAsync();

        Assert.Equal(blink ? 0 : 2, krenko.Counters.Count(CounterType.PlusOnePlusOne));
        Batch(game, count, "Goblin Token", CardSubtype.Goblin, ManaColor.Red, 1, 1);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task MonkeyCageSacrificesBeforeMakingMonkeysAndRemembersTheEntrant(int seats, bool entrantLeft)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var cage = game.Place(you, "Monkey Cage");
        game.SetTurn(you);
        var moves = game.Record<CardMovedEvent>();
        var entrant = await game.EnterAsync(foe, "Hill Giant");
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        if (entrantLeft) game.Leave(entrant, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, cage.Zone);
        var sacrifice = Assert.Single(moves, move => move.Card == cage && move.ToZone == ZoneType.Graveyard);
        var tokens = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.ArrivedCard is Permanent { IsToken: true }).ToArray();
        Assert.Equal(4, tokens.Length);
        Assert.True(moves.ToList().IndexOf(sacrifice) < moves.ToList().IndexOf(tokens[0]));
        Assert.NotNull(Assert.Single(tokens.Select(move => move.Simultaneous).Distinct()));
        Batch(game, 4, "Monkey Token", CardSubtype.Monkey, ManaColor.Green, 2, 2);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 2)]
    public async Task HoardHaulerMakesOneTreasurePerArtifactOfThePlayerItHits(int seats, int artifactCount)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var hauler = (Permanent)game.Place(you, "Hoard Hauler");
        var pilot = game.Place(you, "Hill Giant");
        game.Place(you, "Forest", ZoneType.Library);
        game.Place(you, "Sol Ring");
        foreach (var bystander in game.Players.Where(player => player != you && player != foe))
            game.Place(bystander, "Sol Ring");
        game.Place(foe, "Grizzly Bears");
        for (var i = 0; i < artifactCount; i++) game.Place(foe, "Memnite");

        var crew = Assert.Single(hauler.EffectiveAbilities.OfType<ActivatedAbility>());
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.ActivateAbility(crew, []));
        game.Script(you).QueueChoice(options => [Assert.Single(options, candidate => candidate == pilot)]);
        game.Script(you).QueueAttackers(new CombatPlan([new(hauler, foe)]));
        var damage = game.Record<CombatDamageDealtEvent>();
        await game.RunTurnAsync(you);

        Assert.Equal(5, Assert.Single(damage, hit => hit.SourceCard == hauler).Amount);
        Assert.Equal(15, foe.LifeTotal);
        var tokens = game.Players.SelectMany(player => player.Zones.Battlefield.CardsView)
            .OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(artifactCount, tokens.Length);
        Assert.All(tokens, token =>
        {
            Assert.Equal("Treasure Token", token.Name);
            Assert.Same(you, token.Controller);
        });
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task ProsshCountsTheManaActuallySpentEvenWhenTheSpellIsCountered(int seats, bool countered)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.SetTurn(you);
        var tax = game.Place(foe, "Sphere of Resistance");
        var card = await ScenarioKit.Cast(game, you, "Prossh, Skyraider of Kher", "4BRG");
        var original = Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top);
        Assert.Equal(7, original.ManaSpent.Total);
        game.Leave(tax, ZoneType.Graveyard);
        if (countered) await ScenarioKit.Cast(game, foe, "Counterspell", "UU", original);
        await game.ResolveAsync();

        var tokens = Batch(game, 7, "Kobolds of Kher Keep", CardSubtype.Kobold, ManaColor.Red, 0, 1);
        Assert.Equal(countered ? ZoneType.Graveyard : ZoneType.Battlefield, card.Zone);
        if (countered) return;

        var dragon = Assert.IsAssignableFrom<Permanent>(card);
        Assert.True(dragon.HasEffectiveKeyword("Flying"));
        var pump = Assert.Single(dragon.Abilities.OfType<ActivatedAbility>());
        game.Script(you).QueueFromBattlefield(tokens[0]);
        Assert.True(await game.ActivateAsync(you, pump));
        await game.ResolveAsync();
        Assert.Equal(6, dragon.GetEffectivePower());
        Assert.Equal(5, dragon.GetEffectiveToughness());
        Assert.Equal(6, you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(body => body.IsToken));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task NadierCountsEachOfItsControllersDepartingTokensAndUsesItsLastPower(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var nadier = (Permanent)game.Place(you, "Nadier, Agent of the Duskenel");
        var bear = game.Place(you, "Grizzly Bears");
        await ScenarioKit.Cast(game, you, "Raise the Alarm", "1W");
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, foe, "Raise the Alarm", "1W");
        await game.ResolveAsync();

        var yours = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(body => body.IsToken).ToArray();
        var theirs = foe.Zones.Battlefield.CardsView.OfType<Permanent>().Where(body => body.IsToken).ToArray();
        Assert.Equal(2, yours.Length);
        Assert.Equal(2, theirs.Length);
        using (var scope = game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([.. yours.Concat(theirs).Select(token => new ZoneMove(token, ZoneType.Exile)),
                new ZoneMove(bear, ZoneType.Graveyard)]);
        await game.ResolveAsync();
        Assert.Equal(2, nadier.Counters.Count(CounterType.PlusOnePlusOne));

        game.Leave(nadier, ZoneType.Exile);
        await game.ResolveAsync();
        Batch(game, 5, "Elf Warrior Token", CardSubtype.Elf, ManaColor.Green, 1, 1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HomaridSpawningBedPaysWithAControlledBlueCreatureBeforeMakingItsBatch(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var bed = (Permanent)game.Place(you, "Homarid Spawning Bed");
        var ability = Assert.Single(bed.Abilities.OfType<ActivatedAbility>());
        var bear = game.Place(you, "Grizzly Bears");
        var opposing = game.Place(game.Players[^1], "Wind Drake");
        game.AddMana(you, "1UU");
        Assert.False(await game.ActivateAsync(you, ability));

        var paid = game.Place(you, "Wind Drake");
        game.Script(you).QueueFromBattlefield(options =>
        {
            Assert.Same(paid, Assert.Single(options));
            return paid;
        });
        Assert.True(await game.ActivateAsync(you, ability));
        Assert.Equal(ZoneType.Graveyard, paid.Zone);
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
        Assert.Equal(ZoneType.Battlefield, opposing.Zone);
        await game.ResolveAsync();

        Batch(game, 3, "Camarid Token", CardSubtype.Camarid, ManaColor.Blue, 1, 1);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BotsUseTheTokenRiderOnAnUncounterableOpposingSpell(int seats, bool shipped)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.SetTurn(foe);
        var tyrant = await ScenarioKit.Cast(game, foe, "Carnage Tyrant", "4GG");
        var deny = game.Place(you, "Access Denied", ZoneType.Hand);
        game.AddMana(you, "3UU");
        IPlayerAgent bot = shipped ? new BotPlayerAgent(you, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent();
        game.SetAgent(you, bot);

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(deny, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, tyrant.Zone);
        Assert.Equal(6, you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken && card.Name == "Thopter Token"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsKeepAccessDeniedWhenOnlyTheirOwnSpellCanSupplyTheTokens(bool shipped)
    {
        using var game = NewGame(4);
        var you = game.Alice;
        game.SetTurn(you);
        await ScenarioKit.Cast(game, you, "Hill Giant", "3R");
        var deny = game.Place(you, "Access Denied", ZoneType.Hand);
        game.AddMana(you, "3UU");
        IPlayerAgent bot = shipped ? new BotPlayerAgent(you, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent();

        Assert.Equal(PriorityAction.Pass, await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Equal(ZoneType.Hand, deny.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BotsSpendOnGobyMerfolkOnlyWhenTheBatchPaysForTheSpell(int seats, bool shipped)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, "Grizzly Bears");
        game.Place(game.Players[^1], "Destiny Spinner");
        for (var i = 0; i < 6; i++) game.Place(you, "Island", ZoneType.Library);
        var goby = game.Place(you, "Grandmother Goby", ZoneType.Hand);
        game.AddMana(you, "2UU");
        IPlayerAgent bot = shipped ? new BotPlayerAgent(you, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent();
        game.SetAgent(you, bot);

        var creatureCast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(goby, creatureCast.Card);
        Assert.True(await game.ActAsync(you, creatureCast));
        await game.ResolveAsync();

        var opt = game.Place(you, "Opt", ZoneType.Hand);
        game.AddMana(you, "2UU");
        Assert.Equal(PriorityAction.Pass, await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Equal(ZoneType.Hand, opt.Zone);

        game.Place(you, "Island");
        var concentrate = game.Place(you, "Concentrate", ZoneType.Hand);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(concentrate, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, concentrate.Zone);
        Batch(game, 4, "Merfolk Token", CardSubtype.Merfolk, ManaColor.Blue, 1, 1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void GobysCastPolicyAllocatesNothingWithoutAQualifyingWatcher(int battlefieldCount)
    {
        using var game = NewGame(4);
        var you = game.Alice;
        for (var i = 0; i < battlefieldCount; i++) game.Place(you, "Grizzly Bears");
        var opt = game.Place(you, "Opt", ZoneType.Hand);
        var question = new CastHoldQuestion(game.Context(you), you, opt, null);
        var policy = new HoldCounteredForTokens();
        var held = false;
        using var scope = game.Game.EnterScope();
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);

        AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 100; i++) held |= policy.Holds(ref question);
        }).AtMost(0);

        Assert.False(held);
        Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
    }

    private static TestGame NewGame(int seats) =>
        new(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);

    private static Permanent[] Batch(TestGame game, int count, string name, CardSubtype subtype, ManaColor color,
        int power, int toughness)
    {
        var tokens = game.Players.SelectMany(player => player.Zones.Battlefield.CardsView).OfType<Permanent>()
            .Where(card => card.IsToken).ToArray();
        Assert.Equal(count, tokens.Length);
        Assert.All(tokens, token =>
        {
            Assert.Equal(name, token.Name);
            Assert.Same(game.Alice, token.Owner);
            Assert.Same(game.Alice, token.Controller);
            Assert.Contains(subtype, token.GetEffectiveSubtypes());
            Assert.Equal(color, Assert.Single(CardColors.GetColors(token)));
            Assert.Equal((power, toughness), (token.GetEffectivePower(), token.GetEffectiveToughness()));
        });
        return tokens;
    }
}
