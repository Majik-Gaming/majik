using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TriggeringCastPaymentInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADiscountedCastStillSuppliesItsPaymentAfterItIsCountered(int seats)
    {
        using var game = CastWithTargetsInAGameTests.Table(seats);
        game.SetTurn(game.Alice);
        PlaceWatcher(game);
        game.Place(game.Alice, "Goblin Electromancer");
        game.Place(game.Alice, "Goblin Electromancer");
        var draws = game.Record<CardDrawnEvent>();

        var spell = await CastFixture(game, "{4}{R}", "2R");
        Assert.Equal(3, spell.ManaSpent.Total);
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Equal(5, firing.TriggeringSpellManaValue);
        Assert.Equal(3, firing.TriggeringCastManaSpent);
        Assert.Null(firing.Firing.CastSpell);

        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", spell);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, spell.Card.Zone);
        Assert.Equal(3, draws.Count);
        Assert.All(draws, draw => Assert.Same(game.Alice, draw.Player));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task AFreeCastCarriesZeroOrTheManaActuallyPaidForItsTax(bool tax, int paid)
    {
        using var game = CastWithTargetsInAGameTests.Table(2);
        game.SetTurn(game.Alice);
        PlaceWatcher(game);
        if (tax) game.Place(game.Bob, "Thalia, Guardian of Thraben");
        var card = PlaceSpell(game, "{4}{R}", ZoneType.Exile);
        ExilePlayPermission.Grant(card, game.Alice, PermittedCastPrice.WithoutPayingItsManaCost);
        var way = PlayPermissions.Casts(game.Alice, game.Players, game.Alice, 1).Single(offer => offer.Card == card).Cost;
        if (tax) game.AddMana(game.Alice, "C");

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: way)));
        var firing = Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>());
        Assert.Equal(5, firing.TriggeringSpellManaValue);
        Assert.Equal(paid, firing.TriggeringCastManaSpent);
        var draws = game.Record<CardDrawnEvent>();
        await game.ResolveAsync();
        Assert.Equal(paid, draws.Count);
    }

    [Fact]
    public async Task ManaForKickerAndAnnouncedXCountsIncludingColorlessMana()
    {
        using var game = CastWithTargetsInAGameTests.Table(4);
        game.SetTurn(game.Alice);
        PlaceWatcher(game);
        var creature = game.Place(game.Bob, "Grizzly Bears");
        var kicked = (Card)game.Place(game.Alice, "Tear Asunder", ZoneType.Hand);
        game.AddMana(game.Alice, "CCBG");
        game.Script(game.Alice).QueueTargets([creature]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(kicked, [],
            AdditionalCosts: [PrintedCastCosts.Kicker(kicked)!])));

        var first = Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>());
        Assert.Equal(2, first.TriggeringSpellManaValue);
        Assert.Equal(4, first.TriggeringCastManaSpent);
        game.Script(game.Alice).QueueX(2);
        var variable = await CastFixture(game, "{X}{C}", "CCC");
        Assert.Equal(2, variable.ChosenX);

        var firings = game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed)
            .OfType<TriggeredAbility>().ToArray();
        Assert.Equal(new[] { (2, 4), (3, 3) }, firings.OrderBy(f => f.TriggeringSpellManaValue)
            .Select(f => (f.TriggeringSpellManaValue!.Value, f.TriggeringCastManaSpent!.Value)));
        var draws = game.Record<CardDrawnEvent>();
        await game.ResolveAsync();
        Assert.Equal(7, draws.Count);
        Assert.Equal(ZoneType.Exile, creature.Zone);
    }

    [Fact]
    public async Task ConvokeContributesNoManaAndACancelledCastSuppliesNothing()
    {
        using var game = CastWithTargetsInAGameTests.Table(2);
        game.SetTurn(game.Alice);
        PlaceWatcher(game);
        game.Place(game.Alice, "Mountain");
        var cancelled = PlaceSpell(game, "{R}");
        game.Script(game.Alice).QueueMana(PaymentAnswer.Cancelled);
        await Assert.ThrowsAsync<CastCancelledException>(() => game.CastAsync(game.Alice, cancelled));
        Assert.Equal(ZoneType.Hand, cancelled.Zone);
        Assert.Equal(0, game.Services.Triggers.PendingCount);

        var convoke = CardDefinition.Instant("Fixture Convoke", "{2}{B}").WithKeyword("Convoke")
            .Spell(static _ => { }, new EffectDef.Draw(QuantityDef.Of(0))).Build();
        var card = game.Place(game.Alice, DefinitionBuild.Build(convoke, game.Alice), ZoneType.Hand);
        var elf = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var lion = (Permanent)game.Place(game.Alice, "Savannah Lions");
        game.Script(game.Alice).QueueChoice(options => options.Where(choice => choice == elf || choice == lion).ToArray());
        game.AddMana(game.Alice, "B");

        Assert.True(await game.CastAsync(game.Alice, card));
        Assert.True(elf.IsTapped && lion.IsTapped);
        var firing = Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>());
        Assert.Equal(3, firing.TriggeringSpellManaValue);
        Assert.Equal(1, firing.TriggeringCastManaSpent);
        var draws = game.Record<CardDrawnEvent>();
        await game.ResolveAsync();
        Assert.Single(draws);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopiedTriggerKeepsItsPaymentThroughBlinkOrTheftAndAForkAfterTheSpellIsGone(bool blink)
    {
        using var game = CastWithTargetsInAGameTests.Table(4);
        game.SetTurn(game.Alice);
        var effect = new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.Draw(new QuantityDef.TriggeringCastManaSpent()),
            new EffectDef.GainLife(QuantityDef.AnnouncedX)));
        var source = (Permanent)PlaceWatcher(game, WatcherFrame(effect));
        var incarnation = source.Ref;
        game.Script(game.Alice).QueueX(4);
        var spell = await CastFixture(game, "{X}{R}", "4R");
        using (game.Game.EnterScope())
        {
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, game.Alice);
            Assert.Equal(1, game.Services.Triggers.PendingCount);
            game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
            var entry = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>(),
                entry => entry.Object is TriggeredAbility);
            var copied = OntoTheStack.CopyTriggeredMode(game.Services.Stack, entry, game.Bob, game.Services.EventBus);
            Assert.Equal(5, copied.TriggeringCastManaSpent);
            Assert.Null(copied.Firing.CastSpell);
        }

        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", spell);
        await ResolveTop(game);
        Assert.Equal(ZoneType.Graveyard, spell.Card.Zone);
        if (blink)
        {
            await ScenarioKit.Cast(game, game.Bob, "Flicker of Fate", "1W", source);
            await ResolveTop(game);
            Assert.NotEqual(incarnation, source.Ref);
        }
        else
        {
            using var scope = game.Game.EnterScope();
            game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
            Assert.Same(game.Bob, source.Controller);
        }

        using (game.Game.EnterScope()) game.Game.Leave(game.Players[^1], LeaveReason.Conceded);
        var fork = SandboxGame.From(game.Players, new GameRandom(19), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.True(fork.State.IsComplete);
        Assert.Equal(new int?[] { 5, 5 }, fork.Game.Services.Stack.GetAll().OfType<TriggeredAbility>()
            .Select(firing => firing.TriggeringCastManaSpent));

        // Only the fork loses its copy of the trigger.
        using (fork.Game.EnterScope())
            Assert.True(OracleSpellBinder.CounterSpell(fork.Game.Services.Stack, Assert.IsType<TriggeredAbility>(fork.Game.Services.Stack.Top)));
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        Assert.Equal(5, fork.Game.Players[0].Zones.Hand.Count);
        Assert.Empty(fork.Game.Players[1].Zones.Hand.GetCards());
        Assert.Empty(game.Bob.Zones.Hand.GetCards());
        await game.ResolveAsync();
        Assert.Equal(5, game.Alice.Zones.Hand.Count);
        Assert.Equal(5, game.Bob.Zones.Hand.Count);
        Assert.Equal(24, game.Alice.LifeTotal);
        Assert.Equal(24, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task ThePaymentAndAnnouncedTargetCountUseIndependentSlots()
    {
        using var game = CastWithTargetsInAGameTests.Table(2);
        game.SetTurn(game.Alice);
        var when = new TriggerDef.SpellCast(TriggerPlayer.You, null, null,
            new TriggerDef.SpellCast.AnnouncedTargetTest.OneOrMoreWithCount());
        PlaceWatcher(game, new TriggeredAbilityDef(when, new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.Draw(new QuantityDef.TriggeringCastTargetCount()),
            new EffectDef.Draw(new QuantityDef.TriggeringCastManaSpent())))));
        game.Place(game.Alice, "Thalia, Guardian of Thraben");
        await ScenarioKit.Cast(game, game.Alice, "Shock", "CR", game.Bob);
        var firing = Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>());
        Assert.Equal(1, firing.TriggeringAmount);
        Assert.Equal(2, firing.TriggeringCastManaSpent);
        Assert.Null(firing.TriggeringSpellManaValue);

        var draws = game.Record<CardDrawnEvent>();
        await game.ResolveAsync();
        Assert.Equal(3, draws.Count);
    }

    [Fact]
    public void OnlyCastFramesSupplyTheTypedOperandAndTheWriterKeepsIt()
    {
        var effect = new EffectDef.Draw(new QuantityDef.TriggeringCastManaSpent());
        var cast = new TriggerDef.SpellCast(TriggerPlayer.You, null);
        var frame = new TriggeredAbilityDef(cast, effect);
        Assert.True(TriggerProduct.HasCompatibleAmount(frame));
        Assert.Equal("new TriggeredAbilityDef(new TriggerDef.SpellCast(TriggerPlayer.You, null), " +
            "new EffectDef.Draw(new QuantityDef.TriggeringCastManaSpent()))",
            frame.SourceIn(new DefinitionSourceWriter("Fixture")));
        Assert.Equal(frame, new TriggeredAbilityDef(new TriggerDef.SpellCast(TriggerPlayer.You, null),
            new EffectDef.Draw(new QuantityDef.TriggeringCastManaSpent())));

        TriggerDef[] invalid =
        [
            new TriggerDef.EntersSelf("this creature"),
            new TriggerDef.SpellCastOrCopied(new CostSpellFilter.Type(CardType.Instant)),
        ];
        foreach (var when in invalid)
        {
            Assert.Throws<ArgumentException>(() => new TriggeredAbilityDef(when, effect));
            var other = new TriggeredAbilityDef(when, new EffectDef.Draw(QuantityDef.Of(1)));
            Assert.Throws<ArgumentException>(() => other with { Effect = effect });
        }
    }

    private static TriggeredAbilityDef WatcherFrame(EffectDef? effect = null) => new(
        new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Except(new CostSpellFilter.Type(CardType.Creature))),
        effect ?? new EffectDef.Draw(new QuantityDef.TriggeringCastManaSpent()));

    private static ICard PlaceWatcher(TestGame game, TriggeredAbilityDef? frame = null) =>
        game.Place(game.Alice, DefinitionBuild.Build(WatcherDefinition(frame), game.Alice));

    private static CardDefinition WatcherDefinition(TriggeredAbilityDef? frame = null) =>
        CardDefinition.Creature("Fixture Paid Cast Watcher", "", 2, 2).WithAbility(frame ?? WatcherFrame()).Build();

    private static Card PlaceSpell(TestGame game, string cost, ZoneType zone = ZoneType.Hand)
    {
        var definition = CardDefinition.Instant("Fixture Paid Spell", cost)
            .Spell(static _ => { }, new EffectDef.Draw(QuantityDef.Of(0))).Build();
        return (Card)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), zone);
    }

    private static async Task<Spell> CastFixture(TestGame game, string cost, string mana)
    {
        var card = PlaceSpell(game, cost);
        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, card));
        return Assert.IsType<Spell>(game.Services.Stack.Top);
    }

    private static async Task ResolveTop(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
    }
}
