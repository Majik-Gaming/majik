using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using BlockRequest = Majik.Core.Combat.BlockRequest;
using Majik.Core.Combat;
using Majik.Core.Combat.Declarations;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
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

    internal static Task PlayReading(TestGame game, TriggeredAbilityDef printed, TriggeredAbilityDef? actual,
        bool sourceLeaves)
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
        return Play(game, source, printed, sourceLeaves);
    }

    /// <summary>The line in a game. Every condition first stands on a board on which it is just not met and its nearest wrong
    /// reading is, and nothing may trigger there (CR 603.2, 603.4).</summary>
    internal static async Task Play(TestGame game, Permanent source, TriggeredAbilityDef printed, bool sourceLeaves = false)
    {
        var you = source.Controller!;
        var foe = game.Players.Last(player => player != you);
        var atDeclaration = AtDeclaration(printed.When);
        var condition = atDeclaration ?? printed.If;
        var onResolution = printed.Effect is EffectDef.Conditional { Condition: ConditionDef.YouControlNone none } ? none.Filter : null;
        // "another non-Human creature" is asked beside a Human, so that only the source itself could answer looser words.
        var yours = atDeclaration is null && condition is ConditionDef.YouControl
            ? new WatchedCreatureFixtures.Creature(Type: CardSubtype.Human).Place(game, you) : Bear(game, you);
        var theirs = Bear(game, foe);
        var attacker = source.IsEffectivelyCreature() ? source : yours;
        var host = source.Enchanted as Permanent;

        if (printed is { When: TriggerDef.AttacksOrBlocksSelf, Effect: EffectDef.GainLife })
            new WatchedCreatureFixtures.Creature(Power: 4).Place(game, you);
        object target = printed.Effect switch
        {
            EffectDef.RestrictCombat => theirs,
            EffectDef.Instructions { Steps: [EffectDef.LoseLife { Who: LifeLosers.Target }, ..] } => foe,
            // With the source gone, a target that was the source would leave nothing to see.
            _ => sourceLeaves ? yours : attacker,
        };

        // One event: whether it fires the ability, what is done in response, and whether the instruction then happens.
        async Task Occurs(Func<Action, Task> happen, bool fires = true, bool applies = true, Action? response = null)
        {
            if (printed.Targets.Count > 0) game.Script(you).QueueTargets([target]);
            var check = fires && applies ? Observe(game, you, source, host, target, printed.Effect, sourceLeaves) : () => { };
            var firings = game.Record<TriggeredAbilityTriggeredEvent>();
            await happen(() =>
            {
                response?.Invoke();
                if (fires && !applies) check = Unchanged(game, you, source, host);
            });
            Assert.Equal(fires, firings.Any(firing => firing.Ability.Source == source));
            check();
        }

        static void Ready(Permanent permanent)
        {
            if (permanent.IsTapped) permanent.Untap();
        }

        Func<Action, Task> Attacks(Permanent combatant) => async respond =>
        {
            Ready(combatant);
            Ready(yours);
            var defender = combatant.Controller == you ? foe : you;
            // "target attacking creature" needs a second attacker to stay behind.
            await Declare(game, combatant.Controller!, sourceLeaves && combatant == source
                ? [(source, defender), (yours, defender)] : [(combatant, defender)]);
            respond();
            await game.ResolveAsync();
        };

        Func<Action, Task> Blocks() => async respond =>
        {
            Ready(attacker);
            Ready(theirs);
            await Declare(game, foe, (theirs, you));
            var request = new BlockRequest(you, [theirs], [attacker]);
            var plan = new BlockPlan([new BlockerDeclaration(attacker, theirs)]);
            Assert.Null(request.Check(plan));
            using (game.Game.EnterScope())
                BlockDeclaring.Commit([new BlockProposal(request) { Declared = plan, Checked = true }], game.Game.Combat!,
                    game.Services.EventBus);
            await DefendingPlayerDamageInAGameTests.Announce(game, foe);
            respond();
            await game.ResolveAsync();
        };

        Func<Action, Task> Upkeep(Player active) => async respond =>
        {
            game.SetTurn(active);
            game.Script(active).QueuePriorityAt(StepStateType.Upkeep, _ =>
            {
                respond();
                return PriorityAction.Pass;
            });
            await game.BeginStepAsync(StepStateType.Upkeep);
        };

        Func<Action, Task> Enters(Action enter) => async respond =>
        {
            enter();
            respond();
            await game.ResolveAsync();
        };

        Func<Action, Task>[] Combats() => printed.When is TriggerDef.AttacksOrBlocksSelf
            ? [Attacks(attacker), Blocks()] : [Attacks(attacker)];

        Permanent Kind(Player owner, CardSubtype type) => new WatchedCreatureFixtures.Creature(Type: type).Place(game, owner);

        void Crown(Player king)
        {
            if (ReferenceEquals(game.Game.Monarch, king)) return;
            using (game.Game.EnterScope()) Assert.True(game.Game.BecomeMonarch(king));
        }

        Permanent Enchant()
        {
            var aura = (Permanent)game.Place(foe, "Curse of Chains");
            aura.AttachAura(source);
            return aura;
        }

        var walker = condition is ConditionDef.YouControl
        {
            Filter: ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Planeswalker }, ObjectFilter.HasCardSubtype named),
        } ? named.Subtype : (CardSubtype?)null;
        Permanent Walker(Player owner, CardSubtype type) => game.Place(owner, (Permanent)DefinitionBuild.Build(
            CardDefinition.Planeswalker($"Fixture {type}", "", 4).WithSubtype(type).Build(), owner));
        Permanent Wanted(Player owner)
        {
            var filter = ((ConditionDef.YouControl)condition!).Filter;
            return walker is { } type ? Walker(owner, type)
                : new WatchedCreatureFixtures.Creature(Power: PowerFloor(filter) ?? 3,
                    Type: SubtypeOf(filter) ?? CardSubtype.Dinosaur).Place(game, owner);
        }

        // The damage is dealt first, so that a source leaving in response leaves with the ability already waiting.
        Func<Action, Task> Damaged() => async respond =>
        {
            using (game.Game.EnterScope()) DamageFunnel.Deal(source, 2, theirs);
            respond();
            await game.ResolveAsync();
        };

        // The board on which the words are met, and the event that then fires the ability.
        async Task<Func<Action, Task>> Met()
        {
            switch (condition)
            {
                case ConditionDef.PreviousTurn earlier:
                    await CompletePriorTurn(game, you, foe, earlier, turn: 2, met: true);
                    return Upkeep(foe);
                case ConditionDef.HasAttached:
                    Enchant();
                    return Upkeep(foe);
                case ConditionDef.YouAreTheMonarch:
                    Crown(you);
                    return Upkeep(you);
                case ConditionDef.CreaturesYouControlTotalPower number:
                    var present = you.Zones.Battlefield.CardsView.OfType<Permanent>()
                        .Where(card => card.IsEffectivelyCreature()).Sum(card => card.GetEffectivePower());
                    new WatchedCreatureFixtures.Creature(Power: number.AtLeast - present).Place(game, you);
                    return Attacks(attacker);
                case ConditionDef.YouControl:
                    Wanted(you);
                    return Attacks(attacker);
            }
            return printed.When switch
            {
                TriggerDef.AttacksOrBlocksSelf or TriggerDef.PlayerAttacks => Attacks(attacker),
                TriggerDef.BlockChange => Attacks(host!),
                TriggerDef.ObjectEnters entry => Enters(() => game.Enter(you, entry.IsLandfall ? "Forest" : "Grizzly Bears")),
                TriggerDef.DamageReceivedSelf => Damaged(),
                TriggerDef.YourStep => Upkeep(you),
                _ => Upkeep(foe),
            };
        }

        if (sourceLeaves)
        {
            // CR 113.7a, 608.2h: the ability resolves without its source, which is still asked about as it last was.
            var happens = await Met();
            await Occurs(happens, response: () => game.Leave(source, ZoneType.Exile));
        }
        else if (condition is ConditionDef.PreviousTurn history)
        {
            await CompletePriorTurn(game, you, foe, history, turn: 2, met: false);
            await Occurs(Upkeep(foe), fires: false);
            await CompletePriorTurn(game, you, foe, history, turn: 3, met: true);
            await Occurs(Upkeep(foe));
        }
        else if (condition is ConditionDef.HasAttached)
        {
            // Another attachment on the source, and an Aura on another creature of yours.
            var equipment = CardDefinition.Artifact("Fixture Equipment", "").WithSubtype(CardSubtype.Equipment);
            game.Place(you, (Permanent)DefinitionBuild.Build(equipment.Build(), you)).AttachTo(source);
            new WatchedCreatureFixtures.Creature(Attachment: Attachment.Enchanted).Place(game, you);
            await Occurs(Upkeep(foe), fires: false);
            var gone = Enchant();
            await Occurs(Upkeep(foe), applies: false, response: () => game.Leave(gone, ZoneType.Exile));
            Enchant();
            await Occurs(Upkeep(foe));
        }
        else if (condition is ConditionDef.YouAreTheMonarch)
        {
            Crown(foe);
            await Occurs(Upkeep(you), fires: false);
            Crown(you);
            await Occurs(Upkeep(foe), fires: false);
            await Occurs(Upkeep(you), applies: false, response: () => Crown(foe));
            Crown(you);
            await Occurs(Upkeep(you));
        }
        else if (condition is ConditionDef.SourceTapState)
        {
            host!.Tap();
            await Occurs(Upkeep(foe), fires: false);
            host.Untap();
            await Occurs(Upkeep(foe));
        }
        else if (condition is ConditionDef.YouControlNone lacks)
        {
            var type = SubtypeOf(lacks.Filter)!.Value;
            var mine = Kind(you, type);
            await Occurs(Upkeep(foe), fires: false);
            game.Leave(mine, ZoneType.Exile);
            Kind(foe, type);
            Permanent? answer = null;
            await Occurs(Upkeep(foe), applies: false, response: () => answer = Kind(you, type));
            Assert.NotNull(answer);
            game.Leave(answer, ZoneType.Exile);
            await Occurs(Upkeep(foe));
        }
        else if (onResolution is not null)
        {
            var type = SubtypeOf(onResolution)!.Value;
            var events = Combats();
            if (printed.When is TriggerDef.YourStep)
            {
                await Occurs(Upkeep(foe), fires: false);
                events = [Upkeep(you)];
            }
            Kind(foe, type);
            foreach (var happens in events)
            {
                var mine = Kind(you, type);
                await Occurs(happens, applies: false);
                await Occurs(happens, response: () => game.Leave(mine, ZoneType.Exile));
                await Occurs(happens);
                Permanent? answer = null;
                await Occurs(happens, applies: false, response: () => answer = Kind(you, type));
                Assert.NotNull(answer);
                game.Leave(answer, ZoneType.Exile);
            }
        }
        else if (condition is ConditionDef.CreaturesYouControlTotalPower total)
        {
            var standing = you.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(card => card.IsEffectivelyCreature()).Sum(card => card.GetEffectivePower());
            var short1 = total.AtLeast - 1 - standing;
            Assert.True(short1 >= 0, "the board starts below the printed number");
            new WatchedCreatureFixtures.Creature(Power: short1).Place(game, you);
            await Occurs(Attacks(attacker), fires: false);
            var last = new WatchedCreatureFixtures.Creature(Power: 1).Place(game, you);
            // CR 603.2: asked once. The creature that made up the number may leave afterwards.
            await Occurs(Attacks(attacker), response: () => game.Leave(last, ZoneType.Exile));
        }
        else if (condition is ConditionDef.YouControl { Filter: var filter })
        {
            // An opponent's does not count, nor one that misses the words by one.
            Wanted(foe);
            if (walker is not null) Walker(you, CardSubtype.Jace);
            if (PowerFloor(filter) is { } floor) new WatchedCreatureFixtures.Creature(Power: floor - 1).Place(game, you);
            foreach (var happens in Combats()) await Occurs(happens, fires: false);
            foreach (var happens in Combats())
            {
                var leaving = Wanted(you);
                // CR 508.3a, 603.4: "while" is asked once, an "if" behind the event again as the ability resolves.
                await Occurs(happens, applies: atDeclaration is not null, response: () => game.Leave(leaving, ZoneType.Exile));
                var staying = Wanted(you);
                await Occurs(happens);
                game.Leave(staying, ZoneType.Exile);
            }
        }
        else switch (printed.When)
        {
            case TriggerDef.AttacksOrBlocksSelf or TriggerDef.PlayerAttacks:
                await Occurs(Attacks(attacker));
                break;
            case TriggerDef.BlockChange:
                await Occurs(Attacks(host!));
                break;
            case TriggerDef.ObjectEnters entry:
                var name = entry.IsLandfall ? "Forest" : "Grizzly Bears";
                // CR 603.6a: the source's own entry is not "another".
                if (!source.IsToken)
                    await Occurs(Enters(() =>
                    {
                        game.Leave(source, ZoneType.Exile);
                        game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, you);
                    }), fires: false);
                await Occurs(Enters(() => game.Enter(foe, name)), fires: false);
                await Occurs(Enters(() => game.Enter(you, name)));
                break;
            case TriggerDef.DamageReceivedSelf:
                await Occurs(Damaged());
                break;
            case TriggerDef.YourStep:
                await Occurs(Upkeep(foe), fires: false);
                await Occurs(Upkeep(you));
                break;
            default:
                await Occurs(Upkeep(foe));
                break;
        }
    }

    private static CardSubtype? SubtypeOf(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardSubtype subtype => subtype.Subtype,
        ObjectFilter.And(var left, var right) => SubtypeOf(left) ?? SubtypeOf(right),
        _ => null,
    };

    // What an instruction of these lines could have changed.
    private static Action Unchanged(TestGame game, Player you, Permanent source, Permanent? host)
    {
        string State() => string.Join(';',
            string.Join(',', game.Players.Select(player => player.LifeTotal)),
            you.Zones.Hand.Count,
            game.Players.Sum(player => player.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken)),
            source.Zone,
            source.IsPresentOnBattlefield && source.IsEffectivelyCreature()
                ? $"{source.GetEffectivePower()}/{source.GetEffectiveToughness()}" : "",
            source.Counters.Count(CounterType.PlusOnePlusOne),
            host?.Counters.Count(CounterType.PlusOnePlusOne),
            you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card =>
                game.Services.Effects.HasRestriction(card, CombatRestriction.CannotBeBlocked)));
        var before = State();
        return () => Assert.Equal(before, State());
    }

    private static async Task CompletePriorTurn(TestGame game, Player you, Player foe, ConditionDef.PreviousTurn history,
        int turn, bool met)
    {
        if (history.Fact == ConditionDef.PreviousTurnFact.OnePlayerCastSpells)
        {
            void Casts(Player caster, int spells)
            {
                foreach (var _ in Enumerable.Range(0, spells))
                {
                    var spell = game.Place(caster, "Opt", ZoneType.Hand);
                    game.Script(caster).QueuePriorityAt(StepStateType.End, _ =>
                    {
                        game.AddMana(caster, "{U}");
                        return new PriorityAction.CastSpell(spell, []);
                    });
                }
            }
            // Met: one player casts them all. Not met: two players cast one fewer each.
            Casts(foe, met ? history.Minimum : history.Minimum - 1);
            if (!met) Casts(you, history.Minimum - 1);
        }
        else
            game.Script(foe).QueuePriorityAt(StepStateType.End, _ =>
            {
                if (history.Fact == ConditionDef.PreviousTurnFact.AnotherCreatureEntered)
                    game.Enter(met ? you : foe, "Grizzly Bears");
                else ((history.Fact == ConditionDef.PreviousTurnFact.ControllerLostLife) == met ? you : foe).LoseLife(1);
                return PriorityAction.Pass;
            });
        await game.RunTurnAsync(foe, turn);
    }

    private static Action Observe(TestGame game, Player you, Permanent source, Permanent? host, object target, EffectDef effect,
        bool gone)
    {
        // CR 101.2, CR 614.1a: a Doubling Season under the controller doubles the counters and the tokens.
        var multiplier = 1 << you.Zones.Battlefield.CardsView.Count(card => card.Name == "Doubling Season");
        // CR 608.2b: what the instruction does to a source that has left is nothing.
        Action nothing = () => Assert.Equal(ZoneType.Exile, source.Zone);
        Permanent Recipient(Affected who) => who switch
        {
            Affected.AttachedHost => host!,
            Affected.Target => (Permanent)target,
            _ => source,
        };

        switch (effect)
        {
            case EffectDef.Sequence { Steps: var steps }:
                var checks = steps.Select(step => Observe(game, you, source, host, target, step, gone)).ToArray();
                return () => Assert.All(checks, check => check());
            case EffectDef.Conditional conditional:
                return Observe(game, you, source, host, target, conditional.Then, gone);
            case EffectDef.PutCounters counters:
                var put = Recipient(counters.Who);
                if (gone && put == source) return nothing;
                var previous = put.Counters.Count(counters.Counter);
                return () => Assert.Equal(previous + counters.Count * multiplier, put.Counters.Count(counters.Counter));
            case EffectDef.ModifyPt { Power: QuantityDef.Fixed powerChange, Toughness: QuantityDef.Fixed toughnessChange } pump:
                var body = Recipient(pump.Who);
                if (gone && body == source) return nothing;
                var (power, toughness) = (body.GetEffectivePower(), body.GetEffectiveToughness());
                return () => Assert.Equal((power + powerChange.Value, toughness + toughnessChange.Value),
                    (body.GetEffectivePower(), body.GetEffectiveToughness()));
            case EffectDef.GrantKeywords grant:
                if (gone && Recipient(grant.Who) == source) return nothing;
                return () => Assert.All(grant.Keywords, keyword => Assert.True(Recipient(grant.Who).HasEffectiveKeyword(keyword.Name)));
            case EffectDef.DoubleSourcePower:
                if (gone) return nothing;
                var doubled = source.GetEffectivePower() * 2;
                return () => Assert.Equal(doubled, source.GetEffectivePower());
            case EffectDef.SacrificeSource:
                return gone ? nothing : () => Assert.Equal(ZoneType.Graveyard, source.Zone);
            case EffectDef.RestrictCombat restriction:
                var restricted = restriction.Who is Affected.Each
                    ? you.Zones.Battlefield.CardsView.OfType<Permanent>()
                        .Where(p => p.IsEffectivelyCreature() && !(gone && p == source)).ToArray()
                    : [Recipient(restriction.Who)];
                return () => Assert.All(restricted, item => Assert.All(restriction.Restrictions,
                    kind => Assert.True(game.Services.Effects.HasRestriction(item, kind))));
            case EffectDef.Untap { Who: Affected.Each }:
                var permanents = game.Players.SelectMany(p => p.Zones.Battlefield.CardsView.OfType<Permanent>())
                    .Where(item => !(gone && item == source)).ToArray();
                foreach (var item in permanents.Where(item => !item.IsTapped)) item.Tap();
                return () => Assert.All(permanents, item => Assert.Equal(
                    !item.IsEffectivelyCreature() && !item.HasType(CardType.Land), item.IsTapped));
            case EffectDef.Untap untap:
                var untapped = Recipient(untap.Who);
                return gone && untapped == source ? nothing : () => Assert.False(untapped.IsTapped);
            case EffectDef.Tap tap:
                var tapped = Recipient(tap.Who);
                return gone && tapped == source ? nothing : () => Assert.True(tapped.IsTapped);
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
                var printedToken = new TriggeredCreatureToken(tokens.Power, tokens.Toughness, tokens.Colors.FirstOrDefault(),
                    tokens.Subtypes[0], tokens.Keywords.Contains("Flying"), number.Value)
                {
                    Colors = [.. tokens.Colors],
                    Subtypes = [.. tokens.Subtypes],
                    Keywords = [.. tokens.Keywords],
                };
                return () => printedToken.Compare(you,
                    you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(p => p.IsToken && !seen.Contains(p)),
                    number.Value * multiplier);
            default:
                throw new ArgumentOutOfRangeException(nameof(effect), effect, "Missing watched instruction observation.");
        }
    }
}
