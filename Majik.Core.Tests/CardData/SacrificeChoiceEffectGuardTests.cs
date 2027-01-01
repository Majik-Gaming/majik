using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.SpellTemplates;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tests.CardText;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Guard for the class "[player] sacrifices a / an / another [kind]" as an
/// instruction (CR 701.21a; #3873, #3926): the sacrificing player chooses which
/// permanent of the kind they control, whoever owns it, through the one shared
/// choice or the shared resolution payment picker.
/// <list type="bullet">
/// <item>The inventory is read from the card data: every implemented card whose
/// text tells a player to sacrifice a permanent of a kind, outside a cost (an
/// activated ability's cost before the colon, "As an additional cost", an
/// alternative or flashback cost) and outside a trigger condition ("Whenever
/// you sacrifice …").</item>
/// <item>A generated definition carries an instruction whose effect uses
/// the shared choice. For other cards the code (its factory, and for a spell
/// bound from its text the template that binds it) calls
/// the shared sacrifice choice directly or through the helper it delegates to,
/// including an optional payment through <c>ResolutionPayment</c> or a printed frame installed by the factory;
/// or the card is on the shrink-only
/// <see cref="NotThroughTheChoice"/> list with its item.</item>
/// </list>
/// </summary>
[Trait("Category", "Guard")]
public sealed class SacrificeChoiceEffectGuardTests
{
    private static readonly EmbeddedCardRepository Repo = new();

    /// <summary>Cards whose sacrifice instruction does not go through the
    /// shared choice, with the item that converts them. Shrink-only.</summary>
    private static readonly Dictionary<string, string> NotThroughTheChoice = new(StringComparer.Ordinal)
    {
        ["Archon of Cruelty"] = "#4063: asks a battlefield pick (FromBattlefieldAsync) over SacrificeChoice.Eligible, not the shared prompt",
        ["Diabolic Edict"] = "#4063: asks a battlefield pick (FromBattlefieldAsync) over SacrificeChoice.Eligible, not the shared prompt",
        ["Phyrexian Obliterator"] = "#4063: sacrifices N permanents; the shared choice picks one",
        ["Plaguecrafter"] = "#4063: asks a battlefield pick (FromBattlefieldAsync) over SacrificeChoice.Eligible, not the shared prompt",
        ["Priest of Forgotten Gods"] = "#4063: asks a battlefield pick (FromBattlefieldAsync) over SacrificeChoice.Eligible, not the shared prompt",
        ["Sudden Edict"] = "#4063: asks a battlefield pick (FromBattlefieldAsync) over SacrificeChoice.Eligible, not the shared prompt",
        ["The Huntsman's Redemption"] = "#4063: pays a sacrifice cost object as the effect; asks nothing",
        // Highway Robbery, Kaya's Guile and Liliana's Triumph left with #4156:
        // bound in part (PartialTemplateBinds), they are not playable, so not
        // implemented; #4063 still converts them.
    };

    private static readonly Regex Verb = new(
        @"\bsacrifices?\s+(?:a|an|another|one|two|three|four|that many|x)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex NotAnInstruction = new(
        @"as an additional cost|rather than pay|flashback|casualty|escape|bargain|ward\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The first sentence of <paramref name="oracle"/> that tells a
    /// player to sacrifice a permanent of a kind, or null.</summary>
    internal static string? Instruction(string? oracle)
    {
        if (string.IsNullOrEmpty(oracle)) return null;
        foreach (var sentence in Regex.Split(oracle.Replace("\r", ""), @"(?<=[.!])\s+|\n"))
        {
            if (NotAnInstruction.IsMatch(sentence)) continue;
            foreach (Match m in Verb.Matches(sentence))
            {
                var before = sentence[..m.Index].ToLowerInvariant();
                // A cost: the sacrifice comes before the ability's colon.
                if (!before.Contains(':') && sentence[(m.Index + m.Length)..].Contains(':')) continue;
                // A trigger condition: "When(ever) [a player] sacrifices …,".
                var when = Regex.Matches(before, @"\bwhen(?:ever)?\b").LastOrDefault();
                if (when is not null && !before[when.Index..].Contains(',')) continue;
                return sentence.Trim();
            }
        }
        return null;
    }

    public static IEnumerable<object[]> Inventory() =>
        Repo.SearchWithRules()
            .Where(e => Instruction(e.OracleText) is not null)
            .Select(e => e.Name)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(n => n, StringComparer.Ordinal)
            .Select(n => new object[] { n });

    [Fact]
    public void TheInventory_FindsTheKnownCards_AndSkipsCostsAndTriggers()
    {
        var names = Inventory().Select(r => (string)r[0]).ToList();
        names.Should().Contain(new[]
        {
            "Tribute to Hunger", "Diabolic Edict", "Smallpox", "Witherbloom Charm", "Birthing Ritual",
            "Springbloom Druid", "Liliana of the Veil", "Plaguecrafter", "Sheoldred, Whispering One",
        });
        names.Should().NotContain(new[] { "Mayhem Devil", "Yawgmoth, Thran Physician", "Lava Dart", "Village Rites" },
            "a trigger condition and a cost are not instructions");
        NotThroughTheChoice.Keys.Should().BeSubsetOf(names, "the list is shrink-only");
    }

    [Theory]
    [MemberData(nameof(Inventory))]
    public void EveryCardThatSaysSacrifice_ChoosesThroughTheSharedChoice_OrIsListed(string name)
    {
        if (GeneratedCardInventory.Contains(name))
        {
            var definition = NamedCardFactory.RequireDefinition(name);
            var row = Repo.GetByName(name)!;
            var instruction = Instruction(row.OracleText)!;
            var family = new OptionalCastPriceFamily();
            var kicker = new KickerKeywordFamily();
            var problem = kicker.Read(row, instruction) is { } kick && kicker.Define(kick) is [KickerDef printedKicker]
                ? MissingKickerPriceChoice(definition, printedKicker)
                : family.Read(row, instruction) is { } reading
                && family.Define(reading) is [OptionalCastPriceDef printed]
                ? MissingCastPriceChoice(definition, printed)
                : instruction.StartsWith("(To forage,", StringComparison.Ordinal) && HasForageSacrifice(definition)
                    ? null : MissingChoice(definition);
            problem.Should().BeNull($"{name}: '{instruction}' requires a shared sacrifice choice (CR 701.21a)");
            NotThroughTheChoice.Should().NotContainKey(name);
            return;
        }

        var files = ImplementingFiles(name);
        var silent = files.Where(f => !GoesThroughTheChoice(f, new HashSet<string>(StringComparer.OrdinalIgnoreCase))).ToList();
        if (silent.Exists(UsesPrintedFrame))
        {
            using var game = new TestGame();
            if (HasSharedChoiceFrame(game.Game.CreateCard(game.Alice, name)))
                silent.RemoveAll(UsesPrintedFrame);
        }

        if (NotThroughTheChoice.ContainsKey(name))
        {
            (files.Count == 0 || silent.Count > 0).Should().BeTrue(
                $"{name} now goes through the shared sacrifice choice: remove it from the list");
            return;
        }
        files.Should().NotBeEmpty($"{name}'s instruction '{Instruction(Repo.GetByName(name)!.OracleText)}' is implemented somewhere");
        silent.Select(Path.GetFileName).Should().BeEmpty(
            $"{name}: '{Instruction(Repo.GetByName(name)!.OracleText)}' is a choice of the sacrificing player made through the shared sacrifice choice or resolution payment picker (CR 701.21a), or is listed with its item");
    }

    [Fact]
    public void ADecodedActivationCostCannotStandInForThePrintedSacrificeEffect()
    {
        var generated = DefinitionGenerator.Generate(Repo.GetByName("Dire Fleet Warmonger")!).Card!;
        var wrong = CardDefinition.Creature(generated.Card, "1BR", 3, 3)
            .WithAbility(new ActivatedAbilityDef(
                Seq.Of<CostDef>(new CostDef.Sacrifice(ObjectFilter.Is(CardType.Creature), 1, "a creature")),
                default, new EffectDef.Draw(new QuantityDef.Fixed(1)), TimingDef.AnyTime))
            .Build();

        CardDefinition Decode(CardDefinition definition) => DefinitionText.Read(
            DefinitionText.Write(generated.ClassName, definition), generated.ClassName, definition.Name);

        MissingChoice(Decode(generated.Definition)).Should().BeNull();
        MissingChoice(Decode(wrong)).Should().Contain("no sacrifice instruction");
    }

    [Fact]
    public void ADecodedManaUpkeepCannotStandInForThePrintedSacrificePrice()
    {
        var generated = DefinitionGenerator.Generate(Repo.GetByName("Phyrexian Soulgorger")!).Card!;
        var wrong = CardDefinition.Creature(generated.Card, "{3}", 8, 8)
            .WithAbility(Majik.Core.Keywords.CumulativeUpkeepFactory.Frame(
                new EffectDef.CumulativeUpkeep(Seq.Of<CostDef>(new CostDef.Mana("{2}")))))
            .Build();

        CardDefinition Decode(CardDefinition definition) => DefinitionText.Read(
            DefinitionText.Write(generated.ClassName, definition), generated.ClassName, definition.Name);

        MissingChoice(Decode(generated.Definition)).Should().BeNull();
        MissingChoice(Decode(wrong)).Should().Be("no sacrifice instruction in the definition");
    }

    [Fact]
    public void ADecodedLoyaltyAbilityNeedsTheSharedSacrificeChoice()
    {
        var generated = DefinitionGenerator.Generate(Repo.GetByName("Grist, the Hunger Tide")!).Card!;
        var withoutSacrifice = CardDefinition.Planeswalker(generated.Card, "{1}{B}{G}", 3)
            .WithAbility(new LoyaltyAbilityDef(-2, default, new EffectDef.Draw(new QuantityDef.Fixed(1))))
            .Build();
        CardDefinition Decode(CardDefinition definition) => DefinitionText.Read(
            DefinitionText.Write(generated.ClassName, definition), generated.ClassName, definition.Name);

        MissingChoice(Decode(generated.Definition)).Should().BeNull();
        MissingChoice(Decode(withoutSacrifice)).Should().Be("no sacrifice instruction in the definition");
    }

    [Fact]
    public void AFactoryFrameWithoutASacrificeCannotSatisfyTheChoiceGuard()
    {
        using var game = new TestGame();
        var definition = CardDefinition.Creature("Trigger witness", "", 1, 1)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.Draw(new QuantityDef.Fixed(1))))
            .Build();
        var card = DefinitionBuild.Build(definition, game.Alice);

        Assert.IsAssignableFrom<TriggerProgram.FrameProgram>(Assert.Single(card.Abilities.OfType<TriggeredAbility>()).Program);
        HasSharedChoiceFrame(card).Should().BeFalse();
    }

    private static bool UsesPrintedFrame(string file) =>
        CodeOf(file).Contains("TriggeredLineFamily.PrintedFrame(", StringComparison.Ordinal);

    // Read the frame installed on the card. Merely calling PrintedFrame in a factory does not prove its effect.
    private static bool HasSharedChoiceFrame(ICard card) =>
        card.Abilities.OfType<TriggeredAbility>().Any(ability =>
            ability.Program is TriggerProgram.FrameProgram { Frame: var frame } && MissingChoice(frame) is null);

    private static bool HasForageSacrifice(IDefinitionData definition) =>
        StoredDefinitionRecords.OfType<CastWayDef>(definition)
            .SelectMany(way => way.Costs).Any(ForagesThroughSharedChoice);

    private static bool ForagesThroughSharedChoice(CostDef cost) => cost switch
    {
        CostDef.Forage forage => forage.AsAdditionalCost() is OneOfAdditionalCost payment
            && payment.Options.Any(option => option is ISacrificeChoiceCost),
        CostDef.CastChoice choice => choice.Options.Any(ForagesThroughSharedChoice),
        _ => false,
    };

    private static string? MissingKickerPriceChoice(IDefinitionData definition, KickerDef printed) =>
        StoredDefinitionRecords.OfType<KickerDef>(definition).Any(price => price == printed
            && price.Costs.OfType<CostDef.Sacrifice>().Any(cost => cost.AsAdditionalCost() is ISacrificeChoiceCost))
            ? null : "the kicker has no matching cost on the shared sacrifice choice path";

    private static string? MissingCastPriceChoice(IDefinitionData definition, OptionalCastPriceDef printed)
    {
        var price = StoredDefinitionRecords.OfType<OptionalCastPriceDef>(definition).SingleOrDefault();
        return price is not null && price == printed && price.Costs.OfType<CostDef.Sacrifice>()
            .Any(cost => cost.AsAdditionalCost() is ISacrificeChoiceCost)
            ? null : "the optional cast price has no matching cost on the shared sacrifice choice path";
    }

    private static string? MissingChoice(IDefinitionData definition)
    {
        var routes = StoredDefinitionRecords.OfType<EffectDef>(definition).Where(effect =>
            effect is EffectDef.MayPay { Price: CostDef.Sacrifice } or EffectDef.OpponentsSacrifice or EffectDef.SacrificeOne
                or EffectDef.PlayerSacrifices
            || effect is EffectDef.CumulativeUpkeep upkeep && upkeep.Price.Any(cost => cost is CostDef.Sacrifice))
            .Select(effect => effect.GetType().Name).Distinct(StringComparer.Ordinal).ToArray();
        if (routes.Length == 0) return "no sacrifice instruction in the definition";
        foreach (var route in routes)
            if (FileDeclaring(route) is not { } path || !GoesThroughTheChoice(path, new(StringComparer.OrdinalIgnoreCase)))
                return $"{route} does not use the shared sacrifice choice or resolution payment picker";
        return null;
    }

    // ----- Where a card is implemented -----

    private static readonly Lazy<IReadOnlyList<string>> CoreFiles = new(() =>
    {
        var root = RepoRoot();
        return Directory.GetFiles(Path.Combine(root, "Majik.Core"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();
    });

    private static readonly Dictionary<string, string> Code = new(StringComparer.OrdinalIgnoreCase);

    private static string CodeOf(string file)
    {
        lock (Code)
        {
            if (!Code.TryGetValue(file, out var code))
                Code[file] = code = StripComments(File.ReadAllText(file));
            return code;
        }
    }

    /// <summary>The card's own definition or factory (the file that names it), and for an
    /// instant or sorcery a game binds from its text, the template that binds
    /// it.</summary>
    private static IReadOnlyList<string> ImplementingFiles(string name)
    {
        var quoted = "\"" + name.Replace("\"", "\\\"") + "\"";
        var files = CoreFiles.Value
            .Where(f => CodeOf(f) is var c
                && (Regex.IsMatch(c, @"CardName\s*=\s*" + Regex.Escape(quoted)) || c.Contains("[CardName(" + quoted + ")]", StringComparison.Ordinal)))
            .ToList();

        var entity = Repo.GetByName(name)!;
        if (NamedCardFactory.DeclaredDefinitionOf(name) is null && entity.TypeLine is { } type
            && (type.Contains("Instant", StringComparison.Ordinal) || type.Contains("Sorcery", StringComparison.Ordinal)))
        {
            var factory = new ScryfallCardFactory(Repo);
            var caster = new Player("Alice", 20);
            var (_, source) = factory.LookupSpellDefinitionWithSource(name, caster, o => o, card: factory.Create(name, caster));
            if (source == ScryfallCardFactory.SpellDefinitionSource.Template)
            {
                var ctx = new SpellBindContext(entity, caster, o => o, null, null);
                var template = OracleSpellBinder.Registry.OrderedTemplates.FirstOrDefault(t => t.TryBind(ctx) is not null);
                // A modal or composed spell binds each sentence through another
                // template: the one that binds the sacrifice sentence alone.
                if (template is ModalChooseOneTemplate or ClauseCompositionTemplate)
                {
                    var sentence = Instruction(entity.OracleText)!.TrimStart('•', ' ');
                    var alone = new SpellBindContext(new CardEntity
                    {
                        Name = entity.Name, ManaCost = entity.ManaCost, TypeLine = entity.TypeLine, OracleText = sentence,
                    }, caster, o => o, null, null);
                    template = OracleSpellBinder.Registry.OrderedTemplates.FirstOrDefault(t => t.TryBind(alone) is not null);
                }
                if (template is not null && FileDeclaring(template.GetType().Name) is { } templateFile)
                    files.Add(templateFile);
            }
        }
        return files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string? FileDeclaring(string typeName) =>
        CoreFiles.Value.FirstOrDefault(f => Regex.IsMatch(CodeOf(f), @"\b(?:class|record)\s+" + Regex.Escape(typeName) + @"\b"));

    /// <summary>The file calls <c>SacrificeChoice.ChooseAsync</c> (or builds
    /// the same question with <c>SacrificeChoice.Decision</c>), or a type
    /// it delegates to does (Sudden Edict is Diabolic Edict's body; an edict
    /// template calls <c>Edict.Spell</c>).</summary>
    private static bool GoesThroughTheChoice(string file, HashSet<string> visited)
    {
        if (!visited.Add(file)) return false;
        var code = CodeOf(file);
        if (code.Contains("SacrificeChoice.ChooseAsync(", StringComparison.Ordinal)) return true;
        // CR 118.3, 118.12: sacrificing as a resolution payment uses the payment's choice.
        if ((code.Contains("PaymentOffer.MayPay(", StringComparison.Ordinal)
                || code.Contains(".OfferToAvoid(", StringComparison.Ordinal))
            && (code.Contains("ResolutionPayment.TryPayAsync(", StringComparison.Ordinal)
                || code.Contains("ResolutionPayment.PayWithReceiptAsync(", StringComparison.Ordinal))) return true;
        // The same question as a decision, for several players who choose in
        // APNAP order before any of them sacrifices (CR 101.4, #4780).
        if (code.Contains("SacrificeChoice.Decision(", StringComparison.Ordinal)) return true;
        const string delegates = @"\b(?<type>[A-Z][A-Za-z0-9]*(?:Factory|Templates?|Edict))\.[A-Z]"
            + @"|\bnew EffectDef\.(?<type>[A-Z][A-Za-z0-9]*)\("
            // "Sacrifices ... of their choice" for named players is the edict's judge.
            + @"|\b(?<type>OpponentsSacrifice)\.SacrificeOfTheirChoice\(";
        foreach (Match m in Regex.Matches(code, delegates))
        {
            var target = FileDeclaring(m.Groups["type"].Value);
            if (target is null || string.Equals(target, file, StringComparison.OrdinalIgnoreCase)) continue;
            if (GoesThroughTheChoice(target, visited)) return true;
        }
        return false;
    }

    private static string StripComments(string code) =>
        Regex.Replace(code, @"//[^\n]*|/\*.*?\*/", "", RegexOptions.Singleline);

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Majik.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Majik.sln not found above the test output.");
    }
}
