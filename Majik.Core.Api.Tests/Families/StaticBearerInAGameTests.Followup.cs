using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Each row plays a different wrong attachment condition and proves that the game rejects it.")]
public sealed partial class StaticBearerInAGameTests
{
    [Theory]
    [InlineData("Gift of Fangs", "swapped arms")]
    [InlineData("Gift of Fangs", "both arms")]
    [InlineData("Predator's Gambit", "asks the Aura's controller")]
    [InlineData("Abzan Runemark", "asks the bearer's controller")]
    [InlineData("Face of Divinity", "counts itself")]
    [InlineData("Bride's Gown", "accepts an opposing host")]
    public void ThePrintedAttachmentGameRejectsAnIncorrectCondition(string name, string fault)
    {
        using var game = Table(2);
        using var scope = game.Game.EnterScope();
        var host = game.Place(game.Bob, new Creature("Bearer", "{1}", 3, 5));
        var source = name == "Bride's Gown" ? Build(game, name) : Enchant(game, name, host);
        switch (fault)
        {
            case "asks the Aura's controller":
                game.Place(game.Alice, new Creature("Other Creature", "{1}", 1, 1));
                break;
            case "asks the bearer's controller":
                game.Place(game.Bob, new Creature("Green Creature", "{G}", 1, 1));
                break;
            case "accepts an opposing host":
                source.AttachTo(host);
                Build(game, "Groom's Finery").AttachTo(host);
                break;
        }

        ExpectPrintedOutcome();
        var service = game.Services.Effects;
        var conditional = service.RegisteredEffects.OfType<DefinedStaticEffect>()
            .Where(effect => effect.Anchor == source
                && effect.Def.Affects is AttachedToSelector { Filter: ObjectFilter.And }).ToArray();
        foreach (var effect in conditional)
        {
            var guard = Assert.IsType<ObjectFilter.And>(((AttachedToSelector)effect.Def.Affects).Filter).B;
            var incorrect = fault switch
            {
                "swapped arms" => !guard,
                "both arms" => ObjectFilter.Any,
                "asks the Aura's controller" => new ObjectFilter.SourceMatches(Assert.IsType<ObjectFilter.ReadAsController>(guard).Condition),
                "asks the bearer's controller" => new ObjectFilter.ReadAsController(Assert.IsType<ObjectFilter.SourceMatches>(guard).Condition),
                "counts itself" => ObjectFilter.HasAttached(ObjectFilter.Is(CardSubtype.Aura)),
                "accepts an opposing host" => ObjectFilter.OnTheBattlefield(ObjectFilter.Named("Groom's Finery")
                    & new ObjectFilter.AttachedToMatching(ObjectFilter.Is(CardType.Creature))),
                _ => throw new ArgumentOutOfRangeException(nameof(fault)),
            };
            service.Unregister(effect);
            var changed = new ContinuousEffectDef(Selector.AttachedToMatching(incorrect), effect.Def.Parts, effect.Def.Duration);
            service.Register(new DefinedStaticEffect(changed, effect.Layer, source));
        }
        Assert.NotEmpty(conditional);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(ExpectPrintedOutcome);

        void ExpectPrintedOutcome()
        {
            switch (name)
            {
                case "Gift of Fangs": Assert.Equal(1, host.GetEffectivePower()); break;
                case "Predator's Gambit": Assert.True(host.HasEffectiveKeyword("Intimidate")); break;
                case "Abzan Runemark": Assert.False(host.HasEffectiveKeyword("Vigilance")); break;
                case "Face of Divinity":
                case "Bride's Gown": Assert.False(host.HasEffectiveKeyword("First strike")); break;
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsHoldAnAuraWithNoUsefulBearer(bool client)
    {
        using var game = Table(2);
        using var scope = game.Game.EnterScope();
        game.Place(game.Alice, new Creature("Colorless Creature", "{1}", 3, 5));
        var shield = Build(game, "Shield of the Oversoul", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "WWW");
        var bot = AttachmentBot(game, client);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        game.Place(game.Alice, new Creature("Green Creature", "{G}", 3, 5));
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(shield, cast.Card);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsPayForExactlyOneMoveToABetterBearer(bool client)
    {
        using var game = Table(2);
        using var scope = game.Game.EnterScope();
        var ordinary = game.Place(game.Alice, new Creature("Ordinary", "{1}", 3, 5));
        var equal = game.Place(game.Alice, new Creature("Equal", "{1}", 3, 5));
        var maul = Build(game, "Tenza, Godo's Maul");
        maul.AttachTo(ordinary);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "6");
        var bot = AttachmentBot(game, client);
        var activations = game.Record<AbilityActivatedEvent>();
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        var better = game.Place(game.Alice, new Creature("Legend", "{R}", 3, 5, supertypes: [CardSupertype.Legendary]));
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        var equip = Assert.IsType<EquipActivatedAbility>(action.Ability);
        var targets = await bot.ChooseTargetsAsync(game.Context(game.Alice),
            equip.TargetCreature.WithCandidates([ordinary, equal, better]).WithSourceLabel(maul));
        targets.Should().Equal(better);
        Assert.True(await game.ActivateAsync(game.Alice, equip, better));
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        await game.ResolveAsync();
        maul.AttachedTo.Should().BeSameAs(better);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, "3");
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        var committed = activations.Should().ContainSingle().Subject.Ability;
        Assert.Same(maul, committed.Source);
        Assert.Equal(equip.Id, Assert.IsAssignableFrom<ActivatedAbility>(committed).ActivatedFromId);
    }

    [Fact]
    public async Task RageForecastsTheAttackAndLosesItsBearerWhenCombatEnds()
    {
        using var game = Table(2);
        using var scope = game.Game.EnterScope();
        var attacker = game.Place(game.Alice, new Creature("Bearer", "{1}", 3, 1));
        attacker.ClearSummoningSickness();
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var support = PtEffects.PumpUntilEndOfTurn(attacker, 0, 1);
        game.Services.Effects.Register(support);
        Enchant(game, "Tahngarth's Rage", attacker);
        game.SetTurn(game.Alice);
        var forecast = StaticCombatPolicy.For(game.Alice)!;
        forecast.After([]).Damage(attacker).Should().Be(1);
        forecast.After([attacker]).Damage(attacker).Should().Be(6);
        game.Services.EventBus.Subscribe<AttackersDeclaredEvent>(_ => game.Services.Effects.Unregister(support));
        game.SetAgent(game.Alice, AttachmentBot(game, false));
        var damage = game.Record<CombatDamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);
        damage.Should().ContainSingle(hit => hit.SourceCard == attacker && hit.Amount == 6);
        attacker.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task BlowgunForecastsDeathtouchInPlaceOfReachOnItsControllersTurn()
    {
        using var game = Table(2);
        using var scope = game.Game.EnterScope();
        var attacker = game.Place(game.Alice, new Creature("Bearer", "{1}", 2, 3));
        attacker.ClearSummoningSickness();
        game.Place(game.Alice, "Forest", ZoneType.Library);
        Build(game, "Hunter's Blowgun").AttachTo(attacker);
        game.SetTurn(game.Bob);
        attacker.HasEffectiveKeyword("Reach").Should().BeTrue();
        var forecast = StaticCombatPolicy.For(game.Alice, forecastAttack: true)!.After([attacker]);
        forecast.Has(attacker, "Deathtouch").Should().BeTrue();
        forecast.Has(attacker, "Reach").Should().BeFalse();
        game.SetAgent(game.Alice, AttachmentBot(game, true));
        var dealtWithDeathtouch = false;
        game.Services.EventBus.Subscribe<CombatDamageDealtEvent>(hit =>
        {
            if (hit.SourceCard == attacker)
                dealtWithDeathtouch = attacker.HasEffectiveKeyword("Deathtouch") && !attacker.HasEffectiveKeyword("Reach");
        });

        await game.RunTurnAsync(game.Alice);
        dealtWithDeathtouch.Should().BeTrue();
        game.SetTurn(game.Bob);
        attacker.HasEffectiveKeyword("Reach").Should().BeTrue();
        attacker.HasEffectiveKeyword("Deathtouch").Should().BeFalse();
    }

    private static IPlayerAgent AttachmentBot(TestGame game, bool client) =>
        client ? BotSeat.Create(game.Alice, "Midrange", seed: 11) : new HeuristicBotAgent();
}
