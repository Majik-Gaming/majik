using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #4431 guard over the class "put onto the battlefield attacking" (CR 508.4).
/// The only way into the game's combat is
/// <see cref="Majik.Core.Combat.EntersAttacking"/>: a card that says it and is
/// playable must be proven in a real game (<see cref="PutAttackingInAGameTests"/>;
/// Ninjutsu, myriad and sneak have their own game proofs.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class PutAttackingGuardTests
{
    private static readonly EmbeddedCardRepository Repo = new();

    private static readonly Regex SaysIt = new(
        @"tapped and (?:is |are )?attacking" +
        @"|(?:onto the battlefield|token[^.\n]{0,40}?that(?:'s| is| are))[^.\n]*\battacking\b" +
        @"|\benters? (?:the battlefield )?(?:tapped and )?attacking" +
        @"|\bmobilize\b|\bninjutsu\b|\bmyriad\b|^Sneak \{" +
        @"|put (?:it|that card|them|those cards)[^.\n]*\battacking\b",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled);

    /// <summary>Ways to cast (or activate from hand) whose only job here is the
    /// attacking entry: without them the card never says it, so its factory is
    /// not held to the mechanism. Ninjutsu's entry is the keyword's own
    /// (<see cref="Majik.Core.Keywords.Ninjutsu"/>, through EntersAttacking),
    /// as is sneak's entry (CR 702.190b).</summary>
    private static readonly Regex OnlyByAWayToCast = new(
        @"^(?:commander )?(?<way>ninjutsu|sneak)\b", RegexOptions.IgnoreCase | RegexOptions.Multiline);

    /// <summary>Playable cards of the class, each proven by a real-game test.</summary>
    private static readonly string[] ProvenInAGame =
    [
        "Adeline, Resplendent Cathar",
        "Anim Pakal, Thousandth Moon",
        "Auton Soldier",
        "Blade-Blizzard Kitsune",
        "Blade of Selves",
        "Brimaz, King of Oreskos",
        "Dalkovan Encampment",
        "Dalkovan Packbeasts",
        "Den of the Bugbear",
        "Dokuchi Shadow-Walker",
        "Dragonback Lancer",
        "Geist of Saint Traft",
        "Goldlust Triad",
        "Hanweir Garrison",
        "Hero of Bladehold",
        "Jet, Rebel Leader",
        "Kaito, Bane of Nightmares",
        "Kari Zev, Skyship Raider",
        "Minion of the Mighty",
        "Mukotai Ambusher",
        "Nightblade Brigade",
        "Ninja of the Deep Hours",
        "Ninja of the New Moon",
        "Preeminent Captain",
        "Shock Brigade",
        "Squee, Dubious Monarch",
        "Voice of Victory",
        "Warren Warleader",
    ];

    private static IReadOnlyDictionary<string, string> Inventory() =>
        Repo.Search(q: null, implementedOnly: false, limit: int.MaxValue)
            .Where(c => c.OracleText is { } text && SaysIt.IsMatch(text))
            .ToDictionary(c => c.Name, c => c.OracleText!, StringComparer.Ordinal);

    /// <summary>The playability a player meets: the card as a game builds it.</summary>
    private static bool IsPlayable(string name, bool requireRecord = false)
    {
        if (requireRecord && CardImplementation.NotProved(name) is not null) return false;
        var t = LiveTable.Create(new Seat(Hand: [name]), new Seat());
        return CardImplementation.IsPlayable(t.In(t.Alice, ZoneType.Hand, name), out _);
    }

    [Fact]
    public void EveryPlayableCardOfTheClass_IsProvenInAGame()
    {
        var inventory = Inventory();
        var unaccounted = inventory
            .Where(c => IsPlayable(c.Key, requireRecord: OnlyByAWayToCast.Match(c.Value).Groups["way"].Value == "Sneak")
                && !ProvenInAGame.Contains(c.Key) && !HasProvedAttackingBatch(c.Key) && !HasProvedMyriad(c.Key)
                && !HasProvedSneak(c.Key))
            .Select(c => c.Key)
            .Order(StringComparer.Ordinal)
            .ToList();

        string.Join("; ", unaccounted).Should().BeEmpty(
            "a card that puts a creature onto the battlefield attacking does it through EntersAttacking with a real-game test, or is refused (UnimplementedCards.Lines or CastWayKeywords)");
        ProvenInAGame.Where(n => !inventory.ContainsKey(n) || !IsPlayable(n))
            .Should().BeEmpty("the list holds playable cards of the class only");
        var tests = Source("Majik.Core.Api.Tests", "DeckCardBehaviour", "PutAttackingInAGameTests.cs")
            + Source("Majik.Core.Api.Tests", "NinjutsuCardsInAGameTests.cs")
            + Source("Majik.Core.Api.Tests", "Families", "GoldlustTriadInAGameTests.cs")
            + Source("Majik.Core.Api.Tests", "Families", "AttackingHandEntryInAGameTests.cs")
            + Source("Majik.Core.Api.Tests", "Families", "CopyExceptionAbilitiesInAGameTests.cs")
            + Source("Majik.Core.Api.Tests", "Families", "TopBattlefieldInAGameTests.cs")
            + Source("Majik.Core.Api.Tests", "Families", "StaticKeywordGrantInAGameTests.cs");
        ProvenInAGame.Where(n => !tests.Contains($"\"{n}\"", StringComparison.Ordinal))
            .Should().BeEmpty("each is played in an attacking-entry, ninjutsu, or myriad game proof");
    }

    // The keyword's named-card games observe its copies in combat before blockers (CR 702.116a).
    private static bool HasProvedMyriad(string card)
    {
        if (NamedCardFactory.DefinitionOf(card) is not { } definition) return false;
        var myriad = new AbilityDef.Keyword(Myriad.Keyword);
        if (definition.Faces.Any(face => face.Abilities.Contains(myriad))
            && FamilyRegistry.Reader<TriggeredKeywordFamily>().LinesOf(card).Any(line => line.Parameters == Myriad.Keyword))
            return true;
        var family = StaticBonusLinesInAGameTests.Family;
        return family.LinesOf(card).Any(line =>
            family.Define(line.Reading) is [AbilityDef.Static grant]
            && grant.Effect.Affects is ZoneSelector
            && grant.Effect.Parts.OfType<LayerPart.Abilities>().Any(part =>
                part.Change is AbilityChange.AddAbilities added && added.Added.Contains(myriad))
            && definition.Faces.Any(face => face.Abilities.Contains(grant)));
    }

    private static bool HasProvedSneak(string name) => Repo.GetByName(name) is { } card
        && PrintedLines.Of(card).Where(line => SaysIt.IsMatch(line.RecordText)).ToArray() is [var sneak]
        && sneak.Text.StartsWith("Sneak ", StringComparison.Ordinal) && AlternativeCastPriceInAGameTests.PlaysPrice(card, sneak);

    private static bool HasProvedAttackingBatch(string card) =>
        NamedCardFactory.DefinitionOf(card) is { } definition
        && (HasProvedAttackingBatch(definition) || HasProvedQuotedAttackingBatch(card, definition));

    private static bool HasProvedAttackingBatch(CardDefinition definition) =>
        definition.Faces.Any(face => face.Abilities
            .SelectMany(ability => ability is StationSymbolDef symbol ? symbol.Abilities : Seq.Of(ability))
            .OfType<TriggeredAbilityDef>().Any(frame =>
            HasAttackingBatch(frame.Effect) && TriggeredLineFamily.ProofOf(frame) is not null));

    private static bool HasAttackingBatch(EffectDef effect) => effect is
        EffectDef.CreateCreatureTokens { TappedAndAttacking: true }
        or EffectDef.MayPay { Then: EffectDef.CreateCreatureTokens { TappedAndAttacking: true } }
        || effect is EffectDef.FlipCoins flips && flips.TokensPerWin() is not null;

    private static bool HasProvedQuotedAttackingBatch(string card, CardDefinition definition) =>
        definition.Faces.Any(face => face.Abilities.OfType<AbilityDef.Static>().Any(grant =>
            grant.Effect.Affects is AttachedToSelector
            && grant.Effect.Parts.OfType<LayerPart.Abilities>().Any(part =>
                part.Change is AbilityChange.AddAbilities added
                && added.Added.OfType<TriggeredAbilityDef>().Any(QuotedLiveGrantGames.PlaysAttackingBatch))))
        && StaticGrantLinesInAGameTests.Family.LinesOf(card).Any(line =>
            StaticGrantFamily.Parse(line.Parameters) is { } parts && QuotedLiveGrantGames.Plays(parts));

    [Fact]
    public void ADecodedBatchThatEntersWithoutAttackingLosesItsAttackingProof()
    {
        var row = Repo.GetByName("Rite of Ascension")!;
        var generated = DefinitionGenerator.Generate(row).Card!;
        var face = generated.Definition.Faces[0];
        var frame = (TriggeredAbilityDef)face.Abilities.Single();
        var tokens = (EffectDef.CreateCreatureTokens)frame.Effect;
        var wrong = new CardDefinition(row.Name, generated.Definition.Layout,
            Seq.Of(new FaceDef(face.Printed, Seq.Of<AbilityDef>(frame with { Effect = tokens with { TappedAndAttacking = false } }))));

        CardDefinition Decode(CardDefinition declaration) => DefinitionText.Read(
            DefinitionText.Write(generated.ClassName, declaration), generated.ClassName, row.Name);

        HasProvedAttackingBatch(Decode(generated.Definition)).Should().BeTrue();
        HasProvedAttackingBatch(Decode(wrong)).Should().BeFalse();
    }

    /// <summary>The source side: a factory or binder for a card of the class
    /// calls the shared mechanism, and no card code splices into a combat any
    /// other way.</summary>
    [Fact]
    public void EveryFactoryOfTheClass_UsesTheOneMechanism()
    {
        var inventory = Inventory();
        var factories = Directory
            .EnumerateFiles(Path.Combine(RepoRoot(), "Majik.Core", "CardData", "Factories"), "*.cs")
            .Select(f => (Name: Path.GetFileName(f), Code: Code(f)))
            .ToList();

        var manlandBinder = Code(Path.Combine(RepoRoot(), "Majik.Core", "CardData", "ManlandBinder.cs"));
        var manlandUsesAttackingEntry = manlandBinder.Contains("EntersAttacking.CreateTokensAsync(", StringComparison.Ordinal);
        var offenders = new List<string>();
        foreach (var (card, text) in inventory)
        {
            if (OnlyByAWayToCast.IsMatch(text)) continue;
            offenders.AddRange(factories
                .Where(f => f.Code.Contains($"[CardName(\"{card}\")]", StringComparison.Ordinal))
                .Where(f => !Regex.IsMatch(f.Code, @"\bEntersAttacking\.|\bMobilizeHelper\.AttachTo\("))
                .Where(f => !manlandUsesAttackingEntry
                    || !f.Code.Contains("ManlandBinder.ParseQuotedAttackTrigger(", StringComparison.Ordinal))
                .Select(f => $"{card}: {f.Name}"));
        }
        offenders.Should().BeEmpty("\"put onto the battlefield attacking\" goes through EntersAttacking (CR 508.4)");

        var splices = Directory
            .EnumerateFiles(Path.Combine(RepoRoot(), "Majik.Core", "CardData"), "*.cs", SearchOption.AllDirectories)
            .Where(f => Regex.IsMatch(Code(f), @"\b(?:AddTappedAndAttackingToken|AddBlockingToken)\b"))
            .Select(Path.GetFileName)
            .ToList();
        splices.Should().BeEmpty("the game owns its combat (#4192): a splice into a combat of the caller's own reaches none");
    }

    /// <summary>A file without its comment lines.</summary>
    private static string Code(string path) =>
        string.Join("\n", File.ReadAllLines(path).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));

    private static string Source(params string[] parts) =>
        File.ReadAllText(Path.Combine([RepoRoot(), .. parts]));

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Majik.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Majik.sln not found above the test binaries");
    }
}
