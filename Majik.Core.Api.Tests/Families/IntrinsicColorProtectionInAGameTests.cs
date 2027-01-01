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
        foreach (var (_, quality) in IntrinsicColorProtectionInAGameTests.Qualities(node.Parameters))
            DamageFunnel.Deal(card, 1, IntrinsicColorProtectionInAGameTests.Witness(scene.Game, scene.Game.Bob, quality)).Should().Be(0);
        DamageFunnel.Deal(card, 1, IntrinsicColorProtectionInAGameTests.Neutral(scene.Game, scene.Game.Bob,
            IntrinsicColorProtectionInAGameTests.Qualities(node.Parameters))).Should().Be(1);

        var keywords = StateSnapshotter.KeywordsWithOrigins(card, viewer: null);
        foreach (var keyword in IntrinsicColorProtectionInAGameTests.Keywords(node.Parameters))
            keywords.Enforced.Should().Contain(Capitalised(keyword));
    }

    private static string Capitalised(string word) => char.ToUpperInvariant(word[0]) + word[1..];

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var words = node.Parameters.Split(';');
        var colors = new[] { "white", "blue", "black", "red", "green" };
        var other = colors.FirstOrDefault(color => !words.Contains(color));
        for (var i = 0; i < words.Length; i++)
        {
            var quality = !CombatKeywordFamily.Keywords.Contains(words[i]);
            if (quality && other is not null)
                yield return node with { Parameters = string.Join(';', words.Take(i).Append(other).Concat(words.Skip(i + 1))) };
            yield return node with { Parameters = string.Join(';', words.Where((_, index) => index != i)) };
        }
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

        // The keywords of a joined line ("Flying, protection from red") are part of the line. Against
        // protection from creatures no creature blocks it, so flying shows when the card itself blocks.
        // Against protection from artifacts the colorless blockers would be refused for that, so two green or
        // white creatures block instead.
        var types = lines.SelectMany(line => Qualities(line.Parameters)).Select(item => item.Quality)
            .OfType<ProtectionQuality.OfCardType>().Select(quality => quality.Type).ToHashSet();
        foreach (var keyword in lines.SelectMany(line => Keywords(line.Parameters)).Distinct())
            if (keyword != "flying") await PlayCompanion(name, keyword);
            else if (types.Contains(CardType.Artifact))
                await CombatKeywordLinesInAGameTests.FliesPastColorless(name, "Grizzly Bears", "Suntail Hawk");
            else if (types.Contains(CardType.Creature)) BlocksAFlier(name);
            else await CombatKeywordLinesInAGameTests.FliesPastColorless(name);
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
        var printed = PrintedLines.Of(row).Select(line => Family.Read(row, line)).OfType<LineReading>().ToArray();
        var qualities = printed.SelectMany(line => Qualities(line.Parameters)).ToArray();

        await PlayQualities(game, table, card, qualities);
        var keywords = StateSnapshotter.KeywordsWithOrigins(card, viewer: null);
        foreach (var (text, _) in qualities)
        {
            var marker = $"Protection from {text}";
            keywords.Enforced.Should().Contain(marker);
            keywords.Unproven.Should().NotContain(marker);
            KeywordEnforcement.EnforcedBy(card, marker).Should().Be(KeywordEnforcement.ProtectionRule);
        }

        var textFactory = new ScryfallCardFactory(EmbeddedCardRepository.Shared, effects: game.Services.Effects);
        var textBuilt = textFactory.Create(name, table.You);
        textBuilt.Abilities.OfType<ProtectionAbility>()
            .SelectMany(ability => ability.Qualities).Should().BeEquivalentTo(qualities.Select(item => item.Quality));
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
        var qualities = PrintedLines.Of(row).Select(line => Family.Read(row, line)).OfType<LineReading>()
            .SelectMany(line => Qualities(line.Parameters)).ToArray();
        if (omit)
        {
            // The marker alone is insufficient to protect the permanent.
            foreach (var ability in card.Abilities.OfType<ProtectionAbility>().ToArray()) card.RemoveAbility(ability);
        }

        await PlayQualities(game, table, card, qualities);
    }

    private static async Task PlayQualities(TestGame game, Table table, Permanent card,
        IReadOnlyList<(string Text, ProtectionQuality Quality)> qualities)
    {
        qualities.Should().NotBeEmpty();
        card.Controller.Should().BeSameAs(table.You);
        // A card's trigger on the red spells these games cast is its other line's proof.
        game.Services.Triggers.AddAbilitySuppression(card, ability => ability is TriggeredAbility
            { Program: TriggerProgram.FrameProgram { Frame.When: TriggerDef.SpellCast } });
        // This board isolates protection from any other printed prevention on the same creature.
        var bus = game.Services.Replacements;
        foreach (var effect in bus.Registered<DamageIntent>().OfType<FaceReplacement<DamageIntent>>())
            if (ReferenceEquals(effect.Source, card) && effect.Inner is CounterDamagePrevention)
                bus.UnregisterAny(effect);
        var before = Snapshot.Of(game);
        foreach (var (_, quality) in qualities.DistinctBy(item => item.Quality))
        {
            // A permanent with the quality: it can't block the card, deal damage to it, or target it with an ability.
            if (CanBeACreature(quality))
            {
                var blocker = Witness(game, table.Foe, quality, flying: true, blocking: card);
                CheckBlock(game, card, blocker, mayBlock: false);
                DamageFunnel.Deal(card, 1, blocker, bus: game.Services.Replacements).Should().Be(0);
            }
            else
                DamageFunnel.Deal(card, 1, Witness(game, table.Foe, quality), bus: game.Services.Replacements).Should().Be(0);

            // A spell with the quality can't target it.
            if (CanBeASpell(quality)) await CheckTargetingOffer(game, table.Foe, card, quality);

            // An attachment with the quality falls off.
            if (CanBeAnAttachment(quality))
            {
                var equipment = Equipment(game, table.Foe, quality);
                equipment.AttachTo(card);
                CheckAttachments(game);
                equipment.AttachedTo.Should().BeNull($"an Equipment with {quality} falls off (CR 702.16d, 704.5n)");
                equipment.Zone.Should().Be(ZoneType.Battlefield);
            }
        }

        // Against protection from creatures no creature is neutral: an artifact deals the damage and nothing blocks.
        var neutral = Neutral(game, table.Foe, qualities, flying: true, blocking: card);
        if (neutral.HasType(CardType.Creature)) CheckBlock(game, card, neutral, mayBlock: true);
        // Against protection from artifacts no Equipment is neutral (CR 702.16c-d).
        if (qualities.All(item => item.Quality is not ProtectionQuality.OfCardType { Type: CardType.Artifact }))
        {
            var neutralEquipment = Equipment(game, table.Foe, null);
            neutralEquipment.AttachTo(card);
            CheckAttachments(game);
            neutralEquipment.AttachedTo.Should().BeSameAs(card);
        }
        if (qualities.All(item => item.Quality is not ProtectionQuality.OfCardType { Type: CardType.Instant }))
        {
            (await game.CastAsync(table.Foe, TargetingSpell(game, table.Foe, (ProtectionQuality?)null), card)).Should().BeTrue();
            await game.ResolveAsync();
        }
        DamageFunnel.Deal(card, 1, neutral, bus: game.Services.Replacements).Should().Be(1);
        if (table.Variant == Variant.ThreeSeats) ScenarioKit.Unchanged(before, Snapshot.Of(game), 1);
    }

    private static bool CanBeACreature(ProtectionQuality quality) => quality is not (ProtectionQuality.SpellsOnly
        or ProtectionQuality.OfCardType { Type: CardType.Instant or CardType.Sorcery or CardType.Planeswalker });

    private static bool CanBeASpell(ProtectionQuality quality) => quality is not (ProtectionQuality.CreaturesWithoutSubtype
        or ProtectionQuality.OfCardType { Type: CardType.Creature or CardType.Land });

    private static bool CanBeAnAttachment(ProtectionQuality quality) => quality is ProtectionQuality.OfColor
        or ProtectionQuality.Multicolored or ProtectionQuality.Monocolored or ProtectionQuality.ManaValueAtLeast
        or ProtectionQuality.OfSupertype or ProtectionQuality.OfCardType { Type: CardType.Artifact };

    // The characteristics that give an object the quality, on any builder.
    private static CardDefinitionBuilder Marked(CardDefinitionBuilder builder, ProtectionQuality? quality) => quality switch
    {
        null => builder,
        ProtectionQuality.OfColor(var color) => builder.WithColorIndicator(color),
        // Not white, so protection from white does not pass for protection from multicolored.
        ProtectionQuality.Multicolored => builder.WithColorIndicator(ManaColor.Blue).WithColorIndicator(ManaColor.Black),
        ProtectionQuality.Monocolored => builder.WithColorIndicator(ManaColor.Green),
        ProtectionQuality.OfCardType(var type) => builder.WithType(type),
        ProtectionQuality.OfSubtype(var subtype) => builder.WithSubtype(subtype),
        ProtectionQuality.OfSupertype(var supertype) => builder.WithSupertype(supertype),
        ProtectionQuality.CreaturesWithoutSubtype or ProtectionQuality.ManaValueAtLeast or ProtectionQuality.SpellsOnly => builder,
        _ => throw new NotSupportedException($"No witness for {quality}."),
    };

    private static string CostOf(ProtectionQuality? quality) =>
        quality is ProtectionQuality.ManaValueAtLeast(var value) ? $"{{{value}}}" : "{0}";

    internal static Permanent Witness(TestGame game, Player player, ProtectionQuality quality, bool flying = false,
        Permanent? blocking = null)
    {
        if (!CanBeACreature(quality))
        {
            var card = Marked(quality is ProtectionQuality.OfCardType { Type: CardType.Planeswalker }
                ? CardDefinition.Planeswalker("Protection walker", "{0}", 3)
                : CardDefinition.Creature("Protection source", CostOf(quality), 1, 4), quality);
            return game.Place(player, (Permanent)DefinitionBuild.Build(card.Build(), player));
        }
        return Creature(game, player, Marked(CardDefinition.Creature("Protection source", CostOf(quality), 1, 4), quality),
            flying, blocking);
    }

    // A creature that has none of the qualities: colorless, costs nothing and, against "non-X creatures", is an X.
    internal static Permanent Neutral(TestGame game, Player player,
        IReadOnlyList<(string Text, ProtectionQuality Quality)> qualities, bool flying = false, Permanent? blocking = null)
    {
        if (qualities.Any(item => item.Quality is ProtectionQuality.OfCardType { Type: CardType.Creature }))
            return game.Place(player, (Permanent)DefinitionBuild.Build(
                CardDefinition.Artifact("Neutral source", "{0}").Build(), player));
        var card = CardDefinition.Creature("Neutral source", "{0}", 1, 4);
        foreach (var (_, quality) in qualities)
            if (quality is ProtectionQuality.CreaturesWithoutSubtype(var subtype)) card.WithSubtype(subtype);
        return Creature(game, player, card, flying, blocking);
    }

    private static Permanent Creature(TestGame game, Player player, CardDefinitionBuilder card, bool flying, Permanent? blocking)
    {
        if (flying) card.WithKeyword("Flying");
        if (blocking is not null && CombatAbilities.HasShadow(blocking)) card.WithKeyword("Shadow");
        if (blocking is not null && CombatAbilities.HasHorsemanship(blocking)) card.WithKeyword("Horsemanship");
        return game.Place(player, (Permanent)DefinitionBuild.Build(card.Build(), player));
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

    // Every printed keyword of the card frames the game: a first striker that also flies is blocked by fliers.
    private static Task PlayCompanion(string name, string keyword) => CombatKeywordLinesInAGameTests.Plays(name, keyword);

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

    internal static IReadOnlyList<(string Text, ProtectionQuality Quality)> Qualities(string parameters) =>
        [.. parameters.Split(';').Where(word => !CombatKeywordFamily.Keywords.Contains(word))
            .Select(word => (word, ProtectionQuality.ParseOne(word)))];

    internal static IEnumerable<string> Keywords(string parameters) =>
        parameters.Split(';').Where(CombatKeywordFamily.Keywords.Contains);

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

    private static Task CheckTargetingOffer(TestGame game, Player caster, Permanent card, ManaColor color) =>
        CheckTargetingOffer(game, caster, card, new ProtectionQuality.OfColor(color));

    private static async Task CheckTargetingOffer(TestGame game, Player caster, Permanent card, ProtectionQuality quality)
    {
        var legal = Source(game, caster, []);
        var script = game.Script(caster);
        var previous = script.OtherTargets;
        var asked = false;
        script.OtherTargets = request =>
        {
            asked = true;
            request.LegalCandidates.Should().Contain(legal).And.NotContain(card,
                $"a spell with {quality} cannot target the protected creature");
            return [legal];
        };
        // A spell with a mana value is paid for.
        if (quality is ProtectionQuality.ManaValueAtLeast(var value))
            game.AddMana(caster, string.Concat(Enumerable.Repeat("{C}", value)));
        try
        {
            (await game.CastAsync(caster, TargetingSpell(game, caster, quality))).Should().BeTrue();
            asked.Should().BeTrue("the cast offered a real target choice");
            await game.ResolveAsync();
        }
        finally
        {
            script.OtherTargets = previous;
        }
    }

    private static Card TargetingSpell(TestGame game, Player player, ManaColor? color) =>
        TargetingSpell(game, player, color is { } value ? new ProtectionQuality.OfColor(value) : (ProtectionQuality?)null);

    private static Card TargetingSpell(TestGame game, Player player, ProtectionQuality? quality)
    {
        // Sorcery timing has no place here: the spell is cast as an instant and carries the quality.
        var spell = Marked(CardDefinition.Instant("Targeting witness", CostOf(quality)),
            quality is ProtectionQuality.OfCardType { Type: CardType.Instant } ? null : quality);
        spell.WithSpell(new SpellDef(Seq.Of(TargetSpec.CreaturePermanent), new EffectDef.ModifyPt(new Affected.Target(0),
            new QuantityDef.Fixed(0), new QuantityDef.Fixed(1), DurationDef.UntilEndOfTurn)));
        return game.Place(player, (Card)DefinitionBuild.Build(spell.Build(), player), ZoneType.Hand);
    }

    private static Permanent Equipment(TestGame game, Player player, ProtectionQuality? quality)
    {
        var attachment = Marked(CardDefinition.Artifact("Attachment witness", CostOf(quality)),
            quality is ProtectionQuality.OfCardType { Type: CardType.Artifact } ? null : quality)
            .WithSubtypes(CardSubtype.Equipment);
        return game.Place(player, (Permanent)DefinitionBuild.Build(attachment.Build(), player));
    }

    private static void CheckAttachments(TestGame game) =>
        game.Services.StateBasedActions.CheckStateBasedActions(game.Players, game.Players
            .SelectMany(player => player.Zones.Battlefield.GetCards()).ToList());

    // CR 702.9c. Only a creature with flying or reach blocks one with flying; protection limits no block by its bearer.
    private static void BlocksAFlier(string name)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var table = Table.Of(game);
        CheckBlock(game, (Permanent)game.Place(table.Foe, "Suntail Hawk"), table.Put(name), mayBlock: true);
    }

    private static void CheckBlock(TestGame game, Permanent card, Permanent blocker, bool mayBlock)
    {
        var offered = CombatDeclarationRules.LegalBlocks([card], [blocker], game.Services.Effects);
        offered.GetValueOrDefault(blocker, []).Contains(card).Should().Be(mayBlock);
        var plan = new BlockPlan([new(blocker, card)]);
        var request = new BlockRequest(blocker.Controller!, [card], [blocker], game.Services.Effects);
        (request.Check(plan) is null).Should().Be(mayBlock, "the declaration checks the protection too");
    }
}
