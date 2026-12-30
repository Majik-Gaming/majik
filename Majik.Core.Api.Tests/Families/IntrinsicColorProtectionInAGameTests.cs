using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Bot.Decks;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Game;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Simulation;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class IntrinsicColorProtectionProof : WholeLineProof<IntrinsicColorProtectionFamily>
{
    private const string Fixture = "Protection fixture";

    protected override CardEntity Host(LineReading node) =>
        new() { Name = Fixture, TypeLine = "Creature", OracleText = Family.TryRender(node) };

    public override void Arrange(LineReading node, Scene scene) { }

    protected override Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var definition = CardDefinition.Creature(Fixture, "{0}", 2, 4);
        if (!omitLine)
            foreach (var ability in Family.Define(node)!.Value) definition.WithAbility(ability);
        var card = scene.Game.Place(scene.You, (Permanent)DefinitionBuild.Build(definition.Build(), scene.You));
        scene.Facts["bearer"] = card;
        return Task.CompletedTask;
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var card = (Permanent)scene.Facts["bearer"]!;
        var colors = IntrinsicColorProtectionInAGameTests.Colors(node.Parameters);
        var protectedSource = IntrinsicColorProtectionInAGameTests.Source(scene.Game, scene.Game.Bob, colors, flying: true);
        var neutralSource = IntrinsicColorProtectionInAGameTests.Source(scene.Game, scene.Game.Bob, []);
        foreach (var color in colors)
        {
            var source = IntrinsicColorProtectionInAGameTests.Source(scene.Game, scene.Game.Bob, [color], flying: true);
            DamageFunnel.Deal(card, 1, source).Should().Be(0);
        }
        DamageFunnel.Deal(card, 1, protectedSource).Should().Be(0);
        DamageFunnel.Deal(card, 1, neutralSource).Should().Be(1);

        var keywords = StateSnapshotter.KeywordsWithOrigins(card, viewer: null);
        if (node.Parameters.StartsWith("flying;", StringComparison.Ordinal))
            keywords.Enforced.Should().Contain("Flying");
        if (node.Parameters.StartsWith("first strike;", StringComparison.Ordinal))
            keywords.Enforced.Should().Contain("First strike");
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var words = node.Parameters.Split(';');
        var colorAt = words[0] is "flying" or "first strike" ? 1 : 0;
        var other = new[] { "white", "blue", "black", "red", "green" }.FirstOrDefault(color => !words.Contains(color));
        for (var i = colorAt; i < words.Length; i++)
        {
            if (other is not null)
                yield return node with { Parameters = string.Join(';', words.Take(i).Append(other).Concat(words.Skip(i + 1))) };
            yield return node with { Parameters = string.Join(';', words.Where((_, index) => index != i)) };
        }
        if (colorAt != 0) yield return node with { Parameters = string.Join(';', words.Skip(1)) };
    }
}

[PlaysFamily(IntrinsicColorProtectionFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed class IntrinsicColorProtectionInAGameTests(ITestOutputHelper output)
{
    public static IPlaysLine LineGame => new CardLineGame(async (name, lines) =>
    {
        using (var faults = EngineDiagnostics.Collect())
        {
            await new IntrinsicColorProtectionInAGameTests(new NoOutput()).EveryCompleteCard_UsesEachOfItsPrintedColorsInPlay(name);
            faults.Faults.Should().BeEmpty("only a block that flying refuses is a contained fault here");
        }

        // The keyword that heads a joined line ("Flying, protection from red") is part of the line.
        foreach (var keyword in lines.Select(line => line.Parameters.Split(';')[0]).Where(word => word is "flying" or "first strike"))
            await (keyword == "flying" ? CombatKeywordLinesInAGameTests.FliesPastColorless(name) : PlayCompanion(name, keyword));
    }, containedFaults: true);

    private const string FamilyId = "line." + IntrinsicColorProtectionFamily.FamilyName;
    private static readonly IntrinsicColorProtectionFamily Family = new();
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Plays(CardEntity row, PrintedLine line) => GeneratedCardInventory.Contains(row.Name);

    public static TheoryData<string> Cards() => Family.Cards();

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in new IntrinsicColorProtectionProof().PoolReadings) data.Add(reading.Parameters);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public Task Baseline(string parameters) =>
        ProofRunner.For(new IntrinsicColorProtectionProof()).Baseline(new LineReading(Family.Name, parameters));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryCompleteCard_UsesEachOfItsPrintedColorsInPlay(string name)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var table = Table.Of(game);
        var card = table.Put(name);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var printed = PrintedLines.Of(row).Where(line => Family.Read(row, line) is not null).ToArray();
        var colors = printed.SelectMany(line => Colors(Family.Read(row, line)!.Parameters)).ToArray();

        await PlayColors(game, table, card, colors);
        var keywords = StateSnapshotter.KeywordsWithOrigins(card, viewer: null);
        foreach (var color in colors)
        {
            var marker = $"Protection from {color.ToString().ToLowerInvariant()}";
            keywords.Enforced.Should().Contain(marker);
            keywords.Unproven.Should().NotContain(marker);
            KeywordEnforcement.EnforcedBy(card, marker).Should().Be(KeywordEnforcement.ProtectionRule);
        }

        var textFactory = new ScryfallCardFactory(EmbeddedCardRepository.Shared, effects: game.Services.Effects);
        var textBuilt = textFactory.Create(name, table.You);
        textBuilt.Abilities.OfType<ProtectionAbility>().Where(ability => ability.FromCardData)
            .SelectMany(ability => ability.Qualities).OfType<ProtectionQuality.OfColor>()
            .Select(quality => quality.Color).Should().BeEquivalentTo(colors);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task TheCurrentControllerKeepsThePrintedProtection() => Sweep(Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task AThirdSeatGetsTheSameProtectionWithoutTouchingTheBystander() => Sweep(Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task ATokenCopyKeepsEachPrintedProtection() => Sweep(Variant.Copy);

    private Task Sweep(Variant variant) => new IntrinsicColorProtectionProof().Sweep("", variant,
        (name, v) => PlayNamed(name, v),
        output, (name, v) => PlayNamed(name, v, omit: true));

    private static async Task PlayNamed(string name, Variant variant, bool omit = false)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var card = table.Put(name);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var colors = PrintedLines.Of(row).Select(line => Family.Read(row, line)).OfType<LineReading>()
            .SelectMany(line => Colors(line.Parameters)).ToArray();
        if (omit)
        {
            // The marker alone is insufficient to protect the permanent.
            foreach (var ability in card.Abilities.OfType<ProtectionAbility>().ToArray()) card.RemoveAbility(ability);
        }

        await PlayColors(game, table, card, colors);
    }

    private static async Task PlayColors(TestGame game, Table table, Permanent card, ManaColor[] colors)
    {
        colors.Should().NotBeEmpty();
        card.Controller.Should().BeSameAs(table.You);
        // A card's trigger on the red spells these games cast is its other line's proof.
        game.Services.Triggers.AddAbilitySuppression(card, ability => ability is TriggeredAbility
            { Program: TriggerProgram.FrameProgram { Frame.When: TriggerDef.SpellCast } });
        var before = Snapshot.Of(game);
        foreach (var color in colors.Distinct())
        {
            var blocker = Source(game, table.Foe, [color], flying: true, blocking: card);
            CheckBlock(game, card, blocker, mayBlock: false);

            await CheckTargetingOffer(game, table.Foe, card, color);

            var equipment = Equipment(game, table.Foe, color);
            equipment.AttachTo(card);
            CheckAttachments(game);
            equipment.AttachedTo.Should().BeNull($"a {color} Equipment falls off (CR 702.16d, 704.5n)");
            equipment.Zone.Should().Be(ZoneType.Battlefield);
            DamageFunnel.Deal(card, 1, blocker, bus: game.Services.Replacements).Should().Be(0);
        }

        var neutral = Source(game, table.Foe, [], flying: true, blocking: card);
        CheckBlock(game, card, neutral, mayBlock: true);
        var neutralEquipment = Equipment(game, table.Foe, null);
        neutralEquipment.AttachTo(card);
        CheckAttachments(game);
        neutralEquipment.AttachedTo.Should().BeSameAs(card);
        (await game.CastAsync(table.Foe, TargetingSpell(game, table.Foe, null), card)).Should().BeTrue();
        await game.ResolveAsync();
        DamageFunnel.Deal(card, 1, neutral, bus: game.Services.Replacements).Should().Be(1);
        if (table.Variant == Variant.ThreeSeats) ScenarioKit.Unchanged(before, Snapshot.Of(game), 1);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public void ADepartedDamageSourceKeepsTheColorItHadOnDeparture()
    {
        using var game = Table.New();
        var card = Table.Of(game).Put("Aven Smokeweaver");
        // The source entered colorless, became red, left while red, and returned colorless.
        var source = Source(game, game.Bob, []);
        var departed = source.Ref;
        game.Services.Effects.Register(ColorEffects.SetColors(source, Selector.Source, [ManaColor.Red]));
        game.Leave(source, ZoneType.Exile);
        game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield);
        var oldSource = DamageSourceInfo.Of(source, departed);
        oldSource.Should().NotBeNull();
        game.Services.Replacements.Apply(DamageFunnel.IntentFor(card, 1, source, combat: false, oldSource)!)
            .Should().BeNull("the source that left was red");
        DamageFunnel.Deal(card, 1, source, bus: game.Services.Replacements).Should().Be(1);
    }

    [Fact]
    [ProvesFamily(FamilyId, Scenario.Replacement)]
    public async Task UnpreventableDamageStillHitsWithoutAllowingTargetingOrBlocking()
    {
        using var game = Table.New();
        var card = Table.Of(game).Put("Aven Smokeweaver");
        var source = Source(game, game.Bob, [ManaColor.Green, ManaColor.Red], flying: true);
        DamageFunnel.Deal(card, 1, source, bus: game.Services.Replacements).Should().Be(0);
        var nonmatching = Source(game, game.Bob, [ManaColor.Blue, ManaColor.Green], flying: true);
        DamageFunnel.Deal(card, 1, nonmatching, bus: game.Services.Replacements).Should().Be(1);
        DamageFunnel.DamageCantBePreventedThisTurn(game.Services.Replacements);
        DamageFunnel.Deal(card, 1, source, bus: game.Services.Replacements).Should().Be(1);
        CheckBlock(game, card, source, mayBlock: false);
        await CheckTargetingOffer(game, game.Bob, card, ManaColor.Red);
    }

    [Theory]
    [InlineData("black;red", "red")]
    [InlineData("flying;red", "red")]
    [InlineData("first strike;red", "red")]
    public async Task RemovingAQualityOrSiblingKeywordLosesEvidence(string expected, string mutation)
    {
        var original = new LineReading(Family.Name, expected);
        var changed = new LineReading(Family.Name, mutation);
        var proof = ProofRunner.For(new IntrinsicColorProtectionProof());
        await proof.Baseline(original);
        await proof.Baseline(changed);
        (await proof.Kills(original, changed)).Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APrintedProtectionCardIsAdmittedAndCastThroughCommander(int seats)
    {
        const string name = "Blood Knight";
        const string commander = "Lathliss, Dragon Queen";
        var repo = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([name], repo, seats).Should().BeEmpty();
        DeckCheck.Problems([new(commander, 1, IsCommander: true), new(name, 1), new("Mountain", 98)], [],
            GameFormat.Commander, repo, seats).Should().BeEmpty();

        using var game = Table.New(atLeast: seats, commanders: [[commander], ["Ghalta, Primal Hunger"],
            ["Tasigur, the Golden Fang"], ["Aurelia, the Warleader"]]);
        var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "{R}{R}");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        var source = Source(game, game.Bob, [ManaColor.White]);
        card.Zone.Should().Be(ZoneType.Battlefield);
        CombatAbilities.HasFirstStrike(card).Should().BeTrue();
        DamageFunnel.Deal(card, 1, source, bus: game.Services.Replacements).Should().Be(0);
    }

    [Theory]
    [InlineData("Aven Smokeweaver", "flying")]
    [InlineData("Blood Knight", "first strike")]
    public Task ACompanionKeywordStillPlaysItsOwnCombatRules(string name, string keyword) => PlayCompanion(name, keyword);

    private static Task PlayCompanion(string name, string keyword) =>
        CombatKeywordLinesInAGameTests.Plays(
            new CombatKeywordLinesInAGameTests.CombatSubject(name, Variant.Plain, word => word == keyword, CanBlock: true),
            keyword);

    [Fact]
    public async Task AnAuraFallsOffWhenItsCurrentColorMatchesAndProtectionCanBeSuppressed()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var card = Table.Of(game).Put("Aven Smokeweaver");
        game.SetTurn(game.Bob);
        var aura = (Permanent)await ScenarioKit.Cast(game, game.Bob, "Pacifism", "1W", card);
        await game.ResolveAsync();
        aura.AttachedTo.Should().BeSameAs(card);

        game.Services.Effects.Register(ColorEffects.SetColors(aura, Selector.Source, [ManaColor.Red]));
        CheckAttachments(game);
        aura.Zone.Should().Be(ZoneType.Graveyard, "the attached Aura now shares the protected color (CR 702.16c, 704.5m)");

        var source = Source(game, game.Bob, [ManaColor.Red]);
        DamageFunnel.Deal(card, 1, source, bus: game.Services.Replacements).Should().Be(0);
        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(card));
        DamageFunnel.Deal(card, 1, source, bus: game.Services.Replacements).Should().Be(1);
        (await game.CastAsync(game.Bob, TargetingSpell(game, game.Bob, ManaColor.Red), card)).Should().BeTrue();
        await game.ResolveAsync();
        await game.RunTurnAsync(game.Bob);
        DamageFunnel.Deal(card, 1, source, bus: game.Services.Replacements).Should().Be(0);
    }

    internal static ManaColor[] Colors(string parameters) => parameters.Split(';').Select(word => word switch
    {
        "white" => ManaColor.White, "blue" => ManaColor.Blue, "black" => ManaColor.Black,
        "red" => ManaColor.Red, "green" => ManaColor.Green, _ => ManaColor.Generic,
    }).Where(color => color != ManaColor.Generic).ToArray();

    internal static Permanent Source(TestGame game, Player player, IEnumerable<ManaColor> colors, bool flying = false,
        Permanent? blocking = null)
    {
        var source = CardDefinition.Creature("Protection source", "{0}", 1, 4);
        foreach (var color in colors) source.WithColorIndicator(color);
        if (flying) source.WithKeyword("Flying");
        if (blocking is not null && CombatAbilities.HasShadow(blocking)) source.WithKeyword("Shadow");
        if (blocking is not null && CombatAbilities.HasHorsemanship(blocking)) source.WithKeyword("Horsemanship");
        return game.Place(player, (Permanent)DefinitionBuild.Build(source.Build(), player));
    }

    private static async Task CheckTargetingOffer(TestGame game, Player caster, Permanent card, ManaColor color)
    {
        var legal = Source(game, caster, []);
        var script = game.Script(caster);
        var previous = script.OtherTargets;
        var asked = false;
        script.OtherTargets = request =>
        {
            asked = true;
            request.LegalCandidates.Should().Contain(legal).And.NotContain(card,
                $"a {color} spell cannot target the protected creature");
            return [legal];
        };
        try
        {
            (await game.CastAsync(caster, TargetingSpell(game, caster, color))).Should().BeTrue();
            asked.Should().BeTrue("the cast offered a real target choice");
            await game.ResolveAsync();
        }
        finally
        {
            script.OtherTargets = previous;
        }
    }

    private static Card TargetingSpell(TestGame game, Player player, ManaColor? color)
    {
        var spell = CardDefinition.Instant("Targeting witness", "{0}");
        if (color is { } value) spell.WithColorIndicator(value);
        spell.WithSpell(new SpellDef(Seq.Of(TargetSpec.CreaturePermanent), new EffectDef.ModifyPt(new Affected.Target(0),
            new QuantityDef.Fixed(0), new QuantityDef.Fixed(1), DurationDef.UntilEndOfTurn)));
        return game.Place(player, (Card)DefinitionBuild.Build(spell.Build(), player), ZoneType.Hand);
    }

    private static Permanent Equipment(TestGame game, Player player, ManaColor? color)
    {
        var attachment = CardDefinition.Artifact("Attachment witness", "{0}").WithSubtypes(CardSubtype.Equipment);
        if (color is { } value) attachment.WithColorIndicator(value);
        return game.Place(player, (Permanent)DefinitionBuild.Build(attachment.Build(), player));
    }

    private static void CheckAttachments(TestGame game) =>
        game.Services.StateBasedActions.CheckStateBasedActions(game.Players, game.Players
            .SelectMany(player => player.Zones.Battlefield.GetCards()).ToList());

    private static void CheckBlock(TestGame game, Permanent card, Permanent blocker, bool mayBlock)
    {
        var offered = CombatDeclarationRules.LegalBlocks([card], [blocker], game.Services.Effects);
        offered.GetValueOrDefault(blocker, []).Contains(card).Should().Be(mayBlock);
        var plan = new BlockPlan([new(blocker, card)]);
        var request = new BlockRequest(blocker.Controller!, [card], [blocker], game.Services.Effects);
        (request.Check(plan) is null).Should().Be(mayBlock, "the declaration checks the protection too");
    }
}
