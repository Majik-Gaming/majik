using System.Collections.Immutable;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="StaticBonusFamily"/>: the reading as the family's definition form
/// (<see cref="WholeLineFamily.Define"/>, what the generator writes), built by <see cref="DefinitionBuild"/> on an
/// Equipment or an Aura with no other text but its "Enchant creature" line, and attached to one of two of your 3/5s beside
/// an opponent's. The check compares the card the build made with exactly what the line prints: the creature has the
/// printed change and exactly the printed keywords, and the built card has one static ability and one static effect and
/// nothing else, so a reading that adds an ability the line does not print is as wrong as one that lacks it.
/// </summary>
public class StaticBonusProof : WholeLineProof<StaticBonusFamily>
{
    private const string Bearer = "bearer";
    private const string Attached = "attached";
    private const string Beside = "beside";
    private const string Theirs = "theirs";
    private const string SourceSubtype = "source subtype";
    private const string PrintedGroupAbilities = "printed group abilities";
    private const string World = "world";
    private const string Played = "played";
    private const string AttachmentFailure = "attachment result";
    private const string InitialAttachment = "initial attachment";
    private const string ControlReading = "control reading";
    private const string ControlFailure = "control failure";

    private static readonly CardEntity Equipment = new() { Name = "Fixture Blade", TypeLine = "Artifact — Equipment" };
    private static readonly CardEntity Aura = new() { Name = "Fixture Charm", TypeLine = "Enchantment — Aura" };
    private const string GroupSource = "Fixture Anthem";

    /// <summary>A 3/5 with no ability: every printed keyword and every point of the change is the line's.</summary>
    private const string Creature = StaticBonusLinesInAGameTests.Host;

    protected override CardEntity Host(LineReading node) => StaticBonusFamily.Parse(node.Parameters) switch
    {
        { Subject: StaticBonusFamily.TurnHexproof } => new CardEntity
        {
            Name = node.Self?.StartsWith("this ", StringComparison.Ordinal) == false ? node.Self : GroupSource,
            TypeLine = node.Self == "this Spacecraft" ? "Artifact — Spacecraft" : "Creature — Human",
            OracleText = Family.TryRender(node),
        },
        { IsGroup: true } parts => new CardEntity
        {
            Name = node.Self ?? GroupSource,
            TypeLine = parts.GroupCondition is null || StaticControlInAGameTests.IsSoleCreature(parts.GroupCondition)
                ? "Enchantment" : "Creature — Human",
            // CR 607.2d — a group of the chosen color or type is read only on a card that chooses one.
            OracleText = string.Concat(Choices(parts).Select(choice => $"As this enchantment enters, choose {choice.Words}.\n"))
                + Family.TryRender(node),
        },
        { Equipment: true } => Equipment,
        _ => Aura,
    };

    private static IReadOnlyList<(string Words, AbilityDef Setter)> Choices(StaticBonusFamily.Parts parts) =>
        parts.Group is { } group ? StaticBonusGroupWorld.Choices([group.Filter]) : [];

    public override string PartitionOf(LineReading node) => StaticBonusFamily.PartitionOf(node) ?? "";

    /// <summary>What the card is built with for the line: the family's definition. A test of the proof itself overrides it
    /// to build the card with an ability the line does not print, which the proof must reject.</summary>
    protected virtual IEnumerable<AbilityDef> Abilities(LineReading node) => Family.Define(node)!;

    public override void Arrange(LineReading node, Scene scene)
    {
        if (StaticBonusFamily.IsControlPair(node.Parameters)
            || StaticControlInAGameTests.IsSoleCreature(StaticBonusFamily.Parse(node.Parameters)?.GroupCondition))
        {
            scene.Facts[ControlReading] = node;
            return;
        }
        var game = scene.Game;
        if (StaticBonusFamily.Parse(node.Parameters) is { Group: { } group } parts)
            scene.Facts[World] = new StaticBonusGroupWorld(game, scene.You, game.Bob,
                [.. StaticBonusGroupWorld.Lines(parts, node.Parameters, group)]);
        var attachmentClause = StaticBonusFamily.Parse(node.Parameters)?.AttachmentPrinted is not null;
        scene.Facts[Attached] = Place(scene.You);
        scene.Facts[Beside] = Place(scene.You);
        scene.Facts[Theirs] = Place(game.Bob);

        Card Place(Majik.Core.Players.Player player) => attachmentClause
            ? game.Place(player, new Creature("Bearer Fixture", "{1}", 3, 5)) : game.Place(player, Creature);
        if (StaticBonusFamily.Parse(node.Parameters)?.GroupSubtype is { } subtype)
        {
            scene.Facts[SourceSubtype] = subtype;
            game.Services.Effects.Register(TypeEffects.AddSubtype((Permanent)scene.Facts[Attached]!, subtype));
            game.Services.Effects.Register(TypeEffects.AddSubtype((Permanent)scene.Facts[Theirs]!, subtype));
        }
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        scene.Facts[Played] = node;
        if (scene.Facts.GetValueOrDefault(ControlReading) is LineReading control)
        {
            scene.Facts[ControlFailure] = Xunit.Record.Exception(() =>
                StaticControlInAGameTests.PlayReading(control, omitLine ? [] : Abilities(node)));
            return;
        }
        var parts = StaticBonusFamily.Parse(node.Parameters) ?? throw new NotSupportedException($"{node} is no reading of the family.");
        var definition = parts switch
        {
            { GroupSubtype: not null } => CardDefinition.Creature(GroupSource, "{1}", 3, 5)
                .WithSubtypes((CardSubtype)scene.Facts[SourceSubtype]!),
            { GroupCondition: not null } or { ExcludesSource: true } => CardDefinition.Creature(node.Self ?? GroupSource, "{1}", 3, 5),
            { IsGroup: true } => CardDefinition.Enchantment(GroupSource, "{1}"),
            { Equipment: true } => CardDefinition.Artifact(Equipment.Name, "{1}").WithSubtypes(CardSubtype.Equipment),
            _ => CardDefinition.Enchantment(Aura.Name, "{1}").WithSubtypes(CardSubtype.Aura)
                .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef()),
        };
        if (!omitLine)
            foreach (var ability in Abilities(node)) definition.WithAbility(ability);
        var chooses = Choices(StaticBonusFamily.Parse(((LineReading)scene.Facts[Played]!).Parameters)!);
        foreach (var choice in chooses) definition.WithAbility(choice.Setter);
        var built = (Permanent)DefinitionBuild.Build(definition.Build(), scene.You);
        if (parts.Group is not null) scene.Facts[PrintedGroupAbilities] = built.Abilities.Count;
        if (chooses.Count > 0) StaticBonusGroupWorld.Choose(game, scene.You);
        var card = chooses.Count > 0 ? game.Enter(scene.You, built) : game.Place(scene.You, built);
        using var scope = game.Game.EnterScope();
        var creature = (Permanent)scene.Facts[Attached]!;
        if (!parts.IsGroup) card.AttachTo(creature);
        else if (parts.Subject == StaticBonusFamily.TurnHexproof) game.SetTurn(scene.You);
        else if (parts.GroupSubtype is null && parts.Group is null) LiveAttack.Announce(LiveAttack.Declare(scene.You, game.Bob, creature));
        scene.Facts[Bearer] = card;
        if (parts.AttachmentPrinted is not null)
        {
            scene.Facts[InitialAttachment] = Snapshot.Of(game);
            scene.Facts[AttachmentFailure] = await Xunit.Record.ExceptionAsync(() =>
                StaticBearerGame.Verify(game, card, creature, [parts], isolated: true));
            return;
        }
        if (scene.Facts.GetValueOrDefault(World) is StaticBonusGroupWorld world)
        {
            world.Source = card;
            foreach (var condition in world.Conditions)
                await StaticGroupConditionGame.Verify(game, card, condition, reason => world.Expect(true, reason));
        }
        game.CheckStateBasedActions();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var played = (LineReading)scene.Facts[Played]!;
        played.Rest.Should().Be(node.Rest, "the reading preserves its printed ability word (CR 207.2c)");
        played.Self.Should().Be(node.Self, "the reading preserves how the line names its source (CR 201.5)");
        if (scene.Facts.ContainsKey(ControlReading))
        {
            scene.Facts[ControlFailure].Should().BeNull("both sides of the printed bonus must play as written");
            return;
        }
        var parts = StaticBonusFamily.Parse(node.Parameters)!;
        var game = scene.Game;
        var card = (Permanent)scene.Facts[Bearer]!;
        var host = (Permanent)scene.Facts[Attached]!;
        if (parts.AttachmentPrinted is not null)
        {
            played.Should().Be(node, "the built attachment must represent the exact printed reading");
            scene.Facts.GetValueOrDefault(AttachmentFailure).Should().BeNull("every attached arm must play: {0}",
                scene.Facts.GetValueOrDefault(AttachmentFailure));
            ScenarioKit.Unchanged(before, (Snapshot)scene.Facts[InitialAttachment]!, 1);
            return;
        }
        if (parts.Subject == StaticBonusFamily.TurnHexproof)
        {
            var world = scene.Facts.GetValueOrDefault(World) as StaticBonusGroupWorld;
            Keywords(card).Should().Equal(parts.IncludesSource ? ["hexproof"] : Array.Empty<string>());
            Keywords(host).Should().Equal(node.Parameters.EndsWith("creatures_you_control", StringComparison.Ordinal)
                ? ["hexproof"] : Array.Empty<string>());
            world?.Expect(true, "the printed group gets hexproof on the source controller's turn");
            var marker = card.Abilities.Should().ContainSingle().Subject;
            var turnGrant = game.Services.Effects.RegisteredEffects.OfType<DefinedStaticEffect>()
                .Should().ContainSingle(e => e.Anchor == card).Subject;
            var (boundCard, boundAbility) = turnGrant.RequiredAbility.GetValueOrDefault();
            boundCard.Should().BeSameAs(card);
            boundAbility.Should().BeSameAs(marker);
            turnGrant.Def.Parts.Select(Describe).Should().Equal("keywords hexproof");
            game.SetTurn(game.Bob);
            Keywords(card).Should().BeEmpty();
            Keywords(host).Should().BeEmpty();
            world?.Expect(false, "the grant ends on another player's turn");
            ScenarioKit.Unchanged(before, after, 1);
            return;
        }
        if (parts.Group is not null)
        {
            CheckAnyGroup(parts, scene, card);
            // Player-fact arrangements can change an opponent's hand or the source's controller.
            // The group world separately checks the exact bonus on every recipient across those changes.
            if (parts.GroupCondition is ObjectFilter.GraveyardQuantity { Condition.ReadsAnOpponent: true })
                (after[1] with { Exile = before[1].Exile }).Should().BeEquivalentTo(before[1],
                    "only the graveyard setup cards move to the opponent's exile (CR 611.3a)");
            else if (parts.GroupCondition is not { } guard || !StaticPlayerConditionGame.Handles(guard))
                ScenarioKit.Unchanged(before, after, 1);
            return;
        }
        if (parts.IsGroup)
        {
            CheckGroup(parts, scene, card);
            ScenarioKit.Unchanged(before, after, 1);
            return;
        }

        // The subject names the kind of card that has the line (CR 301.5, 303.4): an Equipment and an Aura build the same
        // effect, and only the card tells them apart.
        card.Subtypes.Should().Contain(parts.Equipment ? CardSubtype.Equipment : CardSubtype.Aura);
        card.Subtypes.Should().NotContain(parts.Equipment ? CardSubtype.Aura : CardSubtype.Equipment);

        var (power, toughness) = parts.Change ?? (0, 0);
        if (5 + toughness <= 0)
            host.Zone.Should().Be(ZoneType.Graveyard, "a creature with no toughness left dies (CR 704.5f)");
        else
        {
            card.AttachedTo.Should().BeSameAs(host, "the card is on the creature it gives the line to");
            Stats(host).Should().Be((3 + power, 5 + toughness), "the creature the card is on gets exactly the change");
            ExpectProtection(host, parts, true, "the attached creature alone gains each protection");
            ExpectWard(host, parts, true, "the attached creature alone gains the ward");
            Keywords(host).Should().Equal(Shown(parts), "the creature has the printed keywords and no other");
            ExpectRestriction(game, host, parts, true, "the attached creature has the printed restriction");
        }
        foreach (var other in new[] { Beside, Theirs })
        {
            var creature = (Permanent)scene.Facts[other]!;
            Stats(creature).Should().Be((3, 5), "only the creature the card is on (CR 301.5c, 303.4)");
            Keywords(creature).Should().BeEmpty("only the creature the card is on");
            ExpectProtection(creature, parts, false, "the Equipment is on another creature");
            ExpectWard(creature, parts, false, "the card is on another creature");
            ExpectRestriction(game, creature, parts, false, "only the creature the card is on");
        }

        // The card the build made is the line and nothing else: one static ability, and one effect that has the printed
        // parts and no other.
        var abilities = card.Abilities.Select(a => a is KeywordAbility k ? k.Keyword : a.GetType().Name).ToList();
        var statics = Enumerable.Repeat("StaticAbility", parts.Restriction is null ? 1 : 2);
        abilities.Should().Equal(parts.Equipment ? statics : statics.Prepend("Enchant creature"),
            "the card has the ability the line prints and no other");
        var effects = game.Services.Effects.RegisteredEffects.OfType<DefinedStaticEffect>().Where(e => e.Anchor == card).ToList();
        effects.Should().HaveCount(statics.Count(), "each ability of the line is one static effect");
        // A restriction is its own ability, the one the restriction line alone would be (CR 508.1c, 509.1b).
        var effect = effects.Should().ContainSingle(e => e.Def.Parts.OfType<LayerPart.PtModify>().Any() || e.Def.Parts.OfType<LayerPart.Abilities>().Any())
            .Subject;
        effect.Def.Affects.Should().Be(Selector.AttachedTo);
        effect.Def.Duration.Should().Be(DurationDef.WhileAbilityExists);
        var expected = new List<string>();
        if (parts.Change is { } c) expected.Add($"change {c.Power}/{c.Toughness}");
        if (!parts.Keywords.IsEmpty)
            expected.Add(DescribeKeywords(parts.Keywords));
        if (!parts.Protections.IsDefaultOrEmpty)
            expected.Add(DescribeKeywords(parts.Protections.Select(p => "protection from " + p.Text)));
        effect.Def.Parts.Select(Describe).Should().Equal(expected, "the effect has the printed parts, in order, and no other");

        ScenarioKit.Unchanged(before, after, 1);
    }

    private static void CheckAnyGroup(StaticBonusFamily.Parts parts, Scene scene, Permanent source)
    {
        // A source may receive its own grant on the battlefield. Count its own abilities before it enters.
        ((int)scene.Facts[PrintedGroupAbilities]!).Should().Be(1 + Choices(parts).Count,
            "the source has only the printed static ability and the fixture's entry choices");
        var world = (StaticBonusGroupWorld)scene.Facts[World]!;
        world.Source = source;
        world.Expect(true, "the group holds exactly what its words say");
        world.Later("a permanent that comes later has it too");
        world.ExpectSource(source);

        var node = (LineReading)scene.Facts[Played]!;
        var continuation = StaticBonusGroupWorld.Continuation(node.Parameters);
        var effects = scene.Game.Services.Effects.RegisteredEffects.OfType<DefinedStaticEffect>().Where(e => e.Anchor == source).ToArray();
        effects.Should().HaveCount(continuation is null ? 1 : 2);
        var marker = source.Abilities.OfType<FrameBuildContext.StaticAbility>().Should().ContainSingle().Subject;
        effects.Should().OnlyContain(effect => effect.RequiredAbility!.Value.Ability == marker);
        if (continuation is { } grant)
        {
            effects[1].Def.Affects.Should().Be(StaticClause.Affects(grant.Members, grant.Condition));
            effects[1].Def.Parts.Select(Describe).Should().Equal($"keywords {string.Join(",", grant.Keywords)}");
        }
        var effect = effects[0];
        var recipients = parts.Group!;
        var selector = parts.GroupCondition is { } guard
            ? Selector.Permanents(new ObjectFilter.SourceMatches(guard) & recipients.Filter)
            : recipients;
        effect.Def.Affects.Should().Be(selector);
        effect.Def.Duration.Should().Be(DurationDef.WhileAbilityExists);
        var expected = new List<string>();
        if (parts.Change is { } c) expected.Add($"change {c.Power}/{c.Toughness}");
        if (!parts.Keywords.IsEmpty) expected.Add(DescribeKeywords(parts.Keywords));
        effect.Def.Parts.Select(Describe).Should().Equal(expected, "the effect has the printed parts, in order, and no other");
    }

    private static void CheckGroup(StaticBonusFamily.Parts parts, Scene scene, Permanent source)
    {
        StaticBonusLinesInAGameTests.Expect((Permanent)scene.Facts[Attached]!, parts, true, "the controller's creature matches the printed group");
        StaticBonusLinesInAGameTests.Expect((Permanent)scene.Facts[Beside]!, parts,
            !parts.AttackingOnly && parts.GroupSubtype is null, "this creature has no extra subtype and stays out of combat");
        StaticBonusLinesInAGameTests.Expect((Permanent)scene.Facts[Theirs]!, parts, false, "an opponent controls this creature");

        var marker = source.Abilities.Should().ContainSingle().Subject;
        var effect = scene.Game.Services.Effects.RegisteredEffects.OfType<DefinedStaticEffect>().Where(e => e.Anchor == source)
            .Should().ContainSingle().Subject;
        var (boundSource, boundMarker) = effect.RequiredAbility.GetValueOrDefault();
        boundSource.Should().BeSameAs(source);
        boundMarker.Should().BeSameAs(marker);
        var creature = ObjectFilter.Is(CardType.Creature);
        var group = parts.GroupSubtype is { } subtype
            ? parts.ExcludesSource ? ObjectFilter.Is(subtype) : creature & ObjectFilter.Is(subtype)
            : parts.AttackingOnly ? creature & ObjectFilter.Attacking : creature;
        group &= ObjectFilter.YouControl;
        if (parts.ExcludesSource) group &= ObjectFilter.Other;
        effect.Def.Affects.Should().Be(Selector.Permanents(group));
        if (parts.GroupSubtype is not null)
            StaticBonusLinesInAGameTests.Expect(source, parts, !parts.ExcludesSource, "the source has the printed subtype");
        else if (parts.ExcludesSource)
            StaticBonusLinesInAGameTests.Expect(source, parts, false, "other creatures exclude the source");
        effect.Def.Duration.Should().Be(DurationDef.WhileAbilityExists);
        effect.Def.Parts.Select(Describe).Should().Equal(parts.Change is { } change
            ? $"change {change.Power}/{change.Toughness}" : $"keywords {parts.Keywords[0]}");
    }

    private static string Describe(LayerPart part) => part switch
    {
        LayerPart.PtModify { Delta: { Power: Quantity.Constant p, Toughness: Quantity.Constant t } } => $"change {p.Value}/{t.Value}",
        LayerPart.Abilities { Change: AbilityChange.AddAbilities add } =>
            $"keywords {string.Join(",", add.Added.Select(Item))}",
        _ => $"<{part}>",
    };

    private static string DescribeKeywords(IEnumerable<string> items) =>
        $"keywords {string.Join(",", items.SelectMany(item => StaticBonusFamily.ProtectionItems(item) is { IsEmpty: false } protections
            ? protections.Select(protection => "protection from " + protection.Text) : [item.ToLowerInvariant()]))}";

    private static string Item(AbilityDef given) => given switch
    {
        AbilityDef.Keyword { Value: null } k => k.Name.ToLowerInvariant(),
        AbilityDef.Keyword { Name: "Ward", Value: { } amount } => $"ward {{{amount}}}",
        ProtectionGrantDef protection => $"protection from {protection.Text}",
        _ => $"<{given}>",
    };

    internal static int? WardOf(string item) =>
        item.StartsWith("ward {", StringComparison.Ordinal)
            ? int.Parse(item["ward {".Length..^1], System.Globalization.CultureInfo.InvariantCulture) : null;

    /// <summary>The printed items a creature shows as keywords: protection is its own ability (CR 702.16).</summary>
    internal static IEnumerable<string> Shown(StaticBonusFamily.Parts parts) => Shown(parts.Keywords);

    internal static IEnumerable<string> Shown(IEnumerable<string> items) =>
        items.Where(k => !k.StartsWith("protection from ", StringComparison.OrdinalIgnoreCase))
            .Select(k => WardOf(k) is null ? k.ToLowerInvariant() : "ward").Order(StringComparer.Ordinal);

    internal static IEnumerable<ProtectionQuality> ProtectionGiven(IEnumerable<string> items) => items
        .SelectMany(item => StaticBonusFamily.ProtectionItems(item))
        .SelectMany(p => ProtectionQuality.IndividualColors(p.Quality, p.Text)).Select(pair => pair.Quality);

    internal static IEnumerable<string> GrantFacts(Permanent creature) =>
        Keywords(creature).Where(keyword => keyword != "ward")
            .Concat(creature.Abilities.OfType<KeywordAbility>()
                .Where(ability => ability is { Keyword: "Ward", Arg: not null }).Select(ability => $"ward {{{ability.Arg}}}"))
            .Concat(Protection.IndividualQualities(creature).Select(pair => $"protection from {pair.Text}"))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);

    internal static IEnumerable<string> GrantFacts(IEnumerable<string> items) =>
        items.Where(item => !item.StartsWith("protection from ", StringComparison.OrdinalIgnoreCase))
            .Select(item => item.ToLowerInvariant())
            .Concat(items.SelectMany(item => StaticBonusFamily.ProtectionItems(item)).SelectMany(p => ProtectionQuality.IndividualColors(p.Quality, p.Text))
                .Select(pair => $"protection from {pair.Text.ToLowerInvariant()}"))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);

    internal static void ExpectProtection(Permanent creature, StaticBonusFamily.Parts parts, bool has, string because)
    {
        var printed = (parts.Protections.IsDefaultOrEmpty ? [] : parts.Protections.Select(p => p.Quality))
            .Concat(ProtectionGiven(parts.Keywords)).ToArray();
        if (printed.Length == 0) return;
        var expected = has ? printed : [];
        Protection.IndividualQualities(creature).Select(pair => pair.Quality).Should().BeEquivalentTo(expected, because);
    }

    // CR 702.21a: the price of the ward is the printed one.
    internal static void ExpectWard(Permanent creature, StaticBonusFamily.Parts parts, bool has, string because)
    {
        var printed = parts.Keywords.Select(WardOf).OfType<int>().ToList();
        if (printed.Count == 0) return;
        creature.Abilities.OfType<KeywordAbility>().Where(k => k.Keyword == "Ward").Select(k => k.Arg)
            .Should().Equal(has ? printed.Cast<int?>() : [], because);
    }

    // CR 508.1c, 509.1b: asked of the offer and of the judge of a declaration, beside a creature of another player.
    internal static void ExpectRestriction(TestGame game, Permanent creature, StaticBonusFamily.Parts parts, bool has, string because)
    {
        if (parts.Restriction is not { } cant) return;
        // A creature already there is asked, so the game keeps what it had.
        var fixture = game.Players.Where(p => !ReferenceEquals(p, creature.Controller))
            .SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>()
            .FirstOrDefault(c => c.Name == StaticBonusLinesInAGameTests.Host && c.Attachments.Count == 0);
        var placed = fixture is null;
        fixture ??= (Permanent)game.Place(game.Players.First(p => !ReferenceEquals(p, creature.Controller)),
            StaticBonusLinesInAGameTests.Host);
        using (game.Game.EnterScope())
        {
            fixture.ClearSummoningSickness();
            creature.ClearSummoningSickness();
            ConditionalCombatRestrictionInAGameTests.CanBlock(game, creature, fixture)
                .Should().Be(!has || cant == "be blocked", because);
            ConditionalCombatRestrictionInAGameTests.CanBlock(game, fixture, creature)
                .Should().Be(!has || cant != "be blocked", because);
            ConditionalCombatRestrictionInAGameTests.CanAttack(game, creature)
                .Should().Be(!has || cant != "attack or block", because);
        }
        if (placed) ScenarioKit.Leave(game, fixture);
    }

    internal static (int Power, int Toughness) Stats(Permanent creature) =>
        (creature.GetEffectivePower(), creature.GetEffectiveToughness());

    internal static IEnumerable<string> Keywords(Permanent creature) =>
        creature.ActiveEffects!.EffectiveKeywords(creature).Select(k => k.ToLowerInvariant()).Order(StringComparer.Ordinal);

    /// <summary>One number of the change by one, a keyword dropped, one replaced by another, one added, the subject changed.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var parts = StaticBonusFamily.Parse(node.Parameters)!;
        if (parts.Subject == StaticBonusFamily.TurnHexproof)
        {
            var other = parts.IncludesSource ? "creatures_you_control" : WholeLineFamily.OwnName;
            yield return new LineReading(node.Family, $"{StaticBonusFamily.TurnHexproof} {other}",
                Self: parts.IncludesSource ? null : "this creature");
            if (parts is { IncludesSource: true, Group: not null })
                yield return new LineReading(node.Family, $"{StaticBonusFamily.TurnHexproof} {WholeLineFamily.OwnName}", Self: node.Self);
            yield break;
        }
        if (parts.Group is not null)
        {
            var mutations = StaticBonusFamily.IsControlPair(node.Parameters) || StaticControlInAGameTests.IsSoleCreature(parts.GroupCondition)
                ? ControlMutations(node, parts) : GroupMutations(node, parts);
            foreach (var mutant in mutations) yield return mutant;
            yield break;
        }
        if (parts.GroupSubtype is { } subtype && parts.Change is var (power, toughness))
        {
            var partition = parts.ExcludesSource ? StaticBonusFamily.GroupPtOther : StaticBonusFamily.GroupPt;
            var opposite = parts.ExcludesSource ? StaticBonusFamily.GroupPt : StaticBonusFamily.GroupPtOther;
            var otherSubtype = subtype == CardSubtype.Dragon ? CardSubtype.Sliver : CardSubtype.Dragon;
            yield return node with { Parameters = $"{opposite} {subtype} {Signed(power)}/{Signed(toughness)}" };
            yield return node with { Parameters = $"{partition} {otherSubtype} {Signed(power)}/{Signed(toughness)}" };
            yield return node with { Parameters = $"{partition} {subtype} {Signed(power + 1)}/{Signed(toughness)}" };
            yield return node with { Parameters = $"{partition} {subtype} {Signed(power)}/{Signed(toughness + 1)}" };
            yield return node with { Parameters = $"{node.Parameters} trample" };
            yield break;
        }
        if (parts is { IsGroup: true, Change: var (p0, t0) })
        {
            yield return node with { Parameters = $"creatures-you-control {Signed(p0 + 1)}/{Signed(t0)}" };
            yield return node with { Parameters = $"creatures-you-control {Signed(p0)}/{Signed(t0 + 1)}" };
            yield return node with { Parameters = $"other-creatures-you-control {Signed(p0)}/{Signed(t0)}" };
            yield return node with { Parameters = $"{node.Parameters} trample" };
            yield break;
        }
        if (parts.IsGroup)
        {
            var alternateSubject = parts.AttackingOnly || parts.ExcludesSource ? "creatures-you-control" : "attacking-creatures-you-control";
            var keyword = parts.Keywords[0] == "flying" ? "reach" : "flying";
            yield return node with { Parameters = $"{alternateSubject} {parts.Keywords[0]}" };
            yield return node with { Parameters = $"{parts.Subject} {keyword}" };
            yield return node with { Parameters = $"{node.Parameters}|{keyword}" };
            yield break;
        }
        if (!parts.Protections.IsDefaultOrEmpty)
        {
            var (protectionPower, protectionToughness) = parts.Change!.Value;
            var (first, second) = (parts.Protections[0].Text, parts.Protections[1].Text);
            var alternate = new[] { "white", "blue", "black" }.First(color => color != first && color != second);
            var prefix = $"equipped {Signed(protectionPower)}/{Signed(protectionToughness)} protection from ";
            yield return node with { Parameters = $"{prefix}{first}" };
            yield return node with { Parameters = $"{prefix}{second}" };
            yield return node with { Parameters = $"{prefix}{alternate}|{second}" };
            yield return node with { Parameters = $"{prefix}{first}|{alternate}" };
            yield return node with { Parameters = $"equipped {Signed(protectionPower + 1)}/{Signed(protectionToughness)} protection from {first}|{second}" };
            yield return node with { Parameters = $"equipped {Signed(protectionPower)}/{Signed(protectionToughness + 1)} protection from {first}|{second}" };
            yield break;
        }
        var subject = parts.Equipment ? "equipped" : "enchanted";
        if (parts is { Restriction: { } restriction, Change: var (rp, rt) })
        {
            var other = restriction == "be blocked" ? "block" : "be blocked";
            var size = $"{Signed(rp)}/{Signed(rt)}";
            foreach (var mutant in new[]
            {
                $"{subject} {Signed(rp + 1)}/{Signed(rt)}; can't {restriction}",
                $"{subject} {Signed(rp)}/{Signed(rt + 1)}; can't {restriction}",
                $"{subject} {size}; can't {other}",
                $"{subject} {size}",
            })
                if (StaticBonusFamily.Parse(mutant) is not null) yield return node with { Parameters = mutant };
            yield break;
        }
        string Cite(string who, (int, int)? change, IEnumerable<string> keywords)
        {
            var words = new List<string> { who };
            if (change is var (p, t)) words.Add($"{Signed(p)}/{Signed(t)}");
            var list = keywords.ToArray();
            if (list.Length > 0) words.Add(string.Join('|', list));
            return string.Join(' ', words);
        }

        if (parts.Change is { } c)
            foreach (var (p, t) in new[] { (c.Power + 1, c.Toughness), (c.Power - 1, c.Toughness), (c.Power, c.Toughness + 1), (c.Power, c.Toughness - 1) })
                yield return node with { Parameters = Cite(subject, (p, t), parts.Keywords) };
        if (parts.Change is not null && !parts.Keywords.IsEmpty)
            yield return node with { Parameters = Cite(subject, parts.Change, []) };
        for (var i = 0; i < parts.Keywords.Length; i++)
        {
            var rest = parts.Keywords.RemoveAt(i);
            if (rest.IsEmpty && parts.Change is null) continue;
            yield return node with { Parameters = Cite(subject, parts.Change, rest) };
            var swapped = parts.Keywords.SetItem(i, parts.Keywords[i] == "flying" ? "reach" : "flying");
            if (swapped.Distinct().Count() == swapped.Length)
                yield return node with { Parameters = Cite(subject, parts.Change, swapped) };
        }
        for (var i = 0; i < parts.Keywords.Length; i++)
        {
            var item = parts.Keywords[i];
            var changed = WardOf(item) is { } price ? $"ward {{{price + 1}}}"
                : StaticBonusFamily.ProtectionItems(item) is [var quality, ..] ? $"protection from {(quality.Text == "white" ? "blue" : "white")}" : null;
            if (changed is not null)
                yield return node with { Parameters = Cite(subject, parts.Change, parts.Keywords.SetItem(i, changed)) };
        }
        var extra = parts.Keywords.Contains("flying") ? "reach" : "flying";
        yield return node with { Parameters = Cite(subject, parts.Change, parts.Keywords.Add(extra)) };
        if (parts.Change is not null && parts.Keywords.IsEmpty)
            yield return node with { Parameters = Cite(subject, parts.Change, [extra]) };
        yield return node with { Parameters = Cite(parts.Equipment ? "enchanted" : "equipped", parts.Change, parts.Keywords) };
    }

    private static IEnumerable<LineReading> ControlMutations(LineReading node, StaticBonusFamily.Parts parts)
    {
        const string gets = " gets ";
        var start = node.Parameters.IndexOf(gets, StringComparison.Ordinal) + gets.Length;
        var end = node.Parameters.IndexOf(' ', start);
        if (end < 0) end = node.Parameters.Length - 1;
        var replacement = node.Parameters[start..end] == "+1/+1" ? "+0/+0" : "+1/+1";
        yield return node with { Parameters = node.Parameters[..start] + replacement + node.Parameters[end..] };
        foreach (var keyword in parts.Keywords)
            yield return node with { Parameters = node.Parameters.Replace(keyword, "reach", StringComparison.Ordinal) };
        if (StaticBonusFamily.IsControlPair(node.Parameters))
        {
            const string other = " other creatures you control";
            const string all = " creatures you control";
            var hasOther = node.Parameters.Contains(other, StringComparison.Ordinal);
            yield return node with { Parameters = node.Parameters.Replace(hasOther ? other : all, hasOther ? all : other, StringComparison.Ordinal) };
            // The group's own size is a second number, not the source's.
            const string get = " get +";
            if (node.Parameters.IndexOf(get, StringComparison.Ordinal) is >= 0 and var group)
                yield return node with { Parameters = node.Parameters[..(group + get.Length)] + "9" + node.Parameters[(group + get.Length + 1)..] };
        }
        else
            yield return node with { Parameters = node.Parameters.Replace("exactly one", "at least one", StringComparison.Ordinal) };
    }

    /// <summary>One number by one, a keyword dropped or added, and each term of the group dropped.</summary>
    private static IEnumerable<LineReading> GroupMutations(LineReading node, StaticBonusFamily.Parts parts)
    {
        var words = node.Parameters.Split(' ')[1];
        string Cite(string group, (int Power, int Toughness)? change, IEnumerable<string> keywords)
        {
            var list = string.Join('|', keywords);
            return string.Join(' ', new[]
            {
                "of", group, change is var (p, t) ? $"{Signed(p)}/{Signed(t)}" : null, list.Length > 0 ? list : null,
            }.OfType<string>());
        }

        var candidates = new List<string>();
        if (parts.Change is var (power, toughness))
        {
            candidates.Add(Cite(words, (power + 1, toughness), parts.Keywords));
            candidates.Add(Cite(words, (power, toughness + 1), parts.Keywords));
            if (!parts.Keywords.IsEmpty) candidates.Add(Cite(words, parts.Change, []));
        }
        candidates.Add(Cite(words, parts.Change, parts.Keywords.Add(parts.Keywords.Contains("flying") ? "reach" : "flying")));
        foreach (var smaller in Without(parts.Group!.Filter))
            if (AffectedGroupFamily.PrintDeclarationGroup(smaller) is { } phrase)
                candidates.Add(Cite(phrase.Replace(' ', '_'), parts.Change, parts.Keywords));

        return candidates.Distinct().Where(c => c != node.Parameters && StaticBonusFamily.Parse(c) is not null)
            .Select(c => node with { Parameters = c });
    }

    // The filter with one conjunct gone.
    private static IEnumerable<ObjectFilter> Without(ObjectFilter filter)
    {
        if (filter is not ObjectFilter.And(var a, var b)) yield break;
        yield return a;
        yield return b;
        foreach (var smaller in Without(a)) yield return smaller & b;
        foreach (var smaller in Without(b)) yield return a & smaller;
    }

    private static string Signed(int n) => n.ToString("+0;-0;+0", System.Globalization.CultureInfo.InvariantCulture);
}
