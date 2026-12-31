using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Play a printed attachment line through changes to the objects and players it names (CR 611.3a, 613.6).</summary>
internal static class StaticBearerGame
{
    private static readonly EnchantCreatureFamily Enchant = new();
    private static readonly StaticBonusFamily Bonus = new();
    private static readonly AttachedLayerTransformationFamily Transformation = new();

    internal static bool EnchantsNoncreature(CardEntity card) =>
        NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
        && PrintedLines.Of(card).Any(line => Enchant.Read(card, line) is { Parameters: "permanent" or "artifact or creature" }
            && PrintedLines.Of(card).Any(printed => Transformation.Read(card, printed) is not null
                || Bonus.Read(card, printed) is { } reading
                    && StaticBonusFamily.Parse(reading.Parameters)?.AttachmentPrinted is not null));

    internal static async Task CastOnNoncreature(CardEntity row)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var artifact = (Permanent)game.Place(game.Bob, "Mind Stone");
        var creature = game.Place(game.Alice, new Creature("Bearer", "{1}", 3, 5));
        var land = game.Place(game.Bob, "Forest");
        var aura = (Permanent)game.Place(game.Alice, row.Name, ZoneType.Hand);
        KeywordLines.Give(game, game.Alice, KeywordLines.Mana(row.ManaCost));
        var offered = await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Alice, aura, artifact));
        offered.Should().BeEquivalentTo(PrintedLines.Of(row).Any(line => line.Text == "Enchant permanent")
            ? new object[] { artifact, creature, land } : [artifact, creature]);
        await game.ResolveAsync();
        aura.AttachedTo.Should().BeSameAs(artifact);

        game.Leave(artifact, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        aura.Zone.Should().Be(ZoneType.Graveyard);
    }

    internal static async Task PlayCard(string name, Variant variant, IReadOnlyList<StaticBonusFamily.Parts> lines)
    {
        using var game = Table.New(variant, deck: ScenarioKit.Library);
        var table = Table.Of(game);
        using var scope = game.Game.EnterScope();
        var equipment = lines[0].Equipment;
        var bearer = game.Place(equipment ? table.You : table.Foe, new Creature("Bearer", "{1}", 3, 5));
        Permanent source;
        if (equipment)
        {
            source = table.Arrive(name);
            await game.ResolveAsync();
            game.SetTurn(table.You);
            await EquippedCreatureGetsLinesInAGameTests.Attach(game, table, source, bearer);
        }
        else
        {
            source = (Permanent)game.Place(table.Owner, name, ZoneType.Hand);
            game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, table.Owner, auraEntry: AuraEntry.AttachedTo(bearer));
            if (variant == Variant.ControlChange) source.ChangeController(table.You);
            if (variant == Variant.Copy)
            {
                var copy = TokenFactory.CreateCopies(source, table.You, 1, game.Services.Zones, auraEntry: AuraEntry.AttachedTo(bearer)).Single();
                ScenarioKit.Leave(game, source);
                source = copy;
            }
            await game.ResolveAsync();
        }

        source.AttachedTo.Should().BeSameAs(bearer);
        await Verify(game, source, bearer, lines, isolated: false);
        if (equipment)
        {
            game.SetTurn(table.You);
            var next = game.Place(table.You, new Creature("Next Bearer", "{1}", 3, 5));
            await EquippedCreatureGetsLinesInAGameTests.Attach(game, table, source, next);
            source.AttachedTo.Should().BeSameAs(next);
            await Verify(game, source, next, lines, isolated: false);
        }
        ScenarioKit.Leave(game, source);
        game.Services.Effects.RegisteredEffects.OfType<DefinedStaticEffect>().Should().NotContain(effect => effect.Anchor == source);
    }

    internal static async Task Verify(TestGame game, Permanent source, Permanent bearer, IReadOnlyList<StaticBonusFamily.Parts> lines,
        bool isolated)
    {
        using var scope = game.Game.EnterScope();
        var service = game.Services.Effects;
        var registered = service.RegisteredEffects.OfType<DefinedStaticEffect>().Where(e => e.Anchor == source).ToList();
        var arms = lines.SelectMany(Arms).ToArray();
        var tested = new List<DefinedStaticEffect>();
        foreach (var arm in arms)
        {
            var expected = StaticBonusFamily.AttachmentBonus(arm).Effect;
            var index = registered.FindIndex(effect => effect.Def.Equals(expected));
            index.Should().BeGreaterThanOrEqualTo(0, "the printed arm must be built on the attachment");
            var actual = registered[index];
            actual.Def.Duration.Should().Be(DurationDef.WhileAbilityExists);
            actual.Def.Parts.Should().Equal(expected.Parts, "the printed parts apply in their printed order");
            tested.Add(actual);
            registered.RemoveAt(index);
        }
        if (isolated)
        {
            var abilities = source.Abilities.Select(ability => ability is KeywordAbility keyword ? keyword.Keyword : ability.GetType().Name);
            string[] printed = lines[0].Equipment ? ["StaticAbility"] : ["Enchant creature", "StaticAbility"];
            abilities.Should().Equal(printed, "the source has only the printed static ability and any enchant ability");
            registered.Should().BeEmpty("an isolated line gives exactly the printed effects");
        }
        foreach (var line in lines.Where(line => !line.AttachmentFollowing.IsDefaultOrEmpty))
            tested.Where(effect => Arms(line).Any(arm => effect.Def.Equals(StaticBonusFamily.AttachmentBonus(arm).Effect)))
                .Select(effect => effect.RequiredAbility).Distinct().Should().ContainSingle("the arms belong to one printed ability");

        Check();
        foreach (var guard in arms.Select(a => a.AttachmentFilter).OfType<ObjectFilter>().Distinct())
        {
            // An otherwise arm uses the same predicate in reverse, so arranging the first arm exercises both.
            if (guard is ObjectFilter.Not { A: not ObjectFilter.IsTappedNow }) continue;
            var initially = Holds(guard);
            var undo = await Change(game, source, bearer, guard, !initially);
            Holds(guard).Should().Be(!initially, $"the game changes the facts for {guard}");
            Check();
            await undo();
            Holds(guard).Should().Be(initially);
            Check();
        }

        bool Holds(ObjectFilter? filter)
        {
            if (filter is null) return true;
            var view = LegacyBoard.CaptureForCombat(game.Game).Compute();
            var context = new EffectScope(view, source.Ref, source.Controller!.Ref);
            return view.Board.Find(bearer.Ref) is { } row && filter.Matches(context, row, view[bearer.Ref]);
        }

        void Check()
        {
            var active = arms.Where(arm => Holds(arm.AttachmentFilter)).ToArray();
            var stats = StaticBonusProof.Stats(bearer);
            var skills = StaticBonusProof.GrantFacts(bearer).ToArray();
            foreach (var effect in tested) service.Unregister(effect);
            var baseline = StaticBonusProof.Stats(bearer);
            var baselineSkills = StaticBonusProof.GrantFacts(bearer);
            (stats.Power - baseline.Power, stats.Toughness - baseline.Toughness).Should()
                .Be((active.Sum(arm => arm.Change?.Power ?? 0), active.Sum(arm => arm.Change?.Toughness ?? 0)));
            skills.Should().BeEquivalentTo(baselineSkills.Concat(StaticBonusProof.GrantFacts(active.SelectMany(arm => arm.Keywords
                .Concat(arm.Protections.IsDefaultOrEmpty ? [] : arm.Protections.Select(protection => "protection from " + protection.Text))))).Distinct());
            foreach (var effect in tested) service.Register(effect);
        }
    }

    private static IEnumerable<StaticBonusFamily.Parts> Arms(StaticBonusFamily.Parts line) =>
        line.AttachmentFollowing.IsDefaultOrEmpty ? [line] : [line, .. line.AttachmentFollowing];

    private static async Task<Func<Task>> Change(TestGame game, Permanent source, Permanent bearer, ObjectFilter filter, bool value)
    {
        if (filter is ObjectFilter.SourceMatches(ObjectFilter.AnyOnTheBattlefield(ObjectFilter.And(
                ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Equipment },
                ObjectFilter.And(ObjectFilter.HasName(var name), ObjectFilter.AttachedToMatching)))) && value)
        {
            var fixture = game.Place(source.Controller!, new Creature("Other Bearer", "{1}", 3, 5));
            var definition = Definitions.CardDefinition.Artifact(name, "{1}").WithSubtype(CardSubtype.Equipment).Build();
            var worn = game.Place(source.Controller!, (Permanent)Definitions.DefinitionBuild.Build(definition, source.Controller!));
            worn.AttachTo(fixture);
            return () => Done(() => { ScenarioKit.Leave(game, worn); ScenarioKit.Leave(game, fixture); });
        }
        if (filter is ObjectFilter.SourceMatches(var guard))
            return value ? await StaticGroupConditionGame.Satisfy(game, source, guard)
                : SourceOff(game, source, bearer, guard);
        if (filter is ObjectFilter.And(var a, var b))
        {
            var undoA = await Change(game, source, bearer, a, value);
            var undoB = await Change(game, source, bearer, b, value);
            return async () => { await undoB(); await undoA(); };
        }
        if (filter is ObjectFilter.Or(var first, _)) return await Change(game, source, bearer, first, value);
        if (filter is ObjectFilter.Not(var inverse)) return await Change(game, source, bearer, inverse, !value);

        switch (filter)
        {
            case ObjectFilter.HasColor color:
                return Register(game, ColorEffects.SetColors(bearer, Selector.Source, value ? [color.Color] : []));
            case ObjectFilter.HasCardSubtype subtype:
                return Register(game, value ? TypeEffects.AddSubtype(bearer, subtype.Subtype)
                    : TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(bearer));
            case ObjectFilter.HasCardSupertype supertype:
                return Register(game, value ? TypeEffects.AddSupertype(bearer, supertype.Supertype)
                    : TypeEffects.RemoveSupertype(bearer, supertype.Supertype));
            case ObjectFilter.HasCardType type:
                return Register(game, value ? TypeEffects.AddType(bearer, type.Type) : TypeEffects.NotACreature(bearer));
            case ObjectFilter.IsTappedNow:
                if (value) bearer.Tap();
                else bearer.Untap();
                return () => Done(() => { if (value) bearer.Untap(); else bearer.Tap(); });
            case ObjectFilter.IsAttackingNow:
                LiveAttack.Declare(bearer.Controller!, game.Players.First(p => p != bearer.Controller), bearer);
                return () => Done(() => LiveAttack.End(bearer.Controller!));
            case ObjectFilter.Blocking:
                var opponent = game.Players.First(p => p != bearer.Controller);
                var attacker = game.Place(opponent, new Creature("Attacker", "{1}", 1, 1));
                LiveAttack.Declare(opponent, bearer.Controller!, attacker);
                LiveAttack.Block(bearer, attacker);
                return () => Done(() => { LiveAttack.End(opponent); ScenarioKit.Leave(game, attacker); });
            case ObjectFilter.WithAttached:
                var aura = (Permanent)game.Place(source.Controller!, "Holy Strength", ZoneType.Hand);
                game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, source.Controller!,
                    auraEntry: AuraEntry.AttachedTo(bearer));
                return () => Done(() => ScenarioKit.Leave(game, aura));
            case ObjectFilter.ReadAsController controller:
                var needsOther = controller.Condition is not ObjectFilter.Not;
                if (value == needsOther)
                {
                    var other = game.Place(bearer.Controller!, new Creature("Other Creature", "{1}", 1, 1));
                    return () => Done(() => ScenarioKit.Leave(game, other));
                }
                var parked = bearer.Controller!.Zones.Battlefield.CardsView.OfType<Permanent>()
                    .Where(p => p != bearer && p.IsEffectivelyCreature()).ToArray();
                foreach (var other in parked) game.Leave(other, ZoneType.Exile);
                return () => Done(() =>
                {
                    foreach (var other in parked)
                        game.Services.Zones.MoveCard(other, ZoneType.Exile, ZoneType.Battlefield, bearer.Controller!);
                });
            default:
                throw new NotSupportedException($"No attached condition fixture for {filter}.");
        }
    }

    private static Func<Task> SourceOff(TestGame game, Permanent source, Permanent bearer, ObjectFilter guard)
    {
        if (guard is ObjectFilter.InYourTurn)
        {
            game.SetTurn(game.Players.First(p => p != source.Controller));
            return () => Done(() => game.SetTurn(source.Controller!));
        }
        if (guard is ObjectFilter.YouControlOne(var noun))
        {
            var undo = ConditionArrangement.Satisfy(game, source.Controller!, source, !ObjectFilter.YouControlA(noun));
            return () => Done(undo);
        }
        var restore = ConditionArrangement.Deny(game, source.Controller!, bearer, guard);
        return () => Done(restore);
    }

    private static Func<Task> Register(TestGame game, ContinuousEffect effect)
    {
        game.Services.Effects.Register(effect);
        return () => Done(() => game.Services.Effects.Unregister(effect));
    }

    private static Task Done(Action action)
    {
        action();
        return Task.CompletedTask;
    }
}
