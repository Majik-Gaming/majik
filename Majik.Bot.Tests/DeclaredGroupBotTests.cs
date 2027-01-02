using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

public sealed class DeclaredGroupBotTests
{
    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, false, true)]
    [InlineData(2, true, false)]
    [InlineData(2, true, true)]
    [InlineData(4, false, false)]
    [InlineData(4, false, true)]
    [InlineData(4, true, false)]
    [InlineData(4, true, true)]
    public async Task BothBotsCompareOneExaltedAttackerWithTheGroup(int seats, bool desktop, bool exaltation)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 15)]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null, seed: 7565);
        var you = game.Alice;
        var stronger = (Permanent)game.Place(you, new Creature("Stronger", "", 3, 3));
        stronger.ClearSummoningSickness();
        var companion = (Permanent)game.Place(you, "Grizzly Bears");
        companion.ClearSummoningSickness();
        var wall = CardDefinition.Creature("Fixture Defender", "", 0, 4).WithKeyword("Defender").Build();
        game.Place(you, DefinitionBuild.Build(wall, you));
        game.Place(you, DefinitionBuild.Build(wall, you));
        if (exaltation) game.Place(you, "Angelic Exaltation");
        game.SetAgent(you, desktop
            ? new BotPlayerAgent(you, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 19))
            : new HeuristicBotAgent());
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(you);

        Assert.Contains(attacks, attack => attack.Attacker == stronger);
        Assert.Equal(exaltation ? 1 : 2, attacks.Count);
        Assert.Equal(exaltation ? 7 : 5, game.Players.Where(player => player != you).Sum(player => 20 - player.LifeTotal));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsAvoidThePowerLossOfAttackingOneDefenderAsAGroup(int seats, bool desktop)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 15)]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null, seed: 7565);
        var you = game.Alice;
        var stronger = (Permanent)game.Place(you, new Creature("Stronger", "", 3, 3));
        stronger.ClearSummoningSickness();
        var companion = (Permanent)game.Place(you, "Grizzly Bears");
        companion.ClearSummoningSickness();
        AimAtBob(game);
        var shrink = new EffectDef.ModifyPt(new Affected.DeclaredAttackers(), new QuantityDef.Fixed(-2),
            new QuantityDef.Fixed(0), DurationDef.UntilEndOfTurn);
        var ability = new TriggeredAbilityDef(
            new TriggerDef.DeclaredGroup(TriggerDef.DeclaredGroupForm.OpponentAttacksYou, AtLeast: 2), shrink);
        var watcher = CardDefinition.Enchantment("Fixture Group Shrink", "").WithAbility(ability).Build();
        game.Place(game.Bob, DefinitionBuild.Build(watcher, game.Bob));
        game.SetAgent(you, desktop
            ? new BotPlayerAgent(you, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 19))
            : new HeuristicBotAgent());
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(you);

        Assert.Same(stronger, Assert.Single(attacks).Attacker);
        Assert.Equal(17, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData("Angelic Exaltation", 5, 20)]
    [InlineData("Angelic Exaltation", 0, 20)]
    [InlineData("Orim's Prayer", 5, 20)]
    [InlineData("Everett K. Ross, Hapless Attaché", 4, 20)]
    [InlineData("Angelic Exaltation", 5, 6)]
    public async Task BothBotsCountTheAttackersThatGetPastOneBlocker(string watch, int ground, int defendingLife)
    {
        foreach (var seats in new[] { 2, 4 })
        foreach (var desktop in new[] { false, true })
        {
            var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 15)]);
            using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null, seed: 7565);
            var you = game.Alice;
            var exaltation = watch == "Angelic Exaltation";
            var strength = watch == "Everett K. Ross, Hapless Attaché" ? 2 : 3;
            var watcher = (Permanent)game.Place(exaltation ? you : game.Bob, watch);
            if (watcher.IsEffectivelyCreature()) watcher.Tap();
            game.Place(game.Bob, "Grizzly Bears");
            game.Bob.LoseLife(20 - defendingLife);
            var flyer = CardDefinition.Creature("Fixture Flyer", "", 2, 2).WithKeyword("Flying").Build();
            var evasive = (Permanent)game.Place(you, DefinitionBuild.Build(flyer, you));
            evasive.ClearSummoningSickness();
            for (var i = 0; i < ground; i++)
                ((Permanent)game.Place(you, new Creature("Fixture Attacker", "", strength, strength))).ClearSummoningSickness();
            AimAtBob(game);
            game.SetAgent(you, desktop
                ? new BotPlayerAgent(you, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 19))
                : new HeuristicBotAgent());
            var attacks = game.Record<CreatureAttacksEvent>();

            await game.RunTurnAsync(you);

            if (defendingLife == 6)
            {
                Assert.True(attacks.Count > 1, $"At {seats} seats (desktop: {desktop}), sent {attacks.Count}, expected a group.");
                Assert.True(game.Bob.HasLost);
            }
            else
            {
                Assert.Contains(attacks, attack => attack.Attacker == evasive);
                Assert.True(attacks.Count == ground + 1, $"At {seats} seats (desktop: {desktop}), sent {attacks.Count}, expected {ground + 1}.");
            }
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsKeepOutmatchedCreaturesHomeWhenTheFlyerEarnsTheDraw(int seats, bool desktop)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 15)]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null, seed: 7565);
        var you = game.Alice;
        // The 5/5s cannot win on their next turn, so keeping creatures home must be about the blocks.
        you.GainLife(10);
        var attuma = (Permanent)game.Place(you, "Attuma, Atlantean Warlord");
        // RunTurn untaps Attuma; keep the watcher out of the declaration.
        using (game.Game.EnterScope()) EffectDef.GrantKeywords.GrantTo(attuma, "Defender");
        attuma.Tap();
        var flyer = (Permanent)game.Place(you, "Merfolk Windrobber");
        flyer.ClearSummoningSickness();
        var ground = Enumerable.Range(0, 5)
            .Select(i => (Permanent)game.Place(you, new Creature($"Fixture Attacker {i}", "", 1, 1))).ToArray();
        foreach (var attacker in ground) attacker.ClearSummoningSickness();
        for (var i = 0; i < 4; i++) game.Place(game.Bob, new Creature($"Fixture Blocker {i}", "", 5, 5));
        AimAtBob(game);
        game.SetAgent(game.Bob, new HeuristicBotAgent());
        game.SetAgent(you, desktop
            ? new BotPlayerAgent(you, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 19))
            : new HeuristicBotAgent());
        var attacks = game.Record<CreatureAttacksEvent>();
        var draws = game.Record<CardDrawnEvent>();

        await game.RunTurnAsync(you);

        Assert.Same(flyer, Assert.Single(attacks).Attacker);
        Assert.All(ground, creature => Assert.Contains(creature, you.Zones.Battlefield.CardsView));
        Assert.Equal(2, draws.Count);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsSendBorosEliteWithTwoCompanions(int seats, bool desktop)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 15)]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null, seed: 7565);
        var you = game.Alice;
        var elite = (Permanent)game.Place(you, "Boros Elite");
        elite.ClearSummoningSickness();
        for (var index = 0; index < 2; index++)
            game.Place(you, new Creature("Fixture Companion", "", 4, 4)).ClearSummoningSickness();
        game.Place(game.Bob, "Grizzly Bears");
        AimAtBob(game);
        game.SetAgent(you, desktop
            ? new BotPlayerAgent(you, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 19))
            : new HeuristicBotAgent());
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(you);

        Assert.Equal(3, attacks.Count);
        Assert.Contains(attacks, attack => attack.Attacker == elite);
        Assert.Equal(9, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task EngineBotSendsCommandosWhenBattalionLeavesThemAvailableToBlock(bool printed, bool stunned)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 15)]);
        using var game = new TestGame(seat, seat, seed: 7565);
        var you = game.Alice;
        you.LoseLife(18);
        var definition = CardDefinition.Creature("Fixture Commandos", "{4}{W}", 3, 5)
            .WithAbility(new TriggeredAbilityDef(
                new TriggerDef.DeclaredGroup(TriggerDef.DeclaredGroupForm.SourceAndOthers, AtLeast: 2),
                new EffectDef.ModifyPt(new Affected.ThisObject(), new QuantityDef.Fixed(1), new QuantityDef.Fixed(1),
                    DurationDef.UntilEndOfTurn))).Build();
        var commandos = (Permanent)(printed ? game.Place(you, "Nav Squad Commandos")
            : game.Place(you, DefinitionBuild.Build(definition, you)));
        commandos.ClearSummoningSickness();
        // A stun counter goes instead of the untap (CR 122.1d).
        if (stunned) commandos.Counters.Add(CounterType.Stun, 1);
        var untaps = printed && !stunned;
        var companion = CardDefinition.Creature("Fixture Companion", "", 1, 1).WithKeyword("Vigilance").Build();
        for (var i = 0; i < 2; i++)
            ((Permanent)game.Place(you, DefinitionBuild.Build(companion, you))).ClearSummoningSickness();
        var threat = CardDefinition.Creature("Fixture Threat", "", 4, 4).WithKeyword("Trample").WithKeyword("Menace").Build();
        var trampler = (Permanent)game.Place(game.Bob, DefinitionBuild.Build(threat, game.Bob));
        trampler.Tap();
        game.SetAgent(you, new HeuristicBotAgent());
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(you);

        Assert.False(commandos.IsTapped);
        if (untaps)
        {
            Assert.Contains(attacks, attack => attack.Attacker == commandos);
            Assert.Equal(3, attacks.Count);
        }
        else Assert.DoesNotContain(attacks, attack => attack.Attacker == commandos);
    }

    private static void AimAtBob(TestGame game)
    {
        foreach (var other in game.Players.Skip(2))
            game.Services.Effects.Register(RuleEffects.ForbidsAttackFor(Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
                null, other, AttackedKinds.Player, DurationDef.UntilYourNextTurn));
    }
}
