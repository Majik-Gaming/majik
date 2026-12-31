using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[CatalogOwner(typeof(StaticCombatRestrictionFamily))]
[PlaysFamily(StaticCombatRestrictionFamily.FamilyName)]
public sealed class StaticCombatRestrictionInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayClaimed(name, Variant.Plain));

    internal static Task PlayClaimed(string name, Variant variant, bool omitLine = false)
    {
        if (new StaticCombatRestrictionFamily().LinesOf(name).Any(line => RestrictsEquippedBlock(line.Reading)))
            return PlayEquippedBlockRestriction(name, variant, omitLine);
        if (PermanentBanGame.AuraLine(EmbeddedCardRepository.Shared.GetByName(name)!) is { } ban && name != "Bound in Gold")
            return PermanentBanGame.PlayAura(name, ban, variant, omitLine);
        if (new StaticCombatRestrictionFamily().LinesOf(name).Any(line => StaticDeclarationGame.Owns(line.Reading)))
            return StaticDeclarationGame.OnCard(name, variant, omitLine);
        if (name == "Bound in Gold")
            return DeckCardBehaviour.BoundInGoldInAGameTests.PlayRestriction(variant, omitLine);
        if (HasGroupAttack(name)) return GroupAttackRequirementCase.Play(name, variant, omitLine);
        if (AttachedCombatRestrictionInAGameTests.IsProvedHere(name))
            return AttachedCombatRestrictionInAGameTests.PlayReading(name, variant, omitLine);
        return HasPair(name) ? StaticCombatPairCase.Play(name, variant, omitLine) : Play(name, variant, omitLine);
    }

    internal static bool HasGroupAttack(string name) =>
        GroupAttackRequirementCase.Exists(EmbeddedCardRepository.Shared.GetByName(name)!);

    internal static bool HasPair(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        return Majik.Core.CardText.PrintedLines.Of(card).Any(line => StaticCombatPairCase.On(card, line) is not null);
    }

    internal static bool Plays(CardEntity card, Majik.Core.CardText.PrintedLine line)
    {
        if (new StaticCombatRestrictionFamily().Read(card, line) is { } reading
            && (StaticDeclarationGame.Owns(reading) || RestrictsEquippedBlock(reading)))
            return NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;
        if (GroupAttackRequirementCase.On(card, line) is not null)
            return NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

        if (line.Text.StartsWith("Enchanted permanent ", StringComparison.Ordinal))
            return card.Name == "Bound in Gold";

        return !line.Text.StartsWith("Enchanted creature ", StringComparison.Ordinal)
            && !line.Text.StartsWith("Equipped creature ", StringComparison.Ordinal)
            || AttachedCombatRestrictionInAGameTests.ProvesAttachedCombatRestriction(card, line)
            || StaticCombatPairCase.On(card, line) is not null;
    }

    private static bool RestrictsEquippedBlock(Majik.Core.CardText.LineReading reading) =>
        reading.Parameters == "Equipped creature;be blocked";

    private static async Task PlayEquippedBlockRestriction(string name, Variant variant, bool omitLine)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var equipment = table.Put(name);
        var host = (Permanent)game.Place(table.You, "Hill Giant");
        var other = (Permanent)game.Place(table.You, "Hill Giant");
        var blocker = (Permanent)game.Place(table.Foe, "Grizzly Bears");
        Assert.True(BlockLegality.CanBlock(blocker, host, out _));

        // CR 702.6a: equip in the Equipment controller's main phase.
        game.SetTurn(table.You);
        var equip = Assert.Single(equipment.Abilities.OfType<EquipActivatedAbility>());
        table.You.AddManaToPool(equip.EquipCost);
        Assert.True(await game.ActivateAsync(table.You, equip, host));
        await game.ResolveAsync();
        Assert.Same(host, equipment.AttachedTo);
        if (omitLine) game.Services.Effects.Register(AbilityEffects.LoseAll(equipment));

        Assert.Equal(omitLine, BlockLegality.CanBlock(blocker, host, out _));
        Assert.True(BlockLegality.CanBlock(blocker, other, out _));
        equipment.AttachTo(other);
        Assert.True(BlockLegality.CanBlock(blocker, host, out _));
        Assert.Equal(omitLine, BlockLegality.CanBlock(blocker, other, out _));
    }

    public static TheoryData<string, string, string, bool?> Readings => new()
    {
        { "Bedlam", "Grizzly Bears", "Grizzly Bears", null },
        { "Deepchannel Mentor", "Merfolk of the Pearl Trident", "Grizzly Bears", null },
        { "Frenetic Raptor", "Grizzly Bears", "Rumbling Baloth", null },
        { "Herald of Secret Streams", "Grizzly Bears", "Grizzly Bears", true },
        { "Kulrath Knight", "Grizzly Bears", "Grizzly Bears", true },
        { "Light of Day", "Grizzly Bears", "Scathe Zombies", null },
        { "Magistrate's Veto", "Grizzly Bears", "Serra Angel", null },
        { "Razorjaw Oni", "Grizzly Bears", "Scathe Zombies", null },
        { "Song of Serenity", "Grizzly Bears", "Grizzly Bears", null },
        { "Spitting Dilophosaurus", "Grizzly Bears", "Grizzly Bears", false },
    };

    [Theory]
    [MemberData(nameof(Readings))]
    public async Task PrintedGroupConstrainsOfferJudgeAndRepair(string source, string attackerName, string blockerName, bool? plusCounter)
    {
        await Play(source, attackerName, blockerName, plusCounter, Variant.Plain);
    }

    internal static Task Play(string name, Variant variant, bool omitLine = false)
    {
        var row = Readings.Single(row => (string)row[0] == name);
        return Play(name, (string)row[1], (string)row[2], (bool?)row[3], variant, omitLine);
    }

    private static async Task Play(string source, string attackerName, string blockerName, bool? plusCounter,
        Variant variant, bool omitLine = false, bool factory = false)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var permanent = factory
            ? game.Place(table.You, (Permanent)new ScryfallCardFactory(EmbeddedCardRepository.Shared, effects: game.Services.Effects).Create(source, table.You))
            : table.Put(source);
        if (omitLine) game.Services.Effects.Register(AbilityEffects.LoseAll(permanent));
        if (source == "Herald of Secret Streams") game.Services.Effects.Register(AbilityEffects.Grant(permanent, "Defender"));

        foreach (var defender in game.Players.Where(p => p != table.You))
            await CheckFrom(game, table.You, defender, source, attackerName, blockerName, plusCounter);
    }

    private static async Task CheckFrom(TestGame game, Player at, Player defending, string source,
        string attackerName, string blockerName, bool? plusCounter)
    {
        var attacker = Put(game, at, attackerName);
        var blocker = Put(game, defending, blockerName);
        if (plusCounter is { } plus)
        {
            var marked = source == "Herald of Secret Streams" ? attacker : blocker;
            CountersService.Add(marked, plus ? CounterType.PlusOnePlusOne : CounterType.MinusOneMinusOne, 1);
        }
        if (source == "Song of Serenity") Put(game, defending, "Rancor").AttachTo(blocker);
        var lure = AbilityEffects.Grant(attacker, "MustBeBlockedByAllAble");
        game.Services.Effects.Register(lure);

        Assert.False(BlockingPairInAGameTests.Offers(game, attacker, blocker));
        var request = BlockingRestrictionInAGameTests.Request(game, defending, attacker);
        Assert.Equal(source is "Deepchannel Mentor" or "Herald of Secret Streams", request.Eligible.Contains(blocker));
        var hostile = new BlockPlan([new(blocker, attacker)]);
        Assert.NotNull(request.Check(hostile));
        Assert.Equal(0, request.RequirementsToObey);
        Assert.Empty(request.Default.Blockers);
        Assert.Empty(request.Repair(hostile).Blockers);
        Assert.Null(request.Check(request.Default));
        if (source is "Light of Day" or "Song of Serenity")
        {
            blocker.ClearSummoningSickness();
            Assert.False(BlockLegality.CanAttack(blocker, out _));
        }

        var bot = BotSeat.Create(defending, "Static restriction fixture", seed: 6246);
        var context = new GameContext(defending, game.Players, at, game.Game.TurnNumber, StepStateType.DeclareBlockers,
            game.Services.Stack).Declaring(request);
        var plan = await bot.DeclareBlockersAsync(context, request.Attackers, request.Eligible);
        Assert.Null(request.Check(plan));
        Assert.DoesNotContain(plan.Blockers, d => d.Blocker == blocker);

        game.Services.Effects.Unregister(lure);
        var lifeAfterCombat = defending.LifeTotal - attacker.GetEffectivePower();
        attacker.ClearSummoningSickness();
        var attacks = new List<AttackerDeclaration> { new(attacker, defending) };
        if (source != "Bedlam")
        {
            var nearAttacker = Put(game, at, "Memnite");
            var nearBlocker = Put(game, defending, "Memnite");
            nearAttacker.ClearSummoningSickness();
            Assert.True(BlockingPairInAGameTests.Allowed(game, nearAttacker, nearBlocker));
            attacks.Add(new(nearAttacker, defending));
            game.Script(defending).QueueBlockers(new BlockPlan([new(nearBlocker, nearAttacker)]));
        }
        game.Script(at).QueueAttackers(new CombatPlan(attacks));
        await game.RunTurnAsync(at);
        Assert.Equal(lifeAfterCombat, defending.LifeTotal);
    }

    [Theory]
    [MemberData(nameof(Readings))]
    public Task ScryfallTextRoute(string source, string attacker, string blocker, bool? plusCounter) =>
        Play(source, attacker, blocker, plusCounter, Variant.Plain, factory: true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MentorStopsLateMerfolkUntilItLeavesOrLosesTheAbility(bool leaves)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var mentor = Table.Of(game).Put("Deepchannel Mentor");
        var merfolk = Table.Of(game).Put("Merfolk of the Pearl Trident");
        var blocker = Put(game, game.Bob, "Grizzly Bears");
        Assert.False(BlockingPairInAGameTests.Allowed(game, mentor, blocker));
        Assert.True(BlockingPairInAGameTests.Allowed(game, Table.Of(game).Put("Grizzly Bears"), blocker));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(merfolk, game.Bob)]));
        var blanking = AbilityEffects.LoseAll(mentor);
        var sawPriority = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            sawPriority = true;
            Assert.False(BlockingPairInAGameTests.Allowed(game, merfolk, blocker));
            if (leaves) ScenarioKit.Leave(game, mentor);
            else game.Services.Effects.Register(blanking);
            Assert.True(BlockingPairInAGameTests.Allowed(game, merfolk, blocker));
            return PriorityAction.Pass;
        });
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, merfolk)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            if (leaves) Put(game, game.Alice, "Deepchannel Mentor");
            else game.Services.Effects.Unregister(blanking);
            Assert.False(BlockingPairInAGameTests.Allowed(game, merfolk, blocker));
            Assert.True(game.Game.Combat!.IsBlocking(blocker));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.True(sawPriority);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, merfolk.Zone);
    }

    [Fact]
    public async Task AResolvedPumpMissesALateCreatureThatBedlamStillForbidsFromBlocking()
    {
        using var game = new TestGame();
        var bedlam = Put(game, game.Alice, "Bedlam");
        var alreadyHere = Put(game, game.Alice, "Grizzly Bears");
        var charge = game.Place(game.Alice, "Inspired Charge", ZoneType.Hand);
        game.Alice.AddManaToPool(ManaCost.Parse("2WW"));
        Assert.True(await game.CastAsync(game.Alice, charge));
        await game.ResolveAsync();
        var late = (Permanent)await game.EnterAsync(game.Alice, "Ambush Viper");
        var attacker = Put(game, game.Bob, "Hill Giant");
        Assert.Equal(4, alreadyHere.GetEffectivePower());
        Assert.Equal(2, late.GetEffectivePower());
        Assert.False(BlockingPairInAGameTests.Allowed(game, attacker, late));
        ScenarioKit.Leave(game, bedlam);
        Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, late));
        Assert.Equal(4, alreadyHere.GetEffectivePower());
    }

    [Fact]
    public async Task TheDilophosaurusTriggerChangesTheLiveBlockOffer()
    {
        using var game = new TestGame();
        var blocker = Put(game, game.Bob, "Hill Giant");
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([blocker]);
        await game.EnterAsync(game.Alice, "Spitting Dilophosaurus");
        await game.ResolveAsync();
        Assert.Equal(1, blocker.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.False(BlockingPairInAGameTests.Allowed(game, attacker, blocker));
        CountersService.Remove(blocker, CounterType.MinusOneMinusOne);
        Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, blocker));
    }

    [Fact]
    public void ColorsAndAttachmentsAreReadAgainAfterAnInvalidation()
    {
        using var game = new TestGame();
        var effects = game.Services.Effects;
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        var candidate = Put(game, game.Bob, "Memnite");
        var veto = Put(game, game.Alice, "Magistrate's Veto");
        Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, candidate));
        foreach (var colors in new ManaColor[][] { [ManaColor.Blue], [ManaColor.White], [ManaColor.White, ManaColor.Blue] })
        {
            var layer = ColorEffects.BecomesColors(candidate, colors);
            effects.Register(layer);
            Assert.False(BlockingPairInAGameTests.Allowed(game, attacker, candidate));
            effects.Unregister(layer);
            Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, candidate));
        }
        ScenarioKit.Leave(game, veto);
        Put(game, game.Alice, "Song of Serenity");
        var aura = Put(game, game.Bob, "Rancor");
        aura.AttachTo(candidate);
        Assert.False(BlockingPairInAGameTests.Allowed(game, attacker, candidate));
        Put(game, game.Bob, "Bonesplitter").AttachTo(candidate);
        aura.AttachTo(attacker);
        Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, candidate));
        Assert.True(effects.HasRestriction(attacker, CombatRestriction.CannotAttack));
    }

    [Fact]
    public void CountersOnALateAnimatedLandChangeBothDeclarations()
    {
        using var game = new TestGame(carol: new());
        var effects = game.Services.Effects;
        Put(game, game.Alice, "Kulrath Knight");
        Put(game, game.Alice, "Spitting Dilophosaurus");
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        var land = Put(game, game.Carol, "Forest");
        effects.Register(TypeEffects.AddType(land, CardType.Creature));
        effects.Register(PtEffects.AnimatedBasePt(land, 3, 3, untilEndOfTurn: false));
        Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, land));
        CountersService.Add(land, CounterType.Stun, 1);
        Assert.False(BlockingPairInAGameTests.Allowed(game, attacker, land));
        Assert.True(effects.HasRestriction(land, CombatRestriction.CannotAttack));

        CountersService.Remove(land, CounterType.Stun);
        CountersService.Add(land, CounterType.MinusOneMinusOne, 1);
        Assert.False(BlockingPairInAGameTests.Allowed(game, attacker, land));
        var knight = game.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == "Kulrath Knight");
        ScenarioKit.Leave(game, knight);
        Assert.False(effects.HasRestriction(land, CombatRestriction.CannotAttack));
        Assert.False(BlockingPairInAGameTests.Allowed(game, attacker, land));
        CountersService.Remove(land, CounterType.MinusOneMinusOne);
        Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, land));
    }

    [Fact]
    public void FourSeatsReadCurrentControlInTheGameCopyAndFork()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var mentor = Put(game, game.Alice, "Deepchannel Mentor");
        var merfolk = Put(game, game.Alice, "Merfolk of the Pearl Trident");
        var third = Put(game, game.Carol, "Merfolk of the Pearl Trident");
        var blocker = Put(game, game.Players[3], "Grizzly Bears");
        Assert.False(BlockingPairInAGameTests.Allowed(game, merfolk, blocker));
        Assert.True(BlockingPairInAGameTests.Allowed(game, third, blocker));
        var copy = GameStateCloner.Clone(game.Players);
        var fork = GameStateCloner.Clone(copy.Players);
        var forkMentor = (Permanent)fork.CardMap[mentor.InstanceId];
        var forkMerfolk = (Permanent)fork.CardMap[merfolk.InstanceId];
        var forkThird = (Permanent)fork.CardMap[third.InstanceId];
        var forkBlocker = (Permanent)fork.CardMap[blocker.InstanceId];
        Assert.False(BlockLegality.CanBlock(forkBlocker, forkMerfolk, out _));
        forkMentor.ActiveEffects!.Register(ControlEffects.Gain(forkMentor, forkThird.Controller!));
        Assert.True(BlockLegality.CanBlock(forkBlocker, forkMerfolk, out _));
        Assert.False(BlockLegality.CanBlock(forkBlocker, forkThird, out _));
        forkMentor.ActiveEffects!.Register(ControlEffects.Gain(forkMerfolk, forkThird.Controller!));
        Assert.False(BlockLegality.CanBlock(forkBlocker, forkMerfolk, out _));
        Assert.False(BlockLegality.CanBlock((Permanent)copy.CardMap[blocker.InstanceId], (Permanent)copy.CardMap[merfolk.InstanceId], out _));
        Assert.False(BlockingPairInAGameTests.Allowed(game, merfolk, blocker));
        mentor.MarkFaceDown();
        Assert.True(BlockingPairInAGameTests.Allowed(game, merfolk, blocker));
        mentor.TurnFaceUp();
        Assert.False(BlockingPairInAGameTests.Allowed(game, merfolk, blocker));
    }

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);
}
