using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

internal static class WatchedConditionLineGame
{
    private static ConditionDef? AtDeclaration(TriggerDef trigger) => trigger switch
    {
        TriggerDef.AttacksOrBlocksSelf attack => attack.While,
        TriggerDef.PlayerAttacks attack => attack.While,
        _ => null,
    };

    internal static bool Plays(TriggeredAbilityDef frame) =>
        AtDeclaration(frame.When) is not null || frame.If is ConditionDef.PreviousTurn
        or ConditionDef.HasAttached { SaysThisCreature: true }
        or ConditionDef.SourceTapState { ChecksEnchantedCreature: true }
        || frame.When is TriggerDef.EachUpkeep && frame.If is ConditionDef.YouControlNone
        || frame.When is TriggerDef.YourStep { Step: StepStateType.Upkeep }
            && (frame.If is ConditionDef.YouAreTheMonarch && frame.Effect is EffectDef.RestrictCombat
                || frame.Effect is EffectDef.PutCounters { Who: Affected.AttachedHost }
                or EffectDef.Conditional { Then: EffectDef.LoseLife })
        || frame.When is TriggerDef.ObjectEnters && frame.Effect is EffectDef.DoubleSourcePower
        || frame.When is TriggerDef.AttacksOrBlocksSelf
            && (frame.If is ConditionDef.YouControl || frame.Effect is EffectDef.Conditional)
        || frame.When is TriggerDef.AttacksOrBlocksSelf && frame.Effect is EffectDef.GainLife
            { Amount.AsCounted.Expression: Quantity.CountOf { Selector: ZoneSelector { Filter: var counted } } }
            && PowerFloor(counted) is not null
        || frame.When is TriggerDef.AttacksOrBlocksSelf && frame.Effect is EffectDef.CreateCreatureTokens { Keywords: ["Forestwalk"] }
        || frame.When is TriggerDef.EachUpkeep
            && frame.Effect is EffectDef.Untap { Who: Affected.Each } or EffectDef.Tap { Who: Affected.AttachedHost }
        || frame.When is TriggerDef.BlockChange { Kind: TriggerDef.BlockEventKind.AttacksOrBlocks, Host: not null }
            && frame.Effect is EffectDef.SacrificeSource
        || frame.When is TriggerDef.DamageReceivedSelf && frame.Effect is EffectDef.PutCounters
            { Who: Affected.ThisObject { PrintedReference: "her" } };

    private static int? PowerFloor(ObjectFilter filter) => filter switch
    {
        ObjectFilter.PowerCompared { AtLeast: true } power => power.Value,
        ObjectFilter.And(var left, var right) => PowerFloor(left) ?? PowerFloor(right),
        _ => null,
    };

    internal static Task PlayReading(TestGame game, TriggeredAbilityDef printed, TriggeredAbilityDef? actual)
    {
        var aura = printed.When is TriggerDef.BlockChange { Host: not null }
            || printed.Effect is EffectDef.Tap { Who: Affected.AttachedHost } or EffectDef.PutCounters { Who: Affected.AttachedHost }
                or EffectDef.SacrificeSource { Object.PrintedReference: "this Aura" };
        var you = game.Alice;
        var fixture = aura
            ? CardDefinition.Enchantment("Fixture Watcher", "").WithSubtype(CardSubtype.Aura)
                .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef())
            : CardDefinition.Creature("Fixture Watcher", "", 2, 5);
        if (actual is not null) fixture.WithAbility(actual);
        var source = (Permanent)game.Place(you, DefinitionBuild.Build(fixture.Build(), you));
        if (aura) source.AttachAura(Bear(game, game.Players[^1]));
        return Play(game, source, printed);
    }

    internal static async Task Play(TestGame game, Permanent source, TriggeredAbilityDef printed)
    {
        var you = source.Controller!;
        var foe = game.Players.Last(player => player != you);
        var yours = Bear(game, you);
        var theirs = Bear(game, foe);
        var attacker = source.IsEffectivelyCreature() ? source : yours;
        var host = source.Enchanted as Permanent;
        var condition = AtDeclaration(printed.When) ?? printed.If;
        if (condition is ConditionDef.PreviousTurn history)
            await CompletePriorTurn(game, you, foe, history);
        else if (condition is ConditionDef.HasAttached)
        {
            var aura = (Permanent)game.Place(foe, "Curse of Chains");
            aura.AttachAura(source);
        }
        else if (condition is ConditionDef.YouAreTheMonarch)
            new MonarchConditionGame().Set(game, you, "you're the monarch", met: true);
        else if (condition is ConditionDef.CreaturesYouControlTotalPower total)
            new WatchedCreatureFixtures.Creature(Power: total.AtLeast).Place(game, you);
        else if (condition is ConditionDef.YouControl { Filter: var filter })
        {
            if (filter is ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Planeswalker }, ObjectFilter.HasCardSubtype walker))
                game.Place(you, DefinitionBuild.Build(CardDefinition.Planeswalker("Fixture Walker", "", 4)
                    .WithSubtype(walker.Subtype).Build(), you));
            else
            {
                var type = filter is ObjectFilter.HasCardSubtype subtype ? subtype.Subtype : CardSubtype.Dinosaur;
                new WatchedCreatureFixtures.Creature(Power: PowerFloor(filter) ?? 3, Type: type).Place(game, you);
            }
        }

        if (printed is { When: TriggerDef.AttacksOrBlocksSelf, Effect: EffectDef.GainLife })
            new WatchedCreatureFixtures.Creature(Power: 4).Place(game, you);
        object target = printed.Effect switch
        {
            EffectDef.RestrictCombat => theirs,
            EffectDef.Instructions { Steps: [EffectDef.LoseLife { Who: LifeLosers.Target }, ..] } => foe,
            _ => attacker,
        };
        if (printed.Targets.Count > 0) game.Script(you).QueueTargets([target]);
        var check = Observe(game, you, source, host, target, printed.Effect);

        switch (printed.When)
        {
            case TriggerDef.AttacksOrBlocksSelf or TriggerDef.PlayerAttacks or TriggerDef.BlockChange:
                var combatant = printed.When is TriggerDef.BlockChange ? host! : attacker;
                await Declare(game, combatant.Controller!, (combatant, combatant.Controller == you ? foe : you));
                Assert.Contains(game.Services.Stack.GetAll().OfType<TriggeredAbility>(), fire => fire.Source == source);
                await game.ResolveAsync();
                break;
            case TriggerDef.ObjectEnters entry:
                game.Enter(you, entry.IsLandfall ? "Forest" : "Grizzly Bears");
                await game.ResolveAsync();
                break;
            case TriggerDef.DamageReceivedSelf:
                game.SetTurn(foe);
                var shock = game.Place(foe, "Shock", ZoneType.Hand);
                game.AddMana(foe, "{R}");
                Assert.True(await game.CastAsync(foe, shock, source));
                await game.ResolveAsync();
                break;
            default:
                var active = printed.When is TriggerDef.YourStep ? you : foe;
                game.SetTurn(active);
                game.Script(active).QueuePriorityAt(StepStateType.Upkeep, _ =>
                {
                    Assert.Contains(game.Services.Stack.GetAll().OfType<TriggeredAbility>(), fire => fire.Source == source);
                    return PriorityAction.Pass;
                });
                await game.BeginStepAsync(StepStateType.Upkeep);
                break;
        }
        check();
    }

    private static async Task CompletePriorTurn(TestGame game, Player you, Player foe, ConditionDef.PreviousTurn history)
    {
        if (history.Fact == ConditionDef.PreviousTurnFact.OnePlayerCastSpells)
        {
            foreach (var _ in Enumerable.Range(0, history.Minimum))
            {
                var spell = game.Place(foe, "Opt", ZoneType.Hand);
                game.Script(foe).QueuePriorityAt(StepStateType.End, _ =>
                {
                    game.AddMana(foe, "{U}");
                    return new PriorityAction.CastSpell(spell, []);
                });
            }
        }
        else
            game.Script(foe).QueuePriorityAt(StepStateType.End, _ =>
            {
                if (history.Fact == ConditionDef.PreviousTurnFact.AnotherCreatureEntered)
                    game.Enter(you, "Grizzly Bears");
                else (history.Fact == ConditionDef.PreviousTurnFact.ControllerLostLife ? you : foe).LoseLife(1);
                return PriorityAction.Pass;
            });
        await game.RunTurnAsync(foe, 2);
    }

    private static Action Observe(TestGame game, Player you, Permanent source, Permanent? host, object target, EffectDef effect)
    {
        Permanent Recipient(Affected who) => who switch
        {
            Affected.AttachedHost => host!,
            Affected.Target => (Permanent)target,
            _ => source,
        };

        switch (effect)
        {
            case EffectDef.Sequence { Steps: var steps }:
                var checks = steps.Select(step => Observe(game, you, source, host, target, step)).ToArray();
                return () => Assert.All(checks, check => check());
            case EffectDef.Conditional conditional:
                return Observe(game, you, source, host, target, conditional.Then);
            case EffectDef.PutCounters counters:
                var put = Recipient(counters.Who);
                var previous = put.Counters.Count(counters.Counter);
                return () => Assert.Equal(previous + counters.Count, put.Counters.Count(counters.Counter));
            case EffectDef.ModifyPt { Power: QuantityDef.Fixed powerChange, Toughness: QuantityDef.Fixed toughnessChange } pump:
                var body = Recipient(pump.Who);
                var (power, toughness) = (body.GetEffectivePower(), body.GetEffectiveToughness());
                return () => Assert.Equal((power + powerChange.Value, toughness + toughnessChange.Value),
                    (body.GetEffectivePower(), body.GetEffectiveToughness()));
            case EffectDef.GrantKeywords grant:
                return () => Assert.All(grant.Keywords, keyword => Assert.True(Recipient(grant.Who).HasEffectiveKeyword(keyword.Name)));
            case EffectDef.DoubleSourcePower:
                var doubled = source.GetEffectivePower() * 2;
                return () => Assert.Equal(doubled, source.GetEffectivePower());
            case EffectDef.SacrificeSource:
                return () => Assert.Equal(ZoneType.Graveyard, source.Zone);
            case EffectDef.RestrictCombat restriction:
                var restricted = restriction.Who is Affected.Each
                    ? you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(p => p.IsEffectivelyCreature()).ToArray()
                    : [Recipient(restriction.Who)];
                return () => Assert.All(restricted, item => Assert.All(restriction.Restrictions,
                    kind => Assert.True(game.Services.Effects.HasRestriction(item, kind))));
            case EffectDef.Untap { Who: Affected.Each }:
                var permanents = game.Players.SelectMany(p => p.Zones.Battlefield.CardsView.OfType<Permanent>()).ToArray();
                foreach (var item in permanents) item.Tap();
                return () => Assert.All(permanents, item => Assert.Equal(
                    !item.IsEffectivelyCreature() && !item.HasType(CardType.Land), item.IsTapped));
            case EffectDef.Untap untap:
                return () => Assert.False(Recipient(untap.Who).IsTapped);
            case EffectDef.Tap tap:
                return () => Assert.True(Recipient(tap.Who).IsTapped);
            case EffectDef.ExileTopForPlay { Count: QuantityDef.Fixed count, ChooseOne: false } exile:
                LookAndTakeEffectGame.Stock(game, you, ["Forest", "Memnite"]);
                var top = you.Zones.Library.CardsView.Take(count.Value).Select(card => card.InstanceId).ToArray();
                var moves = game.Record<CardMovedEvent>();
                return () =>
                {
                    var exiled = moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Exile)
                        .Select(move => Assert.IsAssignableFrom<Card>(move.ArrivedCard)).ToArray();
                    Assert.Equal(top, exiled.Select(card => card.InstanceId));
                    Assert.All(exiled, card =>
                    {
                        Assert.Same(you, card.RuntimeExileCastAllowedCaster);
                        Assert.Equal(exile.Expiry, card.RuntimeExilePlayWindow?.Expiry);
                    });
                };
            case EffectDef.Draw { Count: QuantityDef.Fixed draw }:
                var hand = you.Zones.Hand.Count;
                return () => Assert.Equal(hand + draw.Value, you.Zones.Hand.Count);
            case EffectDef.LoseLife { Amount: QuantityDef.Fixed lose } loss:
                var loser = loss.Who == LifeLosers.Target ? (Player)target : you;
                var beforeLoss = loser.LifeTotal;
                return () => Assert.Equal(beforeLoss - lose.Value, loser.LifeTotal);
            case EffectDef.GainLife gain:
                var beforeGain = you.LifeTotal;
                var amount = gain.Amount is QuantityDef.Fixed fixedGain ? fixedGain.Value :
                    gain.Amount.AsCounted?.Expression is Quantity.CountOf { Selector: ZoneSelector { Filter: var counted } }
                    && PowerFloor(counted) is { } minimum
                        ? you.Zones.Battlefield.CardsView.OfType<Permanent>()
                            .Count(item => item.IsEffectivelyCreature() && item.GetEffectivePower() >= minimum)
                        : throw new ArgumentOutOfRangeException(nameof(effect), effect, "Missing life total observation.");
                return () => Assert.Equal(beforeGain + amount, you.LifeTotal);
            case EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed number } tokens:
                var seen = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(p => p.IsToken).ToHashSet();
                return () =>
                {
                    var made = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(p => p.IsToken && !seen.Contains(p)).ToArray();
                    Assert.Equal(number.Value, made.Length);
                    Assert.All(made, token =>
                    {
                        Assert.Equal((tokens.Power, tokens.Toughness), (token.GetEffectivePower(), token.GetEffectiveToughness()));
                        Assert.All(tokens.Subtypes, type => Assert.True(token.HasSubtype(type)));
                        Assert.All(tokens.Keywords, keyword => Assert.True(token.HasEffectiveKeyword(keyword)));
                    });
                };
            default:
                throw new ArgumentOutOfRangeException(nameof(effect), effect, "Missing watched instruction observation.");
        }
    }
}
