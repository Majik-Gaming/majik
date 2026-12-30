using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Simulation;
using Majik.Core.Tests.CardText;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Primitives;

/// <summary>
/// #4247 — the class of payments made while a spell or ability resolves
/// (CR 118.3, 605.3a): ward ("counter it unless that player pays …",
/// CR 702.21a), "counter target spell unless its controller pays / discards",
/// "sacrifice this unless you pay / discard". Every one goes through the one
/// resolution payment (<see cref="Majik.Core.Primitives.ResolutionPayment"/>),
/// which asks the payer on their own seat whether to pay, then which
/// permanents or cards a non-mana part uses (the shared cost prompt), and
/// applies the consequence when it is not paid.
/// </summary>
[Trait("Category", "Guard")]
public sealed class ResolutionPaymentRoutingGuardTests
{
    private static readonly EmbeddedCardRepository Repo = new();

    /// <summary>Printed wording of a payment asked at resolution. "Discard two cards unless you discard a [kind] card" is
    /// none (CR 608.2d): it is one discard instruction with a choice of cards, and its cards are asked by
    /// <see cref="Majik.Core.Primitives.DiscardChoice"/>.</summary>
    private static readonly Regex PaymentWording = new(
        @"\bWard\b|(?!(?<=\bdiscards? \w+ cards )unless (?:you|they|that player) discards?\b)unless (?:that player|its controller|you|they|that spell's controller|its owner|any player|an opponent|that creature's controller|that permanent's controller)[^.]*?\b(?:pays?|discards?|sacrifices?|exiles?|reveals?|returns?|removes?|taps?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A factory that pays through the shared path.</summary>
    private static readonly Regex Routed = new(
        @"ResolutionPayment\.|PayUnlessCounterRider\s*\.|UpkeepPayUnlessConsequence\.|WardTriggerWiring\.Attach|GrantedAbility\.Ward\(|TryPay\w*Async",
        RegexOptions.CultureInvariant);

    private static readonly Regex Reminder = new(@"\([^)]*\)", RegexOptions.CultureInvariant);

    /// <summary>Implemented cards whose resolution payment does not go through
    /// the shared path, with the reason. Shrink-only.</summary>
    private static readonly Dictionary<string, string> NotRouted = new(StringComparer.Ordinal)
    {
        ["Combat Research"] = "#4271: the ward it grants is a keyword marker only",
        ["Hall of Storm Giants"] = "#4271: the animated land's ward is a keyword marker only",
        ["Lavaspur Boots"] = "#4271: the ward it grants is a keyword marker only",
        ["Static Prison"] = "pays {E}: nothing to choose; asked yes/no on the controller's own seat",
    };

    private static readonly Lazy<HashSet<string>> Inventory =
        new(() => new HashSet<string>(ImplementedWithPaymentWording(), StringComparer.Ordinal));

    public static IReadOnlyList<string> ImplementedWithPaymentWording() =>
        Repo.SearchWithRules()
            .Where(e => e.OracleText is { } o && PaymentWording.IsMatch(Reminder.Replace(o.Replace("\r", ""), "")))
            .Select(e => e.Name)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();

    [Fact]
    public void EveryImplementedResolutionPayment_GoesThroughTheSharedPath_OrIsListed()
    {
        var names = ImplementedWithPaymentWording();
        names.Should().HaveCountGreaterThan(30, "Mana Leak, Spell Pierce, ward, Reality Smasher and more");
        var sources = FactorySources();

        using var game = new TestGame();
        var notRouted = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            var routed = GeneratedCardInventory.Contains(name)
                ? DeclaresPrintedPayment(Repo.GetByName(name)!, NamedCardFactory.RequireDefinition(name))
                    && (!PrintedManaWards(name).Any() || BuildsPrintedManaWard(name, game))
                : sources.TryGetValue(name, out var code) && Routed.IsMatch(code) || BuildsPrintedManaWard(name, game);
            if (!routed) notRouted.Add(name);
        }

        notRouted.Should().BeSubsetOf(NotRouted.Keys,
            "a payment asked while a spell or ability resolves goes through ResolutionPayment (which asks the payer which permanent or card), or is listed with its reason");
        NotRouted.Keys.Should().BeSubsetOf(notRouted, "a listed card that now uses the shared path must be removed from the list");
    }

    // The keyword binder builds a ward from the printed text as well, so a definition that lost its own would still play
    // right. The definition itself has to carry each printed ward (CR 702.21a), with its cost.
    private static bool DeclaresPrintedPayment(CardEntity row, CardDefinition definition) =>
        PrintedManaWards(row).ToArray() is { Length: > 0 } wards
            ? StoredDefinitionRecords.OfType<PrintedManaWardDef>(definition).SequenceEqual(wards)
            : DeclaresResolutionPayment(definition);

    private static IEnumerable<PrintedManaWardDef> PrintedManaWards(string name) =>
        Repo.GetByName(name) is { } row ? PrintedManaWards(row) : [];

    private static IEnumerable<PrintedManaWardDef> PrintedManaWards(CardEntity row) =>
        KeywordBinder.PrintedKeywords(row).Select(PrintedManaWardDef.Read).OfType<PrintedManaWardDef>();

    // A ward a definition gives to another permanent is granted with its trigger (GrantedAbility.Ward, CR 702.21a).
    private static bool DeclaresResolutionPayment(CardDefinition definition) =>
        StoredDefinitionRecords.OfType<EffectDef>(definition).Any(effect => effect is
            EffectDef.MayPay or EffectDef.OptionalDiscardDraw or EffectDef.PayToReturnSelfFromGraveyard
            or EffectDef.PayForAdditionalCombat or EffectDef.PayAnyColoredManaForReflexiveDamage
            or EffectDef.CounterTriggeringCast { UnlessControllerDiscards: true })
        || StoredDefinitionRecords.OfType<AbilityDef>(definition).Any(ability => ability is
            AbilityDef.Keyword { Name: "Ward", Value: > 0 } or StaticWardGrantDef { Price: > 0 });

    [Fact]
    public void ADecodedActivatedCostIsNotAResolutionPayment()
    {
        var row = Repo.GetByName("Hellkite Charger")!;
        var generated = DefinitionGenerator.Generate(row).Card!;
        var wrong = CardDefinition.Creature(row.Name, row.ManaCost!, 5, 5)
            .WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{5}{R}{R}")),
                default, new EffectDef.Draw(new QuantityDef.Fixed(1)), TimingDef.AnyTime))
            .Build();

        CardDefinition Decode(CardDefinition definition) => DefinitionText.Read(
            DefinitionText.Write(generated.ClassName, definition), generated.ClassName, definition.Name);

        DeclaresResolutionPayment(Decode(generated.Definition)).Should().BeTrue();
        DeclaresResolutionPayment(Decode(wrong)).Should().BeFalse();
    }

    [Theory]
    [InlineData("{2}", true)]
    [InlineData("{1}", false)]
    [InlineData(null, false)]
    public void ADecodedDefinitionCarriesItsPrintedWard(string? cost, bool declared)
    {
        var row = Repo.GetByName("Waterfall Aerialist")!;
        var generated = DefinitionGenerator.Generate(row).Card!;
        var face = generated.Definition.Faces[0];
        var abilities = face.Abilities.Where(ability => ability is not PrintedManaWardDef)
            .Concat(cost is null ? [] : new AbilityDef[] { new PrintedManaWardDef(new CostDef.Mana(cost)) });
        var written = new CardDefinition(row.Name, generated.Definition.Layout,
            Seq.Of(new FaceDef(face.Printed, Seq.Of(abilities.ToArray()))));
        var decoded = DefinitionText.Read(DefinitionText.Write(generated.ClassName, written), generated.ClassName, row.Name);

        DeclaresPrintedPayment(row, decoded).Should().Be(declared);
    }

    // A shared frame or the keyword binder installs the same resolution program without a factory call.
    private static bool BuildsPrintedManaWard(string name, TestGame game)
    {
        if (!PrintedManaWards(name).Any()) return false;

        return game.Place(game.Alice, name, ZoneType.Hand).Abilities.OfType<TriggeredAbility>()
            .Any(trigger => !trigger.IsGranted && trigger.Program is TriggerProgram.WardProgram
            {
                Kind: WardTriggerWiring.WardTriggerKind.SpellOrAbility,
                Payment: WardTriggerWiring.WardPayment.Mana,
            });
    }

    [Theory]
    [InlineData("Daze")]
    [InlineData("Reality Smasher")]
    [InlineData("Sedgemoor Witch")]
    [InlineData("Amalia Benavides Aguirre")]
    [InlineData("Solitary Confinement")]
    public void TheInventory_FindsTheKnownCards_AndTheyAreRouted(string name)
    {
        ImplementedWithPaymentWording().Should().Contain(name);
        if (GeneratedCardInventory.Contains(name))
        {
            DeclaresPrintedPayment(Repo.GetByName(name)!, NamedCardFactory.RequireDefinition(name))
                .Should().BeTrue($"{name} declares its payment");
            return;
        }
        FactorySources().TryGetValue(name, out var code).Should().BeTrue();
        Routed.IsMatch(code!).Should().BeTrue($"{name} pays through ResolutionPayment");
    }

    [Theory]
    [InlineData("Draw three cards. Then discard two cards unless you discard an artifact card.", false)]
    [InlineData("Target player discards two cards unless they discard an artifact card.", false)]
    [InlineData("Counter target spell unless its controller discards a card.", true)]
    [InlineData("Sacrifice this creature unless you discard a card.", true)]
    [InlineData("That player discards two cards unless they pay {2}.", true)]
    public void ADiscardInstructionWithAChoiceOfCards_IsNoPayment(string text, bool payment) =>
        PaymentWording.IsMatch(text).Should().Be(payment);

    /// <summary>Only the shared path asks "do you pay?": a bespoke prompt
    /// would skip the choice of which permanent or card. Both ways of asking
    /// are found: the agent's method, and (#4979) the decision asked natively,
    /// which the adapter hands to that method.</summary>
    [Fact]
    public void OnlyTheSharedPath_AsksWhetherToPay()
    {
        var callers = new[] { "Majik.Core", "Majik.Core.Api" }
            .SelectMany(p => Directory.GetFiles(Path.Combine(RepoRoot(), p), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => AsksWhetherToPay(Path.GetRelativePath(RepoRoot(), f).Replace('\\', '/'), File.ReadAllText(f)))
            .Select(f => Path.GetFileName(f))
            .ToList();
        callers.Should().BeEquivalentTo(new[] { "ResolutionPayment.cs" });
    }

    private static bool AsksWhetherToPay(string file, string source)
    {
        var code = StripComments(source);
        // The question as a decision. The channel's own files declare the
        // reason and route it (#4609); they ask nothing. An entry batch reads
        // the reason to show the answer to the event's later choosers (CR 101.4b).
        if (file is not ("Majik.Core/Decisions/Decision.cs" or "Majik.Core/Decisions/ChannelAgent.cs"
                or "Majik.Core/Decisions/AgentDecider.cs" or "Majik.Core/Decisions/ChoiceDecisions.cs"
                or "Majik.Core/Services/EntryBatch.cs")
            && Regex.IsMatch(code, @"DecisionReason\.PayCost\b"))
        {
            return true;
        }
        // The agent's method. The adapter hands the payer's agent a question
        // asked elsewhere (found where it is asked, above or here), and the
        // replay agents pass a call on to the agent they record.
        if (file == "Majik.Core/Decisions/AgentDecider.cs" || file.StartsWith("Majik.Core.Api/BotReplay/", StringComparison.Ordinal))
            return false;
        // #4610 — an agent's own ChooseToPayAsync that forwards to the shared
        // baseline answer is the question being answered, not asked. Only that
        // whole expression body is set aside.
        code = Regex.Replace(
            code, @"Task<bool>\s+ChooseToPayAsync\([^)]*\)\s*=>\s*BaselineAnswers\.ChooseToPayAsync\(", string.Empty);
        return Regex.IsMatch(code, @"\.ChooseToPayAsync\(");
    }

    [Theory]
    [InlineData("await agent.ChooseToPayAsync(game, offer, ct);", true)]
    [InlineData("await decisions.Ask(new YesNo(p, new DecisionContext(DecisionReason.PayCost)) { Offer = offer });", true)]
    [InlineData("var cx = new DecisionContext(Majik.Core.Decisions.DecisionReason.PayCost, q);", true)]
    [InlineData("await decisions.Ask(new YesNo(p, new DecisionContext(DecisionReason.May)));", false)]
    public void TheAskScan_FindsAPlantedViolation(string statement, bool asks) =>
        AsksWhetherToPay("Majik.Core/Effects/Planted.cs", $"class C {{ async void M() {{ {statement} }} }}")
            .Should().Be(asks);

    private static Dictionary<string, string> FactorySources()
    {
        // A card's code: its factory ([CardName]) and any card-data file that
        // names it in a string (a bespoke spell template such as Dazzling Denial's).
        var root = RepoRoot();
        var dir = Path.Combine(root, "Majik.Core", "CardData");
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
        {
            var code = StripComments(File.ReadAllText(file));
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(code, @"\[CardName\(""([^""]+)""\)\]|""([^""\r\n]{3,60})"""))
            {
                if (m.Groups[1].Success) names.Add(m.Groups[1].Value);
                else if (Inventory.Value.Contains(m.Groups[2].Value)) names.Add(m.Groups[2].Value);
            }
            foreach (var name in names)
                map[name] = map.TryGetValue(name, out var prior) ? prior + code : code;
        }
        return map;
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
