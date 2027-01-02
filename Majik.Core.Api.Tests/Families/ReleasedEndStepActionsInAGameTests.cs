using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Plays each delayed departure and changes control, object identity, protection and turn timing.")]
[Trait("NotAGuard", "plays fixed scenarios for named cards")]
public sealed class ReleasedEndStepActionsInAGameTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Dragon Mask", true)]
    [InlineData("Krovikan Elementalist", true)]
    [InlineData("Lowland Oaf", true)]
    [InlineData("Mogg Cannon", true)]
    [InlineData("Crazed Armodon", false)]
    [InlineData("Deathknell Kami", false)]
    [InlineData("Pyric Salamander", false)]
    [InlineData("Rakalite", false)]
    public async Task ADelayedActionWaitsThroughThisEndStepAndOnlyNamesTheOriginalObject(string name, bool namesATarget)
    {
        using var game = Table.New(atLeast: 4);
        var (source, line, ability, play) = Arrange(game, name);
        await play.Play(game, game.Alice, source, ability, line, nextTurn: true, blink: true, sourceLeaves: namesATarget);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Crazed Armodon")]
    [InlineData("Deathknell Kami")]
    [InlineData("Dragon Mask")]
    [InlineData("Krovikan Elementalist")]
    [InlineData("Lowland Oaf")]
    [InlineData("Mogg Cannon")]
    [InlineData("Pyric Salamander")]
    [InlineData("Rakalite")]
    public async Task OnControlChangeSacrificeFailsButDestroyAndReturnStillAct(string name)
    {
        using var game = Table.New(atLeast: 4);
        var (source, line, ability, play) = Arrange(game, name);
        await play.Play(game, game.Alice, source, ability, line, control: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MoggCannonRespectsBothWaysToSurviveDestroy(bool regenerate)
    {
        using var game = Table.New(atLeast: 4);
        var (source, line, ability, play) = Arrange(game, "Mogg Cannon");
        await play.Play(game, game.Alice, source, ability, line, indestructible: !regenerate, regenerate: regenerate);
    }

    [Theory]
    [InlineData("Pyric Salamander")]
    [InlineData("Dragon Mask")]
    [InlineData("Mogg Cannon")]
    public async Task TwoActivationsSetTwoTriggersButOnlyOneObjectLeaves(string name)
    {
        using var game = Table.New(atLeast: 4);
        var (source, line, ability, play) = Arrange(game, name);
        await play.Play(game, game.Alice, source, ability, line, repeat: true);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CrazedArmodonLimitFollowsThePermanentAcrossControlChange(int seats)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var (source, _, ability, _) = Arrange(game, "Crazed Armodon");
        game.SetTurn(you, turn: 2);
        game.AddMana(you, "GG");
        Assert.True(await game.ActivateAsync(you, ability));
        await game.ResolveAsync();
        Assert.False(await game.ActivateAsync(you, ability));
        source.ChangeController(foe);
        game.AddMana(foe, "G");
        Assert.False(await game.ActivateAsync(foe, ability));
        Assert.Equal(1, foe.ManaPool.Total);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
    }

    [Theory]
    [InlineData(null, 2)]
    [InlineData("Grizzly Bears", 4)]
    [InlineData("Chandra Nalaar", 4)]
    [InlineData("Invasion of Gobakhan", 4)]
    public async Task RakaliteShieldsEachKindOfTargetTwiceEvenWhenTheArtifactLeaves(string? recipient, int seats)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var (source, _, ability, _) = Arrange(game, "Rakalite");
        object target = recipient is null ? you : await game.EnterAsync(you, recipient);
        var dealer = game.Place(foe, "Hill Giant");
        game.SetTurn(you, turn: 2);
        game.AddMana(you, "4");
        game.Script(you).QueueTargets([target]);
        game.Script(you).QueueTargets([target]);
        Assert.True(await game.ActivateAsync(you, ability));
        Assert.True(await game.ActivateAsync(you, ability));
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        using var scope = game.Game.EnterScope();
        Assert.Equal(2, game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>().Count());
        Assert.Equal(1, DamageFunnel.Deal(target, 3, dealer));
        Assert.Equal(1, DamageFunnel.Deal(target, 1, dealer));
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Exile, source.Zone);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>());
    }

    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    [InlineData(false, 20)]
    [InlineData(true, 20)]
    public async Task BothBotsCastMoggCannonAndUseItOnlyWhenAnAttackWins(bool client, int foeLife)
    {
        const int seed = 1746;
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray(), Life: foeLife);
        using var game = new TestGame(deck with { Life = 20 }, deck, deck, dave: deck, seed: seed, playersGame: true);
        var you = game.Alice;
        game.SetAgent(you, client
            ? new BotPlayerAgent(you, new BotConfig("Default", RandomSeed: seed, PrioritySearchEnabled: false))
            : new HeuristicBotAgent());
        var cannon = (Permanent)game.Place(you, "Mogg Cannon", ZoneType.Hand);
        var attacker = (Permanent)game.Place(you, "Centaur Courser");
        attacker.ClearSummoningSickness();
        foreach (var land in new[] { "Mountain", "Mountain" }) game.Place(you, land);
        foreach (var foe in game.Players.Skip(1)) ((Permanent)game.Place(foe, "Elvish Mystic")).Tap();
        var casts = game.Record<SpellCastEvent>();
        using var faults = EngineDiagnostics.Collect();

        await game.PlayOnAsync(you, turn: 3, lastTurn: 3).WaitAsync(HangGuard.Bound);

        Assert.Empty(faults.Faults);
        Assert.Contains(casts, cast => cast.Spell.Card == cannon);
        Assert.Equal(foeLife == 4, cannon.IsTapped);
        Assert.Equal(foeLife == 4 ? ZoneType.Graveyard : ZoneType.Battlefield, attacker.Zone);
        Assert.Equal(foeLife == 4, game.Players.Skip(1).Any(foe => foe.HasLost));
    }

    [Theory]
    [InlineData("Crazed Armodon", false, true, 1750)]
    [InlineData("Crazed Armodon", true, true, 1750)]
    [InlineData("Crazed Armodon", false, false, 1751)]
    [InlineData("Crazed Armodon", true, false, 1751)]
    [InlineData("Dragon Mask", false, true, 1752)]
    [InlineData("Dragon Mask", true, true, 1752)]
    [InlineData("Dragon Mask", false, false, 1753)]
    [InlineData("Dragon Mask", true, false, 1753)]
    public async Task BothBotsUseTheDelayedDepartureOnlyWhenTheExtraPowerIsLethal(string name, bool client, bool lethal, int seed)
    {
        var elephant = name == "Crazed Armodon";
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray(), Life: lethal ? (elephant ? 6 : 5) : 20);
        using var game = new TestGame(deck with { Life = 20 }, deck, deck, dave: deck, seed: seed, playersGame: true);
        var you = game.Alice;
        game.SetAgent(you, client
            ? new BotPlayerAgent(you, new BotConfig("Default", RandomSeed: seed, PrioritySearchEnabled: false))
            : new HeuristicBotAgent());
        var source = (Permanent)game.Place(you, name, ZoneType.Hand);
        var attacker = elephant ? source : (Permanent)game.Place(you, "Centaur Courser");
        if (elephant) game.Place(you, "Fervor");
        else attacker.ClearSummoningSickness();
        for (var i = 0; i < (elephant ? 5 : 6); i++) game.Place(you, "Forest");
        foreach (var foe in game.Players.Skip(1)) ((Permanent)game.Place(foe, "Elvish Mystic")).Tap();
        var casts = game.Record<SpellCastEvent>();
        using var faults = EngineDiagnostics.Collect();

        await game.PlayOnAsync(you, turn: 3, lastTurn: 3).WaitAsync(HangGuard.Bound);

        Assert.Empty(faults.Faults);
        Assert.Contains(casts, cast => cast.Spell.Card == source);
        Assert.Equal(lethal, game.Players.Skip(1).Any(foe => foe.HasLost));
        Assert.Equal(!lethal ? ZoneType.Battlefield : elephant ? ZoneType.Graveyard : ZoneType.Hand, attacker.Zone);
    }

    [Theory]
    [InlineData("Pyric Salamander", false, true)]
    [InlineData("Pyric Salamander", true, true)]
    [InlineData("Pyric Salamander", false, false)]
    [InlineData("Pyric Salamander", true, false)]
    [InlineData("Deathknell Kami", false, true)]
    [InlineData("Deathknell Kami", true, true)]
    [InlineData("Deathknell Kami", false, false)]
    [InlineData("Deathknell Kami", true, false)]
    public async Task BothBotsPayForRepeatedBoostsOnlyIfTogetherTheyWin(string name, bool client, bool affordable)
    {
        const int seed = 1754;
        var salamander = name == "Pyric Salamander";
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray(), Life: 4);
        using var game = new TestGame(seat with { Life = 20 }, seat, seat, dave: seat, seed: seed, playersGame: true);
        var you = game.Alice;
        game.SetAgent(you, client
            ? new BotPlayerAgent(you, new BotConfig("Default", RandomSeed: seed, PrioritySearchEnabled: false))
            : new HeuristicBotAgent());
        var source = game.Place(you, name, ZoneType.Hand);
        game.Place(you, "Fervor");
        if (!salamander) game.Place(you, "Glorious Anthem");
        var lands = salamander ? (affordable ? 6 : 4) : (affordable ? 10 : 6);
        for (var i = 0; i < lands; i++) game.Place(you, salamander ? "Mountain" : "Swamp");
        foreach (var foe in game.Players.Skip(1)) ((Permanent)game.Place(foe, "Elvish Mystic")).Tap();
        var casts = game.Record<SpellCastEvent>();
        var activations = game.Record<AbilityActivatedEvent>();
        using var faults = EngineDiagnostics.Collect();

        await game.PlayOnAsync(you, turn: 3, lastTurn: 3).WaitAsync(HangGuard.Bound);

        Assert.Empty(faults.Faults);
        Assert.Contains(casts, cast => cast.Spell.Card == source);
        Assert.Equal(affordable ? 3 : 0, activations.Count(use => use.Ability.Source == source));
        Assert.Equal(affordable, game.Players.Skip(1).Any(foe => foe.HasLost));
        Assert.Equal(affordable ? ZoneType.Graveyard : ZoneType.Battlefield, source.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KrovikanElementalistRedAbilityLeavesTheCreatureInPlay(int seats)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var source = (Permanent)game.Place(you, "Krovikan Elementalist");
        var other = (Permanent)game.Place(foe, "Grizzly Bears");
        var red = Assert.Single(source.Abilities.OfType<ActivatedAbility>(), ability => ability.Label?.StartsWith("{2}{R}",
            StringComparison.Ordinal) == true);
        game.SetTurn(you, turn: 2);
        game.AddMana(you, "2R");
        game.Script(you).QueueTargets([other]);
        Assert.True(await game.ActivateAsync(you, red));
        await game.ResolveAsync();
        Assert.Equal(3, other.GetEffectivePower());
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>());
        await game.BeginStepAsync(StepStateType.End);
        Assert.True(other.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(false, 5)]
    [InlineData(true, 5)]
    [InlineData(false, 20)]
    [InlineData(true, 20)]
    public async Task BothBotsPayForElementalistFlightOnlyWhenItWinsAgainstGroundBlockers(bool client, int foeLife)
    {
        const int seed = 1755;
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray(), Life: foeLife);
        using var game = new TestGame(seat with { Life = 20 }, seat, seat, dave: seat, seed: seed, playersGame: true);
        var you = game.Alice;
        game.SetAgent(you, client
            ? new BotPlayerAgent(you, new BotConfig("Default", RandomSeed: seed, PrioritySearchEnabled: false))
            : new HeuristicBotAgent());
        var source = game.Place(you, "Krovikan Elementalist", ZoneType.Hand);
        var attacker = (Permanent)game.Place(you, "Juggernaut");
        attacker.ClearSummoningSickness();
        foreach (var land in new[] { "Swamp", "Swamp", "Island", "Island" }) game.Place(you, land);
        foreach (var foe in game.Players.Skip(1)) game.Place(foe, "Grizzly Bears");
        var casts = game.Record<SpellCastEvent>();
        var activations = game.Record<AbilityActivatedEvent>();
        using var faults = EngineDiagnostics.Collect();

        await game.PlayOnAsync(you, turn: 3, lastTurn: 3).WaitAsync(HangGuard.Bound);

        Assert.Empty(faults.Faults);
        Assert.Contains(casts, cast => cast.Spell.Card == source);
        var lethal = foeLife == 5;
        Assert.Equal(lethal ? 1 : 0, activations.Count(use => use.Ability.Source == source));
        Assert.Equal(lethal, game.Players.Skip(1).Any(foe => foe.HasLost));
        Assert.Equal(lethal ? ZoneType.Graveyard : ZoneType.Battlefield, attacker.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsUseOnlyTheRakaliteShieldsThatStopLethalDamage(bool client)
    {
        using var game = Table.New(atLeast: 4);
        var you = game.Alice;
        var foe = game.Players[^1];
        var source = game.Place(you, "Rakalite", ZoneType.Hand);
        for (var i = 0; i < 12; i++) game.Place(you, "Forest");
        game.Place(you, "Grizzly Bears");
        game.Place(foe, "Grizzly Bears");
        game.Place(foe, "Mountain");
        var bolt = game.Place(foe, "Lightning Bolt", ZoneType.Hand);
        you.SetLifeTotal(2);
        IPlayerAgent bot = client
            ? new BotPlayerAgent(you, new BotConfig("Default", RandomSeed: 1748, Strategy: "heuristic"))
            : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        game.SetTurn(you, turn: 2);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(source, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();

        game.SetTurn(foe, turn: 2);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        Assert.True(await game.CastAsync(foe, bolt, you));
        for (var i = 0; i < 2; i++)
        {
            var activation = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
            Assert.Same(source, activation.Ability.Source);
            Assert.True(await game.ActAsync(you, activation));
        }
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        await game.ResolveAsync();
        Assert.Equal(1, you.LifeTotal);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Contains(source, you.Zones.Hand.CardsView);
    }

    private static (Permanent Source, string Line, ActivatedAbility Ability, DelayedEndStepActivationGame Play) Arrange(TestGame game, string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Assert.Single(PrintedLines.Of(card), printed => printed.Text.Contains("at the beginning of the next end step",
            StringComparison.Ordinal)).Text;
        var source = (Permanent)game.Place(game.Alice, name);
        var ability = DelayedCombatActivationGame.AbilityFor(source, line);
        var words = line[(line.IndexOf(": ", StringComparison.Ordinal) + 2)..];
        var timing = words.IndexOf(". Activate ", StringComparison.Ordinal);
        var play = Assert.IsType<DelayedEndStepActivationGame>(DelayedEndStepActivationGame.Read(timing < 0 ? words : words[..timing]));
        return (source, line, ability, play);
    }
}
