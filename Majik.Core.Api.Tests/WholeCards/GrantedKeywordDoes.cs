using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Primitives;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Rules;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>
/// A keyword a group line gives does what it does on a permanent that holds it (CR 702), in a real combat (CR 508–510) or
/// targeting check. The permanent is one of the line's own world (<see cref="StaticBonusGroupWorld"/>): nothing names a
/// card or a creature type. A keyword with no check here fails.
/// </summary>
internal static class GrantedKeywordDoes
{
    internal static async Task Check(string card, IReadOnlyList<FoundLine> lines, string keyword)
    {
        using var game = Table.New(Variant.Plain, deck: ScenarioKit.Library);
        var table = Table.Of(game);
        var world = new StaticBonusGroupWorld(game, table.You, table.Foe, [.. lines.SelectMany(line =>
        {
            var parts = StaticBonusFamily.Parse(line.Parameters)!;
            var group = parts.Group ?? (ZoneSelector)((AbilityDef.Static)StaticBonusLinesInAGameTests.Family
                .Define(line.Reading)!.Value[0]).Effect.Affects;
            return StaticBonusGroupWorld.Lines(parts, line.Parameters, group);
        })]);
        var holder = world.Holder(keyword);
        holder.Should().NotBeNull($"{card} gives {keyword} to some permanent");
        var row = EmbeddedCardRepository.Shared.GetByName(card)!;
        if (CreatureAuraEnchantGame.HasOrdinaryDefinition(row))
            AttachedCombatRestrictionInAGameTests.PlaceAura(game, table, card, holder!, textRoute: false);
        else
        {
            var filters = lines.Select(line => StaticBonusFamily.Parse(line.Parameters)!.Group?.Filter).OfType<ObjectFilter>();
            if (StaticBonusGroupWorld.Choices(filters).Count > 0) StaticBonusGroupWorld.Choose(game, table.You);
            var source = StaticBonusGroupWorld.Choices(filters).Count > 0
                ? (Permanent)game.Enter(table.You, card) : table.Arrive(card);
            foreach (var guard in world.Conditions)
                if (!StaticGroupConditionGame.Holds(game, source, guard)) await StaticGroupConditionGame.Satisfy(game, source, guard);
        }
        holder!.ClearSummoningSickness();
        await Does(game, holder, keyword, card, world.ReadsEntryHistory);
    }

    internal static async Task Does(TestGame game, Permanent holder, string keyword, string card, bool currentTurn)
    {
        var controller = holder.Controller!;
        var other = controller == game.Alice ? game.Bob : game.Alice;
        var why = $"{card}: {keyword} on {holder.Name}";
        Creature Blocker(string name) => (Creature)game.Place(other, name);
        Creature TallBlocker() => (Creature)game.Place(other, (Card)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Wall", "", 0, 40).Build(), other));
        // Another line of the card may ask its controller for a target as the combat starts: the permanent used.
        game.Script(controller).QueueTargets([holder]);
        switch (keyword)
        {
            case "defender":
                game.SetTurn(controller);
                ConditionalCombatRestrictionInAGameTests.CanAttack(game, (Creature)holder).Should().BeFalse($"{why} (CR 702.3b)");
                break;
            case "shadow":
                ColorEvasionProof.CheckOffer(game, other, holder, Blocker("Grizzly Bears")).Should().BeFalse($"{why} (CR 702.28b)");
                break;
            case "haste":
                game.SetTurn(controller);
                holder.HasSummoningSickness = true;
                ConditionalCombatRestrictionInAGameTests.CanAttack(game, (Creature)holder).Should().BeTrue($"{why} (CR 702.10b)");
                break;
            case "flying":
            case "menace":
            case "fear":
                // Nothing but the keyword asked about stops this blocker: an artifact is let past fear, a flyer past flying.
                var lone = Blocker(keyword switch { "fear" => "Hill Giant", "flying" => "Memnite", _ => "Ornithopter" });
                // CR 509.1b: the grant can begin when this creature attacks. Check the hypothetical
                // block while it is attacking and play the legal declaration with no blocks.
                string? refusal = null;
                game.Script(controller).QueuePriorityAt(Majik.Core.StateMachine.StepStateType.DeclareBlockers, _ =>
                {
                    var request = new BlockRequest(other, [holder], [lone], game.Services.Effects);
                    refusal = request.Check(new BlockPlan([new(lone, holder)]));
                    return PriorityAction.Pass;
                });
                var evaded = await Attack(game, holder);
                evaded.Attacked(holder).Should().BeTrue(why);
                refusal.Should().Contain(keyword == "menace" ? "except by 2 or more creatures" : $"attacker has {keyword}", why);
                evaded.DealtBy(holder, other).Should().BePositive(why);
                break;
            case "intimidate":
                // A creature that is no artifact and shares no colour with it (CR 702.13b).
                var colourless = Blocker(holder.GetEffectiveColors().Contains(ManaColor.Green) ? "Hill Giant" : "Grizzly Bears");
                var feared = await KeywordLines.Fight(game, controller, [holder], (colourless, holder));
                feared.Attacked(holder).Should().BeTrue(why);
                feared.Blocked(colourless, holder).Should().BeFalse($"{why} (CR 702.13b)");
                break;
            case "horsemanship":
                ColorEvasionProof.CheckOffer(game, other, holder, Blocker("Grizzly Bears"))
                    .Should().BeFalse($"{why} (CR 702.31b)");
                await ColorEvasionProof.Fight(game, controller, other, holder, Blocker("Wei Scout"), mayBlock: true);
                break;
            case "skulk":
                var power = holder.GetEffectivePower();
                var larger = SkulkBlocker(power + 1);
                ColorEvasionProof.CheckOffer(game, other, holder, larger).Should().BeFalse($"{why} (CR 702.118b)");
                await ColorEvasionProof.Fight(game, controller, other, holder, SkulkBlocker(power), mayBlock: true);
                break;
            case "vigilance":
                (await Attack(game, holder)).Attacked(holder).Should().BeTrue(why);
                holder.IsTapped.Should().BeFalse($"{why} (CR 702.20b)");
                break;
            case "indestructible":
                // CR 702.12b — "destroy" leaves it on the battlefield.
                // The player whose turn it is casts it: the grant can hang on the turn or on the creature staying tapped.
                var caster = game.Services.Effects.ActivePlayer ?? controller;
                var spell = game.Place(caster, "Day of Judgment", ZoneType.Hand);
                game.SetTurn(caster);
                game.AddMana(caster, "2WW");
                // Another commander the spell destroys stays in its owner's graveyard (CR 903.9a).
                foreach (var player in game.Players) game.Script(player).OtherOptionalAnswer ??= () => false;
                (await game.CastAsync(caster, spell)).Should().BeTrue(why);
                await game.ResolveAsync();
                spell.Zone.Should().Be(ZoneType.Graveyard, why);
                holder.Zone.Should().Be(ZoneType.Battlefield, $"{why} (CR 702.12b)");
                break;
            case "trample":
                // The line may give it flying too: the blocker can block that (CR 702.9b).
                var chump = Blocker(Majik.Core.Combat.CombatAbilities.HasKeyword(holder, "flying") ? "Suntail Hawk" : "Memnite");
                var trampled = await KeywordLines.Fight(game, controller, [holder], (chump, holder));
                trampled.Blocked(chump, holder).Should().BeTrue(why);
                trampled.DealtBy(holder, other).Should().BePositive($"{why} (CR 702.19b)");
                break;
            case "first strike":
                var struck = Blocker(CombatAbilities.HasKeyword(holder, "flying") ? "Suntail Hawk" : "Memnite");
                var fought = await KeywordLines.Fight(game, controller, [holder], (struck, holder));
                fought.Blocked(struck, holder).Should().BeTrue(why);
                struck.Zone.Should().Be(ZoneType.Graveyard, why);
                fought.DealtBy(struck, holder).Should().Be(0, $"{why} (CR 702.7b)");
                break;
            case "double strike":
                var twice = await Attack(game, holder);
                twice.Damage.Count(d => ReferenceEquals(d.Source, holder)).Should().Be(2, $"{why} (CR 702.4b)");
                break;
            case "deathtouch":
                // A blocker that no combat damage of these creatures would kill by its amount (CR 702.2b, 704.5h).
                var wall = TallBlocker();
                if (holder.IsTapped || CombatAbilities.HasMenace(holder))
                {
                    // Fight uses the same deathtouch rule without declaring an attacker or a lone blocker (CR 701.14a).
                    using (game.Game.EnterScope())
                        await Fx.FightTogetherAsync([new(new(holder), new(wall))],
                            ResolutionContext.For(controller, null, game.Context(controller), null));
                    await game.ResolveAsync();
                }
                else
                {
                    var touched = await KeywordLines.Fight(game, controller, [holder], (wall, holder));
                    touched.Blocked(wall, holder).Should().BeTrue(why);
                    touched.DealtBy(holder, wall).Should().BeInRange(1, 39, why);
                }
                wall.Zone.Should().Be(ZoneType.Graveyard, $"{why} (CR 702.2b, 704.5h)");
                break;
            case "wither":
                var shrunk = TallBlocker();
                var withered = await KeywordLines.Fight(game, controller, [holder], (shrunk, holder));
                withered.Blocked(shrunk, holder).Should().BeTrue(why);
                var damage = withered.DealtBy(holder, shrunk);
                damage.Should().BePositive(why);
                shrunk.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(damage, $"{why} (CR 702.80a, 120.3d)");
                shrunk.MarkedDamage.Should().Be(0, why);
                break;
            case "lifelink":
                var life = controller.LifeTotal;
                var linked = await Attack(game, holder);
                controller.LifeTotal.Should().Be(life + linked.DealtBy(holder, other), $"{why} (CR 702.15b)");
                break;
            case "prowess":
                var initial = holder.GetEffectivePower();
                var casting = game.Place(controller, "Opt", ZoneType.Hand);
                game.SetTurn(controller);
                game.AddMana(controller, "U");
                Assert.True(await game.CastAsync(controller, casting), why);
                await game.ResolveAsync();
                holder.GetEffectivePower().Should().BeGreaterThan(initial, why);
                break;
            case "flanking":
                var flanked = SkulkBlocker(3);
                var flanking = Flanking.InstancesOn(holder);
                var fight = await KeywordLines.Fight(game, controller, [holder], (flanked, holder));
                fight.Blocked(flanked, holder).Should().BeTrue(why);
                // The damage is assigned with the reduced power.
                flanking.Should().BePositive(why);
                fight.DealtBy(flanked, holder).Should().Be(Math.Max(0, 3 - flanking), why);
                break;
            case "melee":
                var withoutMelee = holder.GetEffectivePower();
                var melee = await Attack(game, holder);
                melee.DealtBy(holder, other).Should().Be(withoutMelee + 1, $"{why} (CR 702.121a)");
                break;
            case "myriad":
                // At two seats there are no additional opponents. At four, accept one copy and decline the rest (CR 702.116a).
                var others = game.Players.Where(player => player != controller && player != other).ToArray();
                var opponentsLife = others.Select(player => player.LifeTotal).ToArray();
                if (others.Length > 0)
                {
                    game.Script(controller).QueueYesNo(true);
                    foreach (var opponent in others.Skip(1)) game.Script(controller).QueueYesNo(false);
                }
                var tokens = controller.Zones.Battlefield.CardsView.OfType<Permanent>().Count(permanent => permanent.IsToken);
                var wentOnStack = false;
                game.Script(controller).QueuePriorityAt(Core.StateMachine.StepStateType.DeclareAttackers, _ =>
                {
                    wentOnStack = game.Services.Stack.GetAll().OfType<TriggeredAbility>().Any(trigger => trigger.KeywordName == "Myriad");
                    return PriorityAction.Pass;
                });
                await Attack(game, holder);
                wentOnStack.Should().BeTrue(why);
                if (others.Length > 0)
                {
                    others.Where((player, index) => player.LifeTotal < opponentsLife[index]).Should().ContainSingle(why);
                    controller.Zones.Battlefield.CardsView.OfType<Permanent>().Count(permanent => permanent.IsToken)
                        .Should().Be(tokens, "myriad exiles its copies at end of combat");
                }
                break;
            case "exalted":
                // The permanent with exalted need not attack: any creature of its controller that attacks alone grows.
                var lonely = holder.IsEffectivelyCreature() ? holder : game.Place(controller, "Grizzly Bears") as Permanent;
                lonely!.ClearSummoningSickness();
                var printedPower = lonely.GetEffectivePower();
                var alone = await Attack(game, lonely);
                alone.DealtBy(lonely, other).Should().BeGreaterThan(printedPower, $"{why} (CR 702.83a)");
                break;
            case "reach":
                var flyer = Blocker("Storm Crow");
                flyer.ClearSummoningSickness();
                var blocked = await KeywordLines.Fight(game, other, controller, [flyer], (holder, flyer));
                blocked.Blocked(holder, flyer).Should().BeTrue($"{why} (CR 702.17b)");
                break;
            case "hexproof":
            case "shroud":
                var theirs = game.Place(other, "Lightning Bolt", ZoneType.Hand);
                var own = game.Place(controller, "Lightning Bolt", ZoneType.Hand);
                Targetability.CanTarget(holder, other, theirs).Should().BeFalse($"{why} (CR 702.11b, 702.18a)");
                Targetability.CanTarget(holder, controller, own).Should().Be(keyword == "hexproof", $"{why} (CR 702.18a)");
                break;
            case var _ when StaticBonusProof.WardOf(keyword) is { }:
                var vindicate = game.Place(other, "Vindicate", ZoneType.Hand);
                game.SetTurn(other);
                game.AddMana(other, "1WB");
                game.Script(other).OtherOptionalAnswer = () => false;
                var countered = game.Record<SpellCounteredEvent>();
                Assert.True(await game.CastAsync(other, vindicate, holder), why);
                await game.ResolveAsync();
                countered.Should().ContainSingle(evt => evt.CounteredSpell.Card == vindicate, why);
                break;
            case var _ when StaticBonusFamily.ProtectionItems(keyword) is { IsEmpty: false }:
                foreach (var protection in StaticBonusProof.ProtectionGiven([keyword]))
                {
                    var example = protection switch
                    {
                        ProtectionQuality.OfColor(var color) => color switch
                        {
                            ManaColor.White => "Siege Mastodon",
                            ManaColor.Blue => "Wind Drake",
                            ManaColor.Black => "Walking Corpse",
                            ManaColor.Red => "Hill Giant",
                            ManaColor.Green => "Grizzly Bears",
                            _ => throw new NotSupportedException(color.ToString()),
                        },
                        ProtectionQuality.OfSubtype(CardSubtype.Dog) => "Isamaru, Hound of Konda",
                        ProtectionQuality.OfSubtype(CardSubtype.Gorgon) => "Keepsake Gorgon",
                        ProtectionQuality.OfCardType(CardType.Artifact) => "Memnite",
                        ProtectionQuality.OfCardType(CardType.Creature) => "Grizzly Bears",
                        _ => throw new NotSupportedException(protection.ToString()),
                    };
                    var bearingQuality = Blocker(example);
                    Protection.IsProtectedFrom(holder, bearingQuality).Should().BeTrue(why);
                    BlockLegality.CanBlock(bearingQuality, holder, out _).Should().BeFalse(why);
                }
                break;
            default:
                // CR 702.14c: unblockable while the defender controls a land of the type.
                if (!keyword.EndsWith("walk", StringComparison.Ordinal))
                    throw new NotSupportedException($"{card}: no game is made for a granted {keyword}");
                var ground = Blocker("Ornithopter");
                ColorEvasionProof.CheckOffer(game, other, holder, ground).Should().BeTrue($"{why}, and the defender has no such land");
                game.Place(other, SliceInfo.Sentence(keyword[..^"walk".Length]));
                await ColorEvasionProof.Fight(game, controller, other, holder, ground, mayBlock: false);
                break;
        }

        Task<KeywordLines.Fought> Attack(TestGame g, Permanent attacker) => currentTurn
            ? KeywordLines.FightInCurrentTurn(g, controller, [attacker]) : KeywordLines.Fight(g, controller, [attacker]);

        Permanent SkulkBlocker(int power) =>
            game.Place(other, (Permanent)DefinitionBuild.Build(
                CardDefinition.Creature("Fixture blocker", "{0}", power, 5), other));
    }
}
