using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers.Legacy;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(AttachedLayerTransformationFamily.FamilyName)]
public sealed partial class AttachedLayerTransformationInAGameTests
{
    private const string Transformation = "Kenrith's Transformation";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => Expected.ContainsKey(card.Name);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Transformation, 1)]
    [Validates(Transformation, 2)]
    public async Task TheAuraDrawsOnceAndChangesTheCurrentHost(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library, Commanders: ["Ghalta, Primal Hunger"]);
        using var game = new TestGame(alice: seat, bob: seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var caster = game.Players[^1];
        game.SetTurn(caster);
        var host = (Permanent)game.Place(game.Alice, "Hope of Ghirapur");
        CountersService.Add(host, CounterType.PlusOnePlusOne);
        var top = caster.Zones.Library.CardsView[0];
        var draws = game.Record<CardDrawnEvent>();
        var aura = await ScenarioKit.Cast(game, caster, Transformation, "1G", host);
        Assert.Empty(draws);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, aura.Zone);
        Assert.Same(host, ((Permanent)aura).AttachedTo);
        var draw = Assert.Single(draws);
        Assert.Same(caster, draw.Player);
        Assert.Same(top, draw.Card);
        AssertElk(game.Services.Effects, host, 4, 4);
        Assert.True(host.HasEffectiveSupertype(CardSupertype.Legendary));
        Assert.False(host.HasEffectiveKeyword("Flying"));
        Assert.Empty(host.Abilities);
        Assert.Equal(0, game.Services.Effects.TypePasses);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnIllegalTargetDoesNotLetTheAuraEnterOrDraw(bool returns)
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ScenarioKit.Library));
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = await ScenarioKit.Cast(game, game.Alice, Transformation, "1G", target);
        var draws = game.Record<CardDrawnEvent>();
        ScenarioKit.Leave(game, target, ZoneType.Exile);
        if (returns)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        }

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        Assert.Null(((Permanent)aura).AttachedTo);
        Assert.Empty(draws);
    }

    [Fact]
    public async Task AnAnimatedLandStaysACreatureAfterItsOwnAnimationExpires()
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(alice: seat, bob: seat, carol: seat);
        var land = (Permanent)game.Place(game.Bob, "Mutavault");
        TypeEffects.RegisterLandAnimation(game.Services.Effects, land, CardSubtype.Elemental, 2, 2,
            grantsHaste: false, expiresAtEndOfTurn: true);
        var moon = game.Place(game.Carol, "Blood Moon");
        Assert.True(CurrentCharacteristics.HasType(land, CardType.Land));
        Assert.True(CurrentCharacteristics.HasType(land, CardType.Creature));
        Assert.Contains(LegacyBoard.ReadTypeLayer(game.Game).Applications[land.Ref],
            step => ReferenceEquals(step.Effect.StaticAbilityOf, moon));
        var aura = await ScenarioKit.Cast(game, game.Alice, Transformation, "1G", land);
        await game.ResolveAsync();

        AssertElk(game.Services.Effects, land, 3, 3);
        // CR 613.8a: the Moon's recipients depend on the Aura's type change, even with the older timestamp.
        Assert.DoesNotContain(LegacyBoard.ReadTypeLayer(game.Game).Applications[land.Ref],
            step => ReferenceEquals(step.Effect.StaticAbilityOf, moon));
        Assert.False(CurrentCharacteristics.HasSubtype(land, CardSubtype.Mountain));
        Assert.Empty(Payment.AbilitiesOf(land, game.Services.Effects));
        await game.RunTurnAsync(game.Bob);
        Assert.Same(land, ((Permanent)aura).AttachedTo);
        AssertElk(game.Services.Effects, land, 3, 3);

        ScenarioKit.Leave(game, aura);
        Assert.True(CurrentCharacteristics.HasType(land, CardType.Land));
        Assert.True(CurrentCharacteristics.HasSubtype(land, CardSubtype.Mountain));
        Assert.False(CurrentCharacteristics.HasType(land, CardType.Creature));
    }

    [Fact]
    public async Task EarlierAndLaterEffectsRespectTheAttachmentTimestamp()
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ScenarioKit.Library), carol: new());
        var service = game.Services.Effects;
        var original = (Permanent)game.Place(game.Carol, "Ornithopter");
        var first = Assert.Single(TokenFactory.CreateCopies(original, game.Bob, zones: game.Services.Zones));
        var second = (Permanent)game.Place(game.Carol, "Wind Drake");
        service.Register(PtEffects.BecomesPt(first, 8, 8));
        service.Register(ColorEffects.BecomesColors(first, [ManaColor.Black]));
        service.Register(AbilityEffects.Grant(first, "Haste"));
        service.Register(PtEffects.PumpUntilEndOfTurn(first, 2, 1));
        CountersService.Add(first, CounterType.PlusOnePlusOne);

        var aura = (Permanent)await ScenarioKit.Cast(game, game.Alice, Transformation, "1G", first);
        await game.ResolveAsync();
        AssertElk(service, first, 6, 5);
        Assert.False(first.HasEffectiveKeyword("Flying"));
        Assert.False(first.HasEffectiveKeyword("Haste"));
        Assert.True(original.HasEffectiveKeyword("Flying"));

        service.Register(PtEffects.BecomesPt(first, 5, 6));
        service.Register(ColorEffects.BecomesColors(first, [ManaColor.White]));
        service.Register(AbilityEffects.Grant(first, "Reach"));
        service.Register(ControlEffects.Gain(first, game.Carol));
        Assert.Same(game.Carol, first.Controller);
        Assert.Same(game.Alice, aura.Controller);
        Assert.Same(first, aura.AttachedTo);
        Assert.Equal((8, 8), (first.GetEffectivePower(), first.GetEffectiveToughness()));
        Assert.Equal(ManaColor.White, Assert.Single(service.EffectiveColors(first)));
        Assert.True(first.HasEffectiveKeyword("Reach"));

        service.Register(PtEffects.BecomesPt(second, 7, 7));
        service.Register(AbilityEffects.Grant(second, "Menace"));
        var draws = game.Record<CardDrawnEvent>();
        aura.AttachTo(second);
        Assert.False(CurrentCharacteristics.HasSubtype(first, CardSubtype.Elk));
        Assert.True(CurrentCharacteristics.HasType(first, CardType.Artifact));
        Assert.True(first.HasEffectiveKeyword("Flying"));
        Assert.True(first.HasEffectiveKeyword("Haste"));
        AssertElk(service, second, 3, 3);
        Assert.False(second.HasEffectiveKeyword("Menace"));
        Assert.Empty(draws);

        ScenarioKit.Leave(game, aura);
        Assert.Equal((7, 7), (second.GetEffectivePower(), second.GetEffectiveToughness()));
        Assert.Equal(ManaColor.Blue, Assert.Single(service.EffectiveColors(second)));
        Assert.True(second.HasEffectiveKeyword("Menace"));
    }

    [Fact]
    public async Task ThePartsThatStartedContinueWhenTheAuraLosesItsOwnAbilities()
    {
        using var game = new TestGame(alice: new TestSeat(Deck: ScenarioKit.Library));
        var host = (Permanent)game.Place(game.Bob, "Wind Drake");
        var aura = (Permanent)await ScenarioKit.Cast(game, game.Alice, Transformation, "1G", host);
        await game.ResolveAsync();
        game.Services.Effects.Register(AbilityEffects.LoseAll(aura));

        Assert.Empty(aura.Abilities);
        AssertElk(game.Services.Effects, host, 3, 3);
        Assert.False(host.HasEffectiveKeyword("Flying"));
    }

    [Fact]
    public async Task ACopiedAuraEntersAttachedDrawsForItsControllerAndKeepsItsOwnHostInAFork()
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(alice: seat, bob: seat, carol: seat);
        var first = (Permanent)game.Place(game.Bob, "Wind Drake");
        var second = (Permanent)game.Place(game.Carol, "Ornithopter");
        var aura = (Permanent)await ScenarioKit.Cast(game, game.Alice, Transformation, "1G", first);
        await game.ResolveAsync();

        var draws = game.Record<CardDrawnEvent>();
        var top = game.Bob.Zones.Library.CardsView[0];
        var copy = Assert.Single(TokenFactory.CreateCopies(aura, game.Bob, zones: game.Services.Zones,
            auraEntry: AuraEntry.AttachedTo(second)));
        Assert.Same(second, copy.AttachedTo);
        Assert.Empty(draws);
        var fork = SandboxGame.From(game.Players, new GameRandom(183), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.Empty(fork.State.StackCopyIssues);
        var forkFirst = (Permanent)fork.State.CardMap[first.InstanceId];
        var forkSecond = (Permanent)fork.State.CardMap[second.InstanceId];
        var forkCopy = (Permanent)fork.State.CardMap[copy.InstanceId];
        Assert.Same(forkSecond, forkCopy.AttachedTo);
        AssertElk(fork.Game.Services.Effects, forkFirst, 3, 3);
        AssertElk(fork.Game.Services.Effects, forkSecond, 3, 3);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Contains(fork.State.PlayerMap[game.Bob].Zones.Hand.CardsView, card => card.InstanceId == top.InstanceId);

        await game.ResolveAsync();
        var draw = Assert.Single(draws);
        Assert.Same(game.Bob, draw.Player);
        Assert.Same(top, draw.Card);
        ScenarioKit.Leave(game, copy);
        AssertElk(game.Services.Effects, first, 3, 3);
        Assert.True(second.HasEffectiveKeyword("Flying"));
    }

    private static void AssertElk(ContinuousEffectsService effects, Permanent creature, int power, int toughness)
    {
        var values = effects.Compute(creature);
        Assert.Equal(CardType.Creature, Assert.Single(values.Types));
        Assert.Equal(CardSubtype.Elk, Assert.Single(values.Subtypes));
        Assert.Equal(ManaColor.Green, Assert.Single(values.Colors));
        Assert.Equal(ManaColor.Green, Assert.Single(effects.EffectiveColors(creature)));
        Assert.Equal((power, toughness), (creature.GetEffectivePower(), creature.GetEffectiveToughness()));
    }
}
