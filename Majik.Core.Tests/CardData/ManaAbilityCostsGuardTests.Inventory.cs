using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed partial class ManaAbilityCostsGuardTests
{
    private const string InventoryFile = "Majik.Core/CardData/unresolved-mana-lines.tsv";
    private const string InventoryGuardFile = "Majik.Core.Tests/CardData/ManaAbilityCostsGuardTests.Inventory.cs";
    private const string UpdateInventory = "MAJIK_UPDATE_MANA_LINE_INVENTORY";
    // Only the introducing diff may use this reviewed snapshot without a base table.
    private const string InitialInventoryHash = "E13330A2CDCAB554058C5CD849F9197BA326E27BECDE2202656F08F3BFD872E2";
    private const string InventoryHeader = "# card\tface\tline\tprinted text\treason";

    private static readonly Regex Activation = new(@"^(?<cost>[^:""“”]+):\s*(?<effect>.+)$");
    private static readonly Regex AbilityWord = new(@"^[A-Z][\w' ]+ — ");
    private static readonly Regex Loyalty = new(@"^[+−-]?(?:[0-9]+|X)$");
    private static readonly Regex AddMana = new(@"\b[Aa]dds?\s+[^.]*(?:\{(?:[0-9]+|[WUBRGCSX]|[2WUBRG]/[WUBRGP](?:/P)?)\}|\bmana\b)");
    private static readonly Regex DoubleMana = new(@"^Double the amount of each type of unspent mana you have\.");
    private static readonly Regex Target = new(@"\btarget\b", RegexOptions.IgnoreCase);
    private static readonly Regex Pips = new(@"^\{[WUBRGC]\}(?:\{[WUBRGC]\})*$");
    private static readonly Regex RepeatedPip = new(@"^(?<count>\w+) (?<pip>\{[WUBRGC]\})$");
    private static readonly Regex ReadSetWords = new(@"^Add one mana of any (?<kind>color|type) that a "
        + @"(?<lands>land an opponent controls|land you control|basic land you control) could produce$");
    private const string CountedAttackOutput = "Choose a color. Add an amount of mana of that color equal to the number of opponents you attacked this turn.";
    private const int InventoryAttackedOpponents = 2;
    private const string CommanderMaximumOutput = "Add X mana of any one color, where X is the greatest mana value among commanders you control.";
    private static readonly Quantity ControlledCommanderMaximum =
        Quantity.GreatestManaValue(Selector.Permanents(new ObjectFilter.IsCommander() & ObjectFilter.YouControl));
    private static readonly Regex RecentCreatureMaximumOutput = new("^Add an amount of (?<pip>" + @"\{[WUBRGC]\})"
        + " equal to the greatest power among creatures you control that entered (?<battlefield>the battlefield )?this turn$");

    // CR 605.3b — what is counted is proved by the line family's games; this reads the mana and that it is counted.
    private static readonly Regex PermanentCountOutput = new("^Add (?<pip>" + @"\{[WUBRGC]\})"
        + @" for each [A-Za-z' -]+ (?:you control|on the battlefield)$");

    private static readonly Regex ReadIdentityWords = new(@"^Add one mana of any color in your commander's color identity$");
    private static readonly Regex Choices = new(@",\s*(?:or\s+)?|\s+or\s+");
    private static readonly Regex ManaPayment = new(@"^(?:\{(?:[0-9]+|[WUBRGCS](?:/[WUBRGCP])?|2/[WUBRG]|[WUBRG]/[WUBRG]/P)\})+$");
    private static readonly Regex EnergyPayment = new(@"^Pay (?<energy>(?:\{E\})+)$");
    private static readonly Regex LifePayment = new(@"^Pay (?<life>[0-9]+) life$");
    private static readonly Regex SelfSacrifice = new(@"^Sacrifice this (?:artifact|creature|enchantment|land|permanent)$");
    private static readonly Regex PainRider = new(@"^(~|This land|This creature|This artifact) deals N damage to you\.$");
    private static readonly Regex ScryRiderClause = new(@"^When that mana is spent to cast a creature spell that shares a creature type with your commander, scry (?<count>[1-9][0-9]*)\.$");
    private static readonly Regex SpendClause = new(@"^Spend this mana only to (?<scope>[^.]+)\.\s*");
    private static readonly Regex FixedCreatureSpell = new(@"^cast an? (?<subtype>[A-Z][A-Za-z]+) creature spell$");

    private static readonly Regex LandCountLimit = new(@"^Activate only if you control (?<count>two|three|four|five) or more lands\.$");
    private const string RecentLand = "Activate only if this land entered this turn";
    private const string OrBasicLand = " or if you control a basic land.";
    private static readonly ConditionalLandManaFamily ConditionalLandMana = new();

    private sealed record LineKey(string Card, string Face, int Number, string Text)
    {
        public override string ToString() => FormattableString.Invariant($"{Card}\t{Face}\t{Number}\t{Text}");
    }

    private sealed record InventoryRow(LineKey Key, string Reason)
    {
        public override string ToString() => $"{Key}\t{Reason}";
    }

    private sealed record PrintedMode(PrintedLine Printed, bool Tap, ManaCost? Mana, int Life, int Energy,
        bool Sacrifice, ManaCost[] Outputs, bool Once, string? SpellOrAbilityScope, bool AbilitySpend, string? Rider,
        int Damage, string? Unknown, ManaOutputSet? Reads = null, CostSpellFilter? SpellFilter = null,
        ObjectFilter? ControlledPermanent = null, ObjectFilter? DoubledAfterCosts = null,
        int ControlledMinimum = 1, bool HoldsSource = false, bool CountsAttackedOpponents = false,
        bool ReadsCommanderMaximum = false, Quantity? RecentCreatureMaximum = null, bool ReadsRecentEntry = false, CostDef? Material = null,
        bool CountsPermanents = false, AlternateTapManaDef? Alternate = null);

    [Fact]
    [Trait("ReleaseCohort", "MAJIK_UPDATE_MANA_LINE_INVENTORY")]
    public void PrintedManaLineInventory_IsExactAndOnlyShrinks()
    {
        var rows = new List<InventoryRow>();
        var candidates = 0;
        var cards = 0;
        using var game = new TestGame(carol: new());
        GiveManaInventoryAttackHistory(game);
        foreach (var entity in Repo.Search(null, implementedOnly: false, limit: int.MaxValue))
        {
            // Include the old guard's non-refused sweep and every implemented card.
            // In particular, the deck verdict cannot hide a row from this scan.
            if (entity.CanonicalRow is not null || !entity.HasRules && RefreshedCards.IsRefused(entity)) continue;
            var printed = PrintedLines.Of(entity).Where(IsManaCandidate).ToArray();
            if (printed.Length == 0) continue;
            candidates += printed.Length;
            cards++;
            try
            {
                var card = game.Game.CreateCard(game.Alice, entity.Name);
                foreach (var face in ReadPrintedModes(entity, printed).GroupBy(m => m.Printed.Face))
                {
                    var abilities = FaceManaAbilities(entity, card, face.Key, game);
                    foreach (var (line, reason) in CollectMissing(face.Where(mode => !InstalledLevelMana(card, mode)),
                                 abilities, entity.Name))
                    {
                        var key = new LineKey(entity.Name, line.Face ?? "", line.Number, line.Text);
                        rows.Add(new(key, AuditedGaps.GetValueOrDefault(key, reason)));
                    }
                }
            }
            catch (Exception error)
            {
                throw new InvalidOperationException($"Cannot inspect the deck-built mana abilities of {entity.Name}.", error);
            }
        }

        var computed = rows.OrderBy(row => row.Key.Card, StringComparer.Ordinal)
            .ThenBy(row => row.Key.Face, StringComparer.Ordinal).ThenBy(row => row.Key.Number)
            .ThenBy(row => row.Key.Text, StringComparer.Ordinal).ToArray();
        output.WriteLine($"Mana inventory: {candidates} lines on {cards} cards, {computed.Length} unresolved.");
        foreach (var bucket in computed.GroupBy(row => row.Reason))
            output.WriteLine($"{bucket.Count()} {bucket.Key}");

        var path = Path.Combine(Ratchet.RepoRoot(), InventoryFile);
        var generated = InventoryHeader + "\n" + string.Join('\n', computed) + (computed.Length > 0 ? "\n" : "");
        var current = Ratchet.Working.Read(InventoryFile) ?? throw new InvalidOperationException($"{InventoryFile} is missing.");
        var baseline = ReadBaseInventory(Ratchet.Base, current, !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI")));
        if (Environment.GetEnvironmentVariable(UpdateInventory) == "1")
        {
            Assert.Empty(CompareInventory(computed, computed, baseline));
            File.WriteAllText(path, generated);
            return;
        }
        var problems = CompareInventory(computed, ParseInventory(current), baseline);
        Assert.True(problems.Length == 0, string.Join("\n", problems));
        Assert.Equal(generated, current.ReplaceLineEndings("\n"));
        using var embedded = CardDataResources.Assembly.GetManifestResourceStream(UnresolvedManaLines.ResourceName);
        Assert.NotNull(embedded);
        using var reader = new StreamReader(embedded);
        Assert.Equal(generated, reader.ReadToEnd().ReplaceLineEndings("\n"));
    }

    private static void GiveManaInventoryAttackHistory(TestGame game)
    {
        foreach (var opponent in game.Players.Skip(1).Take(InventoryAttackedOpponents))
            game.Services.TurnState.RecordAttackerDeclared(game.Alice.Id, default, opponent.Id);
    }

    private static bool IsManaCandidate(PrintedLine printed)
    {
        if (printed.Number == 0 || printed.Text.StartsWith('(') || Activation.Match(AbilityWord.Replace(printed.Text, "")) is not { Success: true } activation) return false;
        if (Loyalty.IsMatch(activation.Groups["cost"].Value.Trim())) return false;
        // Rule 605.1a. Quoted abilities and reminders aren't abilities of this source.
        // Only the source's unquoted effect can be evidence of mana production.
        var effect = LineSplitter.WithoutReminderText(activation.Groups["effect"].Value);
        var quote = effect.IndexOfAny(['"', '“']);
        if (quote >= 0) effect = effect[..quote];
        // A reflexive trigger is a separate ability (CR 603.12), including its targets.
        var reflexive = effect.IndexOf(". When you do,", StringComparison.Ordinal);
        if (reflexive >= 0) effect = effect[..reflexive];
        // CR 106.6 treats doubling unspent mana as mana production.
        return (AddMana.IsMatch(effect) || DoubleMana.IsMatch(effect)) && !Target.IsMatch(effect);
    }

    private static PrintedMode[] ReadPrintedModes(CardEntity entity, PrintedLine[]? printed = null)
    {
        var names = entity.Faces.Select(f => f.Name).Concat(entity.Name.Split(" // ")).Prepend(entity.Name).ToArray();
        return (printed ?? PrintedLines.Of(entity).Where(IsManaCandidate).ToArray())
            .Select(line => ReadPrintedMode(line, names, ReadLandCondition(entity, line))!).ToArray();
    }

    private static TapManaDef? ReadLandCondition(CardEntity card, PrintedLine line) =>
        ConditionalLandMana.Read(card, line) is { } reading
            && ConditionalLandMana.Define(reading) is { } definitions ? (TapManaDef)definitions[0] : null;

    private static PrintedMode? ReadPrintedMode(PrintedLine printed, string[] names, TapManaDef? landMana = null)
    {
        if (!IsManaCandidate(printed)) return null;
        var parsed = Activation.Match(AbilityWord.Replace(printed.Text, ""));
        var cost = parsed.Groups["cost"].Value;
        var effect = parsed.Groups["effect"].Value;
        var firstPeriod = effect.IndexOf('.');
        var production = firstPeriod < 0 ? effect : effect[..firstPeriod];
        var tail = firstPeriod < 0 ? "" : effect[(firstPeriod + 1)..].Trim();
        // CR 508.6, 605.3b — a single color choice for the whole amount, read after paying the cost.
        var countsAttackedOpponents = effect == CountedAttackOutput;
        if (countsAttackedOpponents) tail = "";
        // CR 903.3d, 605.3b. The inventory matches each chosen color against the typed post-cost expression.
        var readsCommanderMaximum = effect == CommanderMaximumOutput;
        var recentPower = RecentCreatureMaximumOutput.Match(production);
        var recentMaximum = recentPower.Success ? Quantity.GreatestPower(Selector.Permanents(
            (ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl)
            & new ObjectFilter.EnteredThisTurn(recentPower.Groups["battlefield"].Success))) : null;

        bool tap = false, sacrifice = false, once = false;
        int life = 0, energy = 0, damage = 0;
        ManaCost? mana = null;
        CostDef? material = null;
        var unknownCost = false;
        foreach (var part in cost.Split(", ", StringSplitOptions.TrimEntries))
        {
            if (part == "{T}" && !tap) tap = true;
            else if (ManaPayment.IsMatch(part) && mana is null) mana = ManaCost.Parse(part);
            else if (LifePayment.Match(part) is { Success: true } l && life == 0)
                life = int.Parse(l.Groups["life"].Value, CultureInfo.InvariantCulture);
            else if (EnergyPayment.Match(part) is { Success: true } e && energy == 0)
                energy = e.Groups["energy"].Length / "{E}".Length;
            else if (!sacrifice && (SelfSacrifice.IsMatch(part)
                || names.Any(name => part == "Sacrifice " + name))) sacrifice = true;
            else if (material is null && ReadMaterialPrice(part) is { } price) material = price;
            else unknownCost = true;
        }

        var reads = ReadSet(production);
        var perPermanent = PermanentCountOutput.Match(production);
        ManaCost[] outputs = countsAttackedOpponents
            ? [.. "WUBRG".Select(pip => ManaCost.Parse(new string(pip, InventoryAttackedOpponents)))]
            : readsCommanderMaximum ? [.. "WUBRG".Select(pip => ManaCost.Parse(pip.ToString()))]
            : recentMaximum is not null ? [ManaCost.Parse(recentPower.Groups["pip"].Value)]
            : perPermanent.Success ? [ManaCost.Parse(perPermanent.Groups["pip"].Value)]
            : reads is null ? ReadOutputs(production, names)
            : [.. (reads is ManaOutputSet.CouldProduce { ColorsOnly: false } ? "WUBRGC" : "WUBRG").Select(pip => ManaCost.Parse($"{{{pip}}}"))];
        string? scope = null, rider = null;
        CostSpellFilter? spellFilter = null;
        bool abilitySpend = false;
        if (SpendClause.Match(tail) is { Success: true } spend)
        {
            scope = spend.Groups["scope"].Value;
            const string uncounterable = ", and that spell can't be countered";
            if (scope.EndsWith(uncounterable, StringComparison.Ordinal))
            {
                scope = scope[..^uncounterable.Length];
                rider = ManaRider.SpellCantBeCountered.Description;
            }
            abilitySpend = scope.Contains("activate ", StringComparison.Ordinal);
            if (rider is null && FixedCreatureSpell.Match(scope) is { Success: true } typed
                && Enum.TryParse<CardSubtype>(typed.Groups["subtype"].Value, out var subtype) && CreatureTypes.IsCreatureType(subtype))
                spellFilter = new CostSpellFilter.Both(new CostSpellFilter.Subtype(subtype), new CostSpellFilter.Type(CardType.Creature));
            scope = NormaliseSpendScope(scope);
            tail = tail[spend.Length..];
        }
        const string onceClause = "Activate only once each turn.";
        if (tail.EndsWith(onceClause, StringComparison.Ordinal))
        {
            once = true;
            tail = tail[..^onceClause.Length].Trim();
        }
        // CR 106.6a, 603.7a (#5003): the mana carries a delayed trigger of the spell it pays for.
        if (ScryRiderClause.Match(tail) is { Success: true } scry)
        {
            rider = $"when that mana is spent to cast a creature spell that shares a creature type with your commander, scry {scry.Groups["count"].Value}";
            tail = "";
        }
        // CR 106.6: this clause changes only a matching spell and leaves the red mana unrestricted.
        if (tail == "If that mana is spent on a Dragon creature spell, it gains haste until end of turn.")
        {
            rider = "if that mana is spent on a Dragon creature spell, it gains haste until end of turn";
            tail = "";
        }
        var pain = PainRider.Match(RowNormaliser.Normalise(tail, names));
        if (pain.Success && RowNormaliser.Parameters(tail, names) is [var amount]
            && int.TryParse(amount, CultureInfo.InvariantCulture, out damage)) tail = "";

        ObjectFilter? doubled = null;
        if (printed.Text == "{T}: Add one mana of any color. If you control a creature with power 4 or greater, add two mana of any one color instead.")
        {
            doubled = ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(4);
            tail = "";
        }
        ObjectFilter? controlled = null;
        var controlledMinimum = 1;
        var readsRecentEntry = tail == RecentLand + "." || tail == RecentLand + OrBasicLand;
        if (readsRecentEntry)
        {
            if (tail == RecentLand + OrBasicLand) controlled = ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(CardSupertype.Basic);
            tail = "";
        }
        if (printed.Text.StartsWith("Ferocious — {T}: Add ", StringComparison.Ordinal)
            && tail == "Activate only if you control a creature with power 4 or greater.")
        {
            controlled = ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(4);
            tail = "";
        }
        else if (printed.Text.StartsWith("{T}: Add ", StringComparison.Ordinal)
            && LandCountLimit.Match(tail) is { Success: true } landCount)
        {
            controlled = ObjectFilter.Is(CardType.Land);
            controlledMinimum = ReadCount(landCount.Groups["count"].Value);
            tail = "";
        }
        if (landMana?.ActivationCondition is ConditionDef.YouControl condition) controlled = condition.Filter;
        if (landMana is not null) tail = "";
        // CR 502.3: the source stays tapped through its controller's next untap step.
        var holds = tail == "This land doesn't untap during your next untap step.";
        if (holds) tail = "";
        var unknown = outputs.Length == 0 ? "unverified output expression"
            : unknownCost ? "unverified cost component"
            : tail.Length != 0 || printed.Section.Kind != SectionKind.None ? "unverified restriction, condition, or rider"
            : null;
        return new(printed, tap, mana, life, energy, sacrifice, outputs, once, scope, abilitySpend, rider, damage, unknown,
            reads, spellFilter, controlled, doubled, controlledMinimum, holds, countsAttackedOpponents, readsCommanderMaximum,
            recentMaximum, readsRecentEntry, material, perPermanent.Success, landMana?.Alternate);
    }

    private static CostDef? ReadMaterialPrice(string part)
    {
        var phrase = new Phrase(part);
        if (part.StartsWith("Tap ", StringComparison.Ordinal)) return TapPermanentsCostFamily.Read(phrase, resolving: false);
        if (!part.StartsWith("Sacrifice ", StringComparison.Ordinal)) return null;
        return Grammar.Engine.Start().Read<CostDef.Sacrifice>(NodeKind.Cost, phrase) is { Group: null } sacrifice
            ? sacrifice : null;
    }

    // CR 106.7, 903.4 — the sets the engine reads from the game, by the words that print them, read here on their own.
    private static ManaOutputSet? ReadSet(string production) =>
        ReadIdentityWords.IsMatch(production) ? new ManaOutputSet.CommanderIdentity()
        : ReadSetWords.Match(production) is { Success: true } m
            ? new ManaOutputSet.CouldProduce(m.Groups["lands"].Value switch
            {
                "land an opponent controls" => ReflectedLands.OpponentControls,
                "land you control" => ReflectedLands.YouControl,
                _ => ReflectedLands.BasicYouControl,
            }, m.Groups["kind"].Value == "color")
            : null;

    // Parse the printed choices independently of the runtime binder. Quantities and
    // terms not recognized here require a semantic fixture before leaving the inventory.
    private static ManaCost[] ReadOutputs(string production, string[] names)
    {
        if (!production.StartsWith("Add ", StringComparison.Ordinal)) return [];
        var choices = Choices.Split(production[4..]);
        if (choices.All(Pips.IsMatch)) return choices.Select(ManaCost.Parse).ToArray();
        if (RepeatedPip.Match(production[4..]) is { Success: true } repeated
            && ReadCount(repeated.Groups["count"].Value) is > 0 and var repeats)
            return [ManaCost.Parse(string.Concat(Enumerable.Repeat(repeated.Groups["pip"].Value, repeats)))];
        if (RowNormaliser.Normalise(production, names) is not ("Add N mana of any color" or "Add N mana of any N color")
            || (!production.EndsWith(" mana of any color", StringComparison.Ordinal)
                && !production.EndsWith(" mana of any one color", StringComparison.Ordinal))) return [];
        var count = ReadCount(production.Split(' ', 3)[1]);
        return count == 0 ? [] : "WUBRG".Select(color => ManaCost.Parse(string.Concat(Enumerable.Repeat($"{{{color}}}", count)))).ToArray();
    }

    private static int ReadCount(string text) => text switch
    {
        "one" or "1" => 1, "two" or "2" => 2, "three" or "3" => 3,
        "four" or "4" => 4, "five" or "5" => 5, "six" or "6" => 6, _ => 0,
    };

    // CR 711.2. A tap-mana child belongs to the symbol that prints it, not to the card in another zone.
    private static bool InstalledLevelMana(ICard card, PrintedMode mode)
    {
        if (mode.Printed.Section is not { Kind: SectionKind.LevelBand, Label: var label }
            || card is not Card { Definition.Layout: Layout.Leveler } concrete
            || concrete.Definition.Faces[0].Abilities.OfType<LevelBandActivation>()
                .SingleOrDefault(band => band.Label == "LEVEL " + label) is not { } symbol)
            return false;
        var reader = new TapForManaFamily();
        return reader.Read(null, mode.Printed.Text) is { } read
            && reader.Define(read) is [TapManaDef tap] && symbol.Abilities.Contains(tap)
            && concrete.AbilitiesOfEveryFace.OfType<ConditionalSelfGrant>().Any(grant =>
                grant.ConditionFilter == symbol.InBand && grant.Ability is ManaAbility mana
                && mode.Outputs.Contains(mana.ManaGenerated)
                && MatchesCostsAndConditions(mode, mana, provedSelfSacrifice: false));
    }

    private static IEnumerable<IManaAbility> FaceManaAbilities(CardEntity entity, ICard card, string? face, TestGame game)
    {
        if (card is not Card concrete) return card.Abilities.OfType<IManaAbility>();
        var all = concrete.AbilitiesOfEveryFace;
        if (entity.Faces.Count < 2 || face is null) return all.OfType<IManaAbility>();
        if (face == entity.Faces[0].Name) return all.Except(concrete.PrintedAbilitiesOnFace(1)).OfType<IManaAbility>();
        if (concrete.MdfcState?.CastableBackFace is { } back && back.Name == face)
        {
            // The live deck's modal option builds its own object when that face is played.
            var builtBack = back.BuildCard(game.Alice, game.Services.Replacements);
            return (builtBack is Card built ? built.AbilitiesOfEveryFace : builtBack.Abilities).OfType<IManaAbility>();
        }
        // An untagged front-face ability cannot explain a line on the back.
        return face == entity.Faces[1].Name ? concrete.PrintedAbilitiesOnFace(1).OfType<IManaAbility>() : [];
    }

    private static IEnumerable<(PrintedLine Line, string Reason)> CollectMissing(IEnumerable<PrintedMode> printed,
        IEnumerable<IManaAbility> bound, string? cardName = null)
    {
        var remaining = bound.ToList();
        foreach (var printedMode in printed)
        {
            var provedSplit = IsProvedTwoManaSplit(cardName, printedMode.Printed);
            var mode = provedSplit ? printedMode with { Outputs = TwoManaOfAnyColors, Unknown = null } : printedMode;
            if (ProvedCountRead(cardName, mode.Printed) is { } read)
            {
                var index = remaining.FindIndex(ability => ability is ManaAbility { OutputRead.From: var from }
                    && from == read && MatchesCostsAndConditions(mode, ability, provedSelfSacrifice: false));
                if (index >= 0)
                {
                    remaining.RemoveAt(index);
                    continue;
                }
            }
            if (mode.Unknown is { } unknown)
            {
                yield return (mode.Printed, unknown);
                continue;
            }

            // Consume all choices together or none. The multiset is per face;
            // two printed modes with identical outputs still need two bindings.
            var provedSelfSacrifice = provedSplit || mode.Sacrifice && IsProvedSelfSacrifice(cardName, mode.Printed);
            var matched = Enumerable.Range(0, remaining.Count)
                .GroupBy(i => mode.Once ? TurnLimit(remaining[i]) : null)
                .Select(group =>
                {
                    var choices = MatchChoices(mode, remaining, group, provedSelfSacrifice);
                    // A shared limit belongs to one printed mode. Extra bindings under it
                    // cannot account for a second independent printed activation.
                    return mode.Once && group.Count() != mode.Outputs.Length && choices.Count == mode.Outputs.Length
                        ? [] : choices;
                })
                .MaxBy(indices => indices.Count) ?? [];
            if (matched.Count == mode.Outputs.Length)
            {
                foreach (var index in matched.OrderDescending()) remaining.RemoveAt(index);
            }
            else
            {
                yield return (mode.Printed, mode.Material is not null ? "unverified cost component"
                    : matched.Count == 0 ? "no exact bound mode" : "incomplete set of bound choices");
            }
        }
    }

    private static List<int> MatchChoices(PrintedMode mode, List<IManaAbility> remaining, IEnumerable<int> group,
        bool provedSelfSacrifice)
    {
        var matched = new List<int>();
        foreach (var expected in mode.Outputs)
        {
            var index = group.FirstOrDefault(i => !matched.Contains(i)
                && MatchesCostsAndConditions(mode, remaining[i], provedSelfSacrifice)
                && MatchesOutput(mode, remaining[i], expected), -1);
            if (index >= 0) matched.Add(index);
        }
        return matched;
    }

    private static bool MatchesOutput(PrintedMode mode, IManaAbility ability, ManaCost expected) =>
        mode.CountsPermanents
            // The preview counts what stands on this board, so it is some number of the printed mana.
            ? ability is ManaAbility { HasCountedTapOutput: true, PostCostOutput: null, Lasts: ManaDuration.Step }
                && (ability.ManaGenerated.IsZero || ability.ManaGenerated.Equals(
                    ManaCost.Parse(string.Concat(Enumerable.Repeat(expected.ToBraceString(), ability.ManaGenerated.TotalValue)))))
            : mode.CountsAttackedOpponents
            ? ability is ManaAbility { HasCountedTapOutput: true, PostCostOutput: null, Lasts: ManaDuration.Step } && ability.ManaGenerated.Equals(expected)
            : mode.ReadsCommanderMaximum
            ? ability is ManaAbility { PostCostOutput: GreatestManaValueTapOutput maximum, Lasts: ManaDuration.Step }
                && ReferenceEquals(maximum.Source, ability.Source) && maximum.Amount == ControlledCommanderMaximum
                && expected == ManaCost.OfType(maximum.Type, 1)
            : mode.RecentCreatureMaximum is { } recentMaximum
            ? ability is ManaAbility { PostCostOutput: RecentEntrantPowerTapOutput recent, Lasts: ManaDuration.Step }
                && ReferenceEquals(recent.Source, ability.Source) && recent.Amount == recentMaximum
                && expected == ManaCost.OfType(recent.Type, 1)
            : mode.DoubledAfterCosts is { } filter
            ? ability is ManaAbility { PostCostOutput: PostCostManaOutput doubled }
                && ReferenceEquals(doubled.Source, ability.Source) && doubled.First == filter && doubled.Second is null
                && doubled.Base == expected && doubled.Instead == ManaCost.Parse(expected.ToBraceString() + expected.ToBraceString())
            : mode.Alternate is { If: ConditionDef.YouControlBoth both } alternate
                ? ability is ManaAbility { PostCostOutput: PostCostManaOutput output }
                && ReferenceEquals(output.Source, ability.Source) && output.First == both.First && output.Second == both.Second
                && output.Base == expected && output.Instead == ManaCost.Parse(alternate.Output)
            : ability is not ManaAbility { IsDynamic: true } && ability.ManaGenerated.Equals(expected);

    private static string? TurnLimit(IManaAbility ability) => (ability as ManaAbility)?.OnceEachTurnLine;

    private static bool MatchesCostsAndConditions(PrintedMode mode, IManaAbility bound, bool provedSelfSacrifice)
    {
        if (((bound as ManaAbility)?.ConditionRead?.ReadsRecentEntry == true) != mode.ReadsRecentEntry) return false;
        // An explicit set or activation restriction needs an installed read of that exact declaration.
        // A line without either does not have an activation restriction that reads the game.
        if (mode.Reads is { } reads ? (bound as ManaAbility)?.Reads != reads
                : mode.ControlledPermanent is { } controlled
                    ? bound is not ManaAbility { ConditionIsOutput: false, ConditionRead: { } condition }
                        || condition.ControlledPermanent != controlled || condition.ControlledMinimum != mode.ControlledMinimum
                : bound is ManaAbility { ConditionRead.From: not ManaReadFrom.FixedChoice }) return false;
        if (bound is ManaAbility { HasOpaqueCondition: true }) return false;
        var cost = bound.ExtraCost;
        return bound.TapsAsCost == mode.Tap && Equals(cost?.Mana, mode.Mana)
            && (cost?.Life ?? 0) == mode.Life + mode.Damage && (cost?.DamageToController ?? 0) == mode.Damage
            && (cost?.Energy ?? 0) == mode.Energy && MatchesCostNote(mode, cost?.Other)
            && (cost?.HoldsSource ?? false) == mode.HoldsSource
            && cost is null or { PlacedCounter: null, RemovedCounter: null, SacrificesWhenEmpty: false }
            && MatchesMaterial(mode, bound, cost)
            && (cost?.Opaque != true || provedSelfSacrifice)
            && (!ManaCostIsUndeclared(bound) || provedSelfSacrifice)
            && bound.CostSacrificesOrDiscards == (mode.Sacrifice || mode.Material is CostDef.Sacrifice)
            && bound.CostSacrificesOnlyItsSource == mode.Sacrifice
            && (TurnLimit(bound) is not null) == mode.Once
            && NormaliseSpendScope(bound.SpendRestriction?.Description) == mode.SpellOrAbilityScope
            && bound.SpendRestriction?.SpellFilter == mode.SpellFilter
            && (bound.SpendRestriction?.AbilityPredicate is not null) == mode.AbilitySpend
            && bound.SpendRestriction?.ResolutionPredicate is null
            && bound.Rider?.Description == mode.Rider;
    }

    private static bool MatchesMaterial(PrintedMode mode, IManaAbility ability, ManaAbilityCost? cost) => mode.Material switch
    {
        CostDef.Sacrifice sacrifice => cost is { Component: SacrificeFilteredCost paid, OnlyTaps: false }
            && ability.Source is Permanent source && paid.Selection.Matches(sacrifice.Filter, sacrifice.Count, source, null),
        CostDef.TapPermanents tap => cost is { Component: TapUntappedPermanentsCost paid, OnlyTaps: true }
            && ability.Source is Permanent source && paid.Matches(tap.Count, tap.Noun, (tap.ExcludeSource || mode.Tap) ? source : null),
        _ => cost is null or { Component: null, OnlyTaps: false },
    };

    private static bool MatchesCostNote(PrintedMode mode, string? note)
    {
        if (mode.Damage != 0) return note == $"Deals {mode.Damage} damage to you";
        if (mode.HoldsSource) return note == "Doesn't untap during your next untap step";
        if (mode.Material is CostDef.TapPermanents tap) return note == $"Taps {tap.Object}";
        return note is null || (mode.Energy > 0 && note == $"Pays {string.Concat(Enumerable.Repeat("{E}", mode.Energy))}");
    }

    private static string? NormaliseSpendScope(string? description) => description is null ? null
        : Regex.Replace(description.ToLowerInvariant(), @"\b(?:to |cast |activate |an? )|(?<=\bspell)s\b", "")
            .Replace("ability of", "abilities of", StringComparison.Ordinal);

    private static bool ManaCostIsUndeclared(IManaAbility ability) => ability.HasAdditionalCost && ability.ExtraCost is null;

    private static InventoryRow[] ParseInventory(string text) => Ratchet.Rows(text)
        .Select(row => row is [var card, var face, var line, var printed, var reason] && !string.IsNullOrWhiteSpace(reason)
            ? new InventoryRow(new(card, face, int.Parse(line, CultureInfo.InvariantCulture), printed), reason)
            : throw new InvalidOperationException($"Malformed mana inventory row: {string.Join('\t', row)}"))
        .ToArray();

    private static InventoryRow[]? ReadBaseInventory(Ratchet.ITree? tree, string working, bool inCi)
    {
        if (tree?.Read(InventoryFile) is { } baseline) return ParseInventory(baseline);
        if (tree is null && !inCi) return null; // explicit archive mode in Ratchet
        if (tree is not null && tree.Read(InventoryGuardFile) is null
            && Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(working.ReplaceLineEndings("\n")))) == InitialInventoryHash)
            return ParseInventory(working);
        throw new InvalidOperationException("The mana inventory requires main's snapshot or the reviewed introducing snapshot.");
    }

    private static string[] CompareInventory(InventoryRow[] computed, InventoryRow[] working, InventoryRow[]? baseline)
    {
        var problems = computed.GroupBy(row => row.Key).Concat(working.GroupBy(row => row.Key))
            .Where(g => g.Count() > 1)
            .Select(g => $"duplicate: {g.Key}").Distinct().ToList();
        problems.AddRange(computed.Concat(working).Where(row => string.IsNullOrWhiteSpace(row.Reason))
            .Select(row => $"missing reason: {row.Key}").Distinct());
        problems.AddRange(computed.Except(working).Select(row => $"missing or changed: {row}"));
        problems.AddRange(working.Except(computed).Select(row => $"stale or changed: {row}"));
        if (baseline is not null)
            problems.AddRange(working.Select(row => row.Key).Except(baseline.Select(row => row.Key)).Select(key => $"new against main: {key}"));
        return problems.ToArray();
    }
}
