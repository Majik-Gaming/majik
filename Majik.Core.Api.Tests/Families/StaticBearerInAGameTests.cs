using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Services;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StaticBearerInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ShieldLosesIndestructibleWhenItsBearerLosesGreen(int seats)
    {
        using var game = Table(seats);
        var bearer = game.Place(game.Bob, new Creature("Bearer", "{G}{W}", 3, 3));
        using var scope = game.Game.EnterScope();
        var aura = Enchant(game, "Shield of the Oversoul", bearer);

        bearer.GetEffectiveToughness().Should().Be(5);
        bearer.HasEffectiveKeyword("Flying").Should().BeTrue();
        bearer.HasEffectiveKeyword("Indestructible").Should().BeTrue();
        DamageFunnel.Deal(bearer, 5, aura, events: game.Services.EventBus);
        game.CheckStateBasedActions();
        bearer.IsPresentOnBattlefield.Should().BeTrue();

        game.Services.Effects.Register(ColorEffects.SetColors(bearer, Selector.Source, [ManaColor.White]));
        bearer.HasEffectiveKeyword("Indestructible").Should().BeFalse();
        game.CheckStateBasedActions();
        bearer.Zone.Should().Be(ZoneType.Graveyard);
        aura.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void RunemarkLooksAtItsOwnControllerAfterEitherPermanentChangesHands(int seats)
    {
        using var game = Table(seats);
        var bearer = game.Place(game.Bob, new Creature("Bearer", "{1}", 3, 5));
        game.Place(game.Bob, new Creature("Witness", "{G}", 1, 1));
        using var scope = game.Game.EnterScope();
        var aura = Enchant(game, "Abzan Runemark", bearer);

        bearer.GetEffectiveToughness().Should().Be(7);
        bearer.HasEffectiveKeyword("Vigilance").Should().BeFalse();
        game.Services.Effects.Register(ControlEffects.Gain(bearer, game.Alice));
        bearer.HasEffectiveKeyword("Vigilance").Should().BeFalse();
        game.Services.Effects.Register(ControlEffects.Gain(aura, game.Bob));
        bearer.HasEffectiveKeyword("Vigilance").Should().BeTrue();
        game.Leave(aura, ZoneType.Graveyard);
        bearer.HasEffectiveKeyword("Vigilance").Should().BeFalse();
        bearer.GetEffectiveToughness().Should().Be(5);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LancesFirstStrikeFollowsTheEquipmentsController(int seats)
    {
        using var game = Table(seats);
        var bearer = game.Place(game.Alice, new Creature("Bearer", "{1}", 3, 5));
        var lance = Build(game, "Jousting Lance");
        using var scope = game.Game.EnterScope();
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueTargets([bearer]);
        game.AddMana(game.Alice, "3");
        var equip = Assert.Single(lance.Abilities.OfType<EquipActivatedAbility>());
        Assert.True(await game.ActivateAsync(game.Alice, equip));
        await game.ResolveAsync();
        lance.AttachedTo.Should().BeSameAs(bearer);
        bearer.GetEffectivePower().Should().Be(5);
        bearer.HasEffectiveKeyword("First strike").Should().BeTrue();

        game.SetTurn(game.Bob);
        bearer.HasEffectiveKeyword("First strike").Should().BeFalse();
        game.Services.Effects.Register(ControlEffects.Gain(lance, game.Bob));
        bearer.HasEffectiveKeyword("First strike").Should().BeTrue();
        game.SetTurn(game.Alice);
        bearer.HasEffectiveKeyword("First strike").Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SnowDevilGrantsFirstStrikeBeforeCombatDamageWhenItsBearerBlocks(int seats)
    {
        using var game = Table(seats);
        var blocker = game.Place(game.Alice, new Creature("Blocker", "{1}", 3, 3));
        var attacker = game.Place(game.Bob, new Creature("Attacker", "{1}", 3, 3));
        game.Place(game.Alice, "Snow-Covered Island");
        game.Place(game.Bob, "Mountain", ZoneType.Library);
        using var scope = game.Game.EnterScope();
        Enchant(game, "Snow Devil", blocker);
        blocker.HasEffectiveKeyword("First strike").Should().BeFalse();

        attacker.ClearSummoningSickness();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new(blocker, attacker)]));
        var damage = game.Record<CombatDamageDealtEvent>();
        await game.RunTurnAsync(game.Bob);

        damage.Should().ContainSingle(hit => hit.SourceCard == blocker && hit.IsFirstStrike);
        damage.Should().NotContain(hit => hit.SourceCard == attacker);
        attacker.Zone.Should().Be(ZoneType.Graveyard);
        blocker.IsPresentOnBattlefield.Should().BeTrue();
        blocker.HasEffectiveKeyword("First strike").Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void GiftSwitchesArmsOnTheSameBearerWithoutChangingTheParentOfAFork(int seats)
    {
        using var game = Table(seats);
        var bearer = game.Place(game.Bob, new Creature("Bearer", "{1}", 3, 5));
        using var scope = game.Game.EnterScope();
        var gift = Enchant(game, "Gift of Fangs", bearer);
        bearer.GetEffectiveToughness().Should().Be(3);

        var fork = GameStateCloner.Clone(game.Players);
        fork.IsComplete.Should().BeTrue();
        var copied = (Permanent)fork.CardMap[bearer.InstanceId];
        using (copied.Controller!.Game!.EnterScope())
        {
            var effects = copied.ActiveEffects!;
            effects.Register(TypeEffects.AddSubtype(copied, CardSubtype.Vampire));
            copied.GetEffectiveToughness().Should().Be(7);
        }
        bearer.GetEffectiveToughness().Should().Be(3);

        var vampire = TypeEffects.AddSubtype(bearer, CardSubtype.Vampire);
        game.Services.Effects.Register(vampire);
        bearer.GetEffectiveToughness().Should().Be(7);
        game.Services.Effects.Unregister(vampire);
        bearer.GetEffectiveToughness().Should().Be(3);
        game.Leave(gift, ZoneType.Graveyard);
        bearer.GetEffectiveToughness().Should().Be(5);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsAimTheHarmfulArmAtAnOpponent(int seats, bool client)
    {
        using var game = Table(seats);
        var own = game.Place(game.Alice, new Creature("Own Creature", "{1}", 4, 1));
        var foe = game.Place(game.Bob, new Creature("Opposing Creature", "{1}", 2, 2));
        var vampire = game.Place(game.Alice, new Creature("Vampire", "{1}", 3, 3, subtypes: [CardSubtype.Vampire]));
        var concealed = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var swap = game.Place(game.Bob, "Island", ZoneType.Library);
        var gift = Build(game, "Gift of Fangs", ZoneType.Hand);
        using var scope = game.Game.EnterScope();
        game.SetTurn(game.Alice);
        var context = game.Context(game.Alice);
        context.Stack.BeginCast(gift, game.Alice, gift.InstanceId);
        IPlayerAgent bot = client ? BotSeat.Create(game.Alice, "Midrange", seed: 7) : new HeuristicBotAgent();
        var candidates = new TargetRequest("target creature", 1, 1, [own, foe, vampire]);

        (await bot.ChooseTargetsAsync(context, candidates)).Should().Equal(foe);
        game.Services.Zones.MoveCard(concealed, ZoneType.Hand, ZoneType.Library, game.Bob);
        game.Services.Zones.MoveCard(swap, ZoneType.Library, ZoneType.Hand, game.Bob);
        (await bot.ChooseTargetsAsync(context, candidates)).Should().Equal(foe);
        (await bot.ChooseTargetsAsync(context, candidates.WithCandidates([own, vampire]))).Should().Equal(vampire);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TenzasRedAndLegendaryBonusesAreIndependent(int seats)
    {
        using var game = Table(seats);
        var bearer = game.Place(game.Bob, new Creature("Bearer", "{1}", 3, 5));
        var maul = Build(game, "Tenza, Godo's Maul");
        using var scope = game.Game.EnterScope();
        maul.AttachTo(bearer);
        bearer.GetEffectivePower().Should().Be(4);
        var red = ColorEffects.SetColors(bearer, Selector.Source, [ManaColor.Red]);
        var legendary = TypeEffects.AddSupertype(bearer, CardSupertype.Legendary);
        game.Services.Effects.Register(red);
        bearer.GetEffectivePower().Should().Be(4);
        bearer.HasEffectiveKeyword("Trample").Should().BeTrue();
        game.Services.Effects.Register(legendary);
        bearer.GetEffectivePower().Should().Be(6);
        game.Services.Effects.Unregister(red);
        bearer.GetEffectivePower().Should().Be(6);
        bearer.HasEffectiveKeyword("Trample").Should().BeFalse();
    }

    [Theory]
    [InlineData("Enchanted creature gets +2/+2 as long as it's a Vampire. Otherwise, it gets -2/-2 and hums.")]
    [InlineData("As long as enchanted creature is green, it gets +1/+1 and has flying and hums.")]
    [InlineData("Enchanted creature has first strike as long as it's blocking and you control a snow land and hum.")]
    [InlineData("During your turn, enchanted creature has first strike and hums.")]
    public void AnUnknownRiderLeavesTheWholeLineUnread(string words)
    {
        var aura = new CardEntity { Name = "Renamed Fixture", TypeLine = "Enchantment — Aura", OracleText = words };
        new Majik.Core.CardText.Families.StaticBonusFamily().Read(aura, words).Should().BeNull();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SimultaneousDestructionSeesTheShieldBeforeItLeaves(int seats)
    {
        using var game = Table(seats);
        var bearer = game.Place(game.Bob, new Creature("Bearer", "{G}", 3, 3));
        using var scope = game.Game.EnterScope();
        var aura = Enchant(game, "Shield of the Oversoul", bearer);
        var identity = aura.Ref;
        PhaseGroups.Apply([bearer], []);
        aura.IsPhasedOut.Should().BeTrue();
        PhaseGroups.Apply([], [bearer]);
        aura.Ref.Should().Be(identity);
        aura.AttachedTo.Should().BeSameAs(bearer);
        bearer.HasEffectiveKeyword("Indestructible").Should().BeTrue();

        var destroy = game.Place(game.Alice, "Planar Cleansing", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "WWWCCC");
        (await game.CastAsync(game.Alice, destroy)).Should().BeTrue();
        await game.ResolveAsync();
        aura.Zone.Should().Be(ZoneType.Graveyard);
        bearer.IsPresentOnBattlefield.Should().BeTrue();
        bearer.HasEffectiveKeyword("Indestructible").Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsEquipTheCreatureThatGetsTheAdditionalBonus(bool client)
    {
        using var game = Table(4);
        var bearer = game.Place(game.Alice, new Creature("Ordinary", "{1}", 3, 5));
        var legend = game.Place(game.Alice, new Creature("Legend", "{R}", 3, 5, supertypes: [CardSupertype.Legendary]));
        var maul = Build(game, "Tenza, Godo's Maul");
        using var scope = game.Game.EnterScope();
        maul.AttachTo(bearer);
        var request = Assert.Single(maul.Abilities.OfType<EquipActivatedAbility>()).TargetCreature
            .WithCandidates([bearer, legend]).WithSourceLabel(maul);
        IPlayerAgent bot = client ? BotSeat.Create(game.Alice, "Midrange", seed: 11) : new HeuristicBotAgent();
        (await bot.ChooseTargetsAsync(game.Context(game.Alice), request)).Should().Equal(legend);
    }

    [Theory]
    [InlineData(37, true)]
    [InlineData(79, false)]
    public async Task ASeededFourSeatGameFinishesWithConditionalAttachments(int seed, bool clientStarts)
    {
        using var game = new TestGame(carol: new(), dave: new(), seed: seed);
        var bearer = game.Place(game.Alice, new Creature("Bearer", "{G}{W}", 3, 5));
        using (game.Game.EnterScope())
        {
            Enchant(game, "Shield of the Oversoul", bearer);
            var lance = Build(game, "Jousting Lance");
            lance.AttachTo(bearer);
        }
        foreach (var player in game.Players)
        {
            game.SetAgent(player, (player == game.Alice) == clientStarts
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
            for (var i = 0; i < (player == game.Alice ? 10 : 6); i++) game.Place(player, "Forest", ZoneType.Library);
        }

        var damage = game.Record<CombatDamageDealtEvent>();
        using var faults = EngineDiagnostics.Collect();
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 40).WaitAsync(HangGuard.Bound);
        faults.Faults.Should().BeEmpty();
        game.Players.Should().ContainSingle(player => !player.HasLost);
        damage.Should().Contain(hit => hit.SourceCard == bearer && hit.Amount == 7);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public void RepeatedReadsOfTheUnchangedBoardAllocateNothing(int sources)
    {
        using var game = Table(4);
        using var scope = game.Game.EnterScope();
        var untouched = game.Place(game.Bob, new Creature("Bystander", "{1}", 3, 3));
        var bearers = new List<Permanent>(sources);
        for (var i = 0; i < sources; i++)
        {
            var bearer = game.Place(game.Alice, new Creature("Bearer", "{G}", 3, 3));
            Enchant(game, "Shield of the Oversoul", bearer);
            bearers.Add(bearer);
        }
        untouched.GetEffectivePower().Should().Be(3);
        foreach (var bearer in bearers) bearer.GetEffectivePower().Should().Be(4);
        AllocationMeasurement.MeasureBytes(() =>
        {
            _ = untouched.GetEffectivePower();
            foreach (var bearer in bearers) _ = bearer.GetEffectivePower();
        }).AtMost(0);
    }

    private static TestGame Table(int seats) =>
        new(carol: seats == 4 ? new TestSeat() : null, dave: seats == 4 ? new TestSeat() : null);

    private static Permanent Build(TestGame game, string name, ZoneType zone = ZoneType.Battlefield)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var result = DefinitionGenerator.Generate(row);
        result.Refusals.Should().BeEmpty();
        return game.Place(game.Alice, (Permanent)DefinitionBuild.Build(result.Card!.Definition, game.Alice), zone);
    }

    private static Permanent Enchant(TestGame game, string name, Permanent bearer)
    {
        var aura = Build(game, name, ZoneType.Hand);
        game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Alice,
            auraEntry: AuraEntry.AttachedTo(bearer));
        return aura;
    }
}
