using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Sagas;
using Majik.Core.CardData.Parsing;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using ManaCost = Majik.Core.ValueObjects.ManaCost;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>What <see cref="ConstructedTriggers"/> found on one card.</summary>
internal sealed class TriggerFindings
{
    internal List<string> Problems { get; } = [];

    /// <summary>Lines with no typed operation: <see cref="ActivationReplay"/> finds their installation.</summary>
    internal List<ReplayLine> Replay { get; } = [];

    /// <summary>Activated keywords the check cannot type, so an unmarked registration on these faces is not
    /// lent to a named line.</summary>
    internal HashSet<int> UncheckedFaces { get; } = [];

    internal Dictionary<string, int> Compared { get; } = new(StringComparer.Ordinal);

    internal Dictionary<string, int> NotCompared { get; } = new(StringComparer.Ordinal);

    /// <summary>The lines behind <see cref="NotCompared"/>, so that a later comparison can claim one.</summary>
    internal List<(int Line, string Kind)> NotComparedLines { get; } = [];
}

/// <summary>
/// #6318 — the triggered abilities (CR 603), keyword instances (CR 702) and equip abilities (CR 702.6) of a
/// complete record against the card a deck builds. Each printed occurrence uses up its own installation
/// (CR 113.2c).
/// </summary>
internal static class ConstructedTriggers
{
    /// <summary>A keyword that is a triggered ability (CR 702): a marker alone is no credit.</summary>
    private static readonly IReadOnlySet<string> OtherTriggeredKeywords =
        GuardExpectations.Membership("constructed.trigger", StringComparer.OrdinalIgnoreCase);

    private static bool IsTriggering(string keyword) => KeywordTriggers.Has(keyword) || OtherTriggeredKeywords.Contains(keyword);

    /// <summary>The keywords whose behaviour a later item compares. One not listed here fails.</summary>
    private static readonly IReadOnlyDictionary<string, string> LaterKeywords =
        GuardExpectations.Reasons("constructed.later", comparer: StringComparer.OrdinalIgnoreCase);

    /// <summary>Keywords that activate from the battlefield (CR 602): their unmarked registrations stay theirs.</summary>
    private static readonly IReadOnlySet<string> BattlefieldActivations =
        GuardExpectations.Membership("constructed.activation", StringComparer.OrdinalIgnoreCase);

    private static readonly Regex Number = new(@"\s(\d+)$", RegexOptions.CultureInvariant);

    private static readonly Regex AddsMana = new(@"\badds?\b", RegexOptions.CultureInvariant);
    // CR 107.4: the printed hybrid pairs, plus their Phyrexian forms.
    private const string TwoColours = "(?:W/[UB]|U/[BR]|B/[RG]|R/[GW]|G/[WU])";
    private static readonly Regex FixedMana = new(
        @"\A(?:\{(?<generic>0|[1-9][0-9]*)\})?(?:\{(?<pip>[WUBRGCS]|[2C]/[WUBRG]|[WUBRG]/P|"
        + TwoColours + @"/P|" + TwoColours + @")\})*\z", RegexOptions.CultureInvariant);

    private static bool ReadFixedMana(string printed, out ManaCost? cost, out int? arg)
    {
        cost = null;
        arg = null;
        var symbols = FixedMana.Match(printed);
        if (!symbols.Success || printed.Length == 0) return false;
        var generic = symbols.Groups["generic"];
        int amount = 0;
        if (generic.Success && !int.TryParse(generic.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out amount))
            return false;

        long total = amount;
        var pips = symbols.Groups["pip"].Captures;
        foreach (Capture pip in pips) total += pip.ValueSpan[0] == '2' ? 2 : 1;
        if (total > int.MaxValue) return false;

        arg = generic.Success && pips.Count == 0 ? amount : null;
        cost = ManaCost.Parse(printed);
        return true;
    }

    private const string Ward = "Ward";

    private static readonly Regex WardStart = new(@"\A\s*Ward\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    // Candidate detection is deliberately more tolerant than the proof reader. A partly read
    // or malformed keyword list still needs a whole-list comparison before it can claim a line.
    private static string[]? WardListPieces(string text, IReadOnlyList<OracleLine> classified)
    {
        if (!text.Contains(Ward, StringComparison.OrdinalIgnoreCase)) return null;
        var bare = LineText.Bare(text);
        var tokens = bare.Split([',', ';'], StringSplitOptions.None);
        var startsWithKeyword = classified[0].Kind == LineKind.Keyword
            || WardStart.IsMatch(tokens[0]) || PrintedKeywordLines.IsKeywordPiece(tokens[0])
            || OracleLines.Classify(tokens[0], isInstantOrSorcery: false).Any(keyword => keyword.Kind == LineKind.Keyword);
        if (!classified.Any(k => k.Keyword == Ward) && (!startsWithKeyword || !tokens.Any(WardStart.IsMatch))) return null;
        return bare.Split([", ", "; "], StringSplitOptions.None);
    }

    private readonly record struct KeywordReading(string? Parameter = null, int? Arg = null,
        ManaCost? Cost = null, FaceDownCastDef? FaceDown = null);

    // CR 702.1: read every occurrence before the list can claim a proof or use any installation.
    private static string? ReadWardList(IReadOnlyList<OracleLine> keywords, string[] pieces, out KeywordReading[] readings)
    {
        readings = new KeywordReading[pieces.Length];
        if (pieces.Length != keywords.Count || keywords.Any(k => k.Kind != LineKind.Keyword))
            return "a Ward keyword list was only partially read";

        for (var i = 0; i < pieces.Length; i++)
        {
            var name = keywords[i].Keyword!;
            var piece = pieces[i];
            if (name == Ward && !piece.StartsWith(Ward + " ", StringComparison.OrdinalIgnoreCase))
                return "Ward has no printed mana cost to compare";

            var parameter = piece.StartsWith(name + " ", StringComparison.OrdinalIgnoreCase) ? piece[(name.Length + 1)..] : null;
            if (name is Ward or "Morph" or "Escalate")
            {
                if (parameter is null || !ReadFixedMana(parameter, out var cost, out var generic))
                    return $"{name} does not have a supported fixed mana cost: {parameter ?? piece}";
                var faceDown = name == "Morph" && PrintedKeywordLines.Parse(piece) is [var morph]
                    ? FaceDownCastDef.Read(morph) : null;
                if (name == "Morph" && faceDown is null) return $"Morph does not have a supported turn-up cost: {parameter}";
                readings[i] = new(parameter, name == Ward ? generic : null, cost, faceDown);
            }
            else if (name is "Backup" or "Toxic" || KeywordTriggers.RequiresValue(name))
            {
                if (!int.TryParse(parameter, NumberStyles.None, CultureInfo.InvariantCulture, out var amount))
                    return $"the keyword {name} has an invalid value";
                readings[i] = new(parameter, amount);
            }
            else if (!piece.Equals(name, StringComparison.OrdinalIgnoreCase)
                || !(ConstructedKeywordMarkers.IsPlain(name) || IsTriggering(name) || name == Flanking.Keyword)
                || LaterKeywords.ContainsKey(name) || BattlefieldActivations.Contains(name) || name is "Evoke" or "Equip")
            {
                return $"unsupported keyword in a Ward list: {piece}";
            }
        }
        return null;
    }

    private static readonly Regex Word = new(@"^[A-Z][A-Za-z' ]+ — ", RegexOptions.CultureInvariant);

    // An identity for the expected abilities, so that building one takes none from the card's own sequences.
    private static readonly TriggerIdentity Rebuilt = new(Guid.Empty, default, null);

    internal static IEnumerable<TriggeredAbility> Own(Card card) =>
        card.AbilitiesOfEveryFace.OfType<TriggeredAbility>().Where(t => IsOwnTrigger(card, t));

    private static bool IsOwnTrigger(Card card, TriggeredAbility trigger) => ReferenceEquals(trigger.Source, card)
        && ReferenceEquals(trigger.Controller, card.Owner) && trigger is not (DelayedTriggeredAbility or TriggeredManaAbility)
        && !trigger.GrantedByConditionalSelfGrant;

    internal static int FaceOfAbility(Card card, IAbility ability) => card.OnPrintedFace(ability, 1, out _) ? 1 : 0;

    /// <param name="consumed">Gets each installation a line used up, so no other line is offered it.</param>
    internal static TriggerFindings Check(CardEntity row, Card card, CardRecord record, ICollection<IAbility> consumed,
        IReadOnlyList<TriggeredAbility>? triggers = null, IReadOnlyList<IAbility>? abilities = null,
        Action<int>? claimLine = null)
    {
        var found = new TriggerFindings();
        var lines = PrintedLines.Of(row);
        abilities ??= card.AbilitiesOfEveryFace;
        triggers ??= Own(card).ToArray();
        if (StationTriggerInstallations.Check(row, card, abilities, record, consumed, found.Problems) is > 0 and var stationTriggers)
            found.Compared.Add("triggered: station frame", stationTriggers);
        var paragraphs = new int[row.Faces.Count + 1];
        var typedLines = new List<(TextWhen When, string Effect)>();
        var checkedWard = new HashSet<(int Face, SectionGate? Gate)>();
        var checkedWardMarkers = new HashSet<(int Face, SectionGate? Gate)>();
        var checkedCyclingMarkers = new HashSet<int>();
        HashSet<EquipActivatedAbility>? extraEquip = null;
        var checkedCycling = false;
        var checkedOffspring = false;
        var squadOrdinal = 0;
        var flankingOrdinal = 0;
        for (var position = 1; position < lines.Count; position++)
        {
            var line = lines[position];
            var face = ConstructedLines.FaceOf(row, line.Face);
            var paragraph = new FaceParagraph(face < 0 ? 0 : ++paragraphs[face], line.Text);
            // The activation check reports a row that does not match its line.
            if (position >= record.Lines.Count || record.Lines[position] is not { IsProved: true } claim
                || claim.Line != line.Number || claim.Text != line.RecordText) continue;
            var side = Math.Max(face, 0);
            var keywords = OracleLines.Classify(line.Text, isInstantOrSorcery: false);
            var kind = keywords[0].Kind;
            if (kind == LineKind.Triggered && (line.Context & PrintedParagraphContext.Station) != 0) continue;
            var wardPieces = WardListPieces(line.Text, keywords);
            // CR 113.1a: a quoted keyword belongs to the recipient of the ability.
            if ((line.Context & PrintedParagraphContext.Quotation) != 0 && (kind == LineKind.Keyword || wardPieces is not null))
                continue;
            KeywordReading[]? wardList = null;
            if (wardPieces is not null)
            {
                if (!LineText.IsUnconditional(line) || line.Context != PrintedParagraphContext.None)
                {
                    Report("conditional Ward has no installation comparison");
                    continue;
                }
                if (ReadWardList(keywords, wardPieces, out wardList) is { } problem)
                {
                    Report(problem);
                    continue;
                }
            }
            var definitions = Definitions(row, line, claim);
            // CR 702.178a: the printed occurrence installs a static grant. The definition comparison
            // checks the wrapper and its held trigger together.
            if (definitions.Any(ability => ability is MaxSpeedDef)) continue;
            var frames = definitions.OfType<TriggeredAbilityDef>().ToArray();

            if (definitions.OfType<EquipDef>().FirstOrDefault() is { } equip)
                Equip(equip);
            if (definitions.OfType<AbilityDef.Keyword>().Any(k => k.Name == Changeling.Keyword))
                Characteristic();
            if (definitions.Any(ability => ability is CyclingDef or ZoneKeywordDef)
                && ConstructedLines.Route(card, row.CanonicalRow ?? row) == "generated definition")
            {
                foreach (var cycling in definitions.OfType<CyclingDef>())
                {
                    // CR 702.29e. Each printed activation has its own typecycling marker; the family marker is shared.
                    if (checkedCyclingMarkers.Add(side)) Marker(ZoneKeywords.Cycling, null);
                    if (cycling.Quality.Count > 0) Marker(cycling.KeywordName, null);
                    Cycling(cycling);
                }
                foreach (var zone in definitions.OfType<ZoneKeywordDef>()) ZonedKeyword(zone);
            }
            else if (kind == LineKind.Keyword) Keywords();
            if (frames.Length > 0)
                foreach (var frame in frames) Frame(frame);
            // Not consumed: the line's definition comparison matches this same ability (CR 605.1b).
            else if (kind == LineKind.Triggered
                && definitions.Any(ability => ability is TappedForManaDef or ManaAddedDef)) { }
            else if (kind == LineKind.Triggered && ManaTrigger()) NotCompared("Triggered, mana ability (#6319)");
            // CR 603.7: what a spell's text sets up is its resolution, not an ability of the card.
            else if (kind == LineKind.Triggered && (card is Instant || card is Sorcery))
                NotCompared("Triggered, spell text (#6320)");
            else if (kind == LineKind.Triggered) Untyped();
            else if (kind == LineKind.Chapter) NotCompared("Chapter");

            // CR 605.1b — a triggered mana ability never uses the stack: #6319 compares it.
            bool ManaTrigger()
            {
                var mana = abilities.OfType<TriggeredManaAbility>().FirstOrDefault(a => !consumed.Contains(a));
                if (mana is null || !AddsMana.IsMatch(line.Text)) return false;
                consumed.Add(mana);
                return true;
            }

            void Frame(TriggeredAbilityDef frame)
            {
                claimLine?.Invoke(line.Number);
                var text = TextOf(row, line);
                if (text is { } printed) typedLines.Add(printed);
                string? difference = null;
                foreach (var live in Open().Where(t => t.Program is TriggerProgram.FrameProgram p && p.Frame == frame))
                {
                    difference = Difference(frame, card, live);
                    if (difference is not null) continue;
                    consumed.Add(live);
                    Count(found.Compared, "triggered: frame");
                    return;
                }
                // A generated line with a typed frame must have that frame on the card. Older build routes
                // can still prove the same line through a text binding or a factory's closure.
                var generated = ConstructedLines.Route(card, row.CanonicalRow ?? row) == "generated definition";
                if (!generated && difference is null && Text(text)) return;
                if (!generated && difference is null && Open().Any(t => t.Program is null))
                    Replay(untypedOnly: true);
                else Report($"{difference ?? "no installed trigger is this one"}; expected {frame}");
            }

            void Untyped()
            {
                claimLine?.Invoke(line.Number);
                var text = TextOf(row, line);
                if (text is { } printed) typedLines.Add(printed);
                if (!Text(text)) Replay(untypedOnly: false);
            }

            bool Text((TextWhen When, string Effect)? expected)
            {
                if (expected is not { } printed) return false;
                var live = Open().FirstOrDefault(t => t.Program is TriggerProgram.TextProgram program
                    && program.When == printed.When && Sentence(program.Effect) == printed.Effect
                    && t.CarriesOnlyItsProgram && t.InterveningIf is null && card is Permanent bearer
                    // CR 603.5 — the program asks "may" only where the line does, and always where it does.
                    && program.Prompt is not null == printed.Effect.Contains("you may", StringComparison.OrdinalIgnoreCase)
                    && LiveBinding.Difference(program.Build(bearer, card.Owner!, Rebuilt), t) is null);
                if (live is null) return false;
                consumed.Add(live);
                Count(found.Compared, "triggered: text binder");
                return true;
            }

            void Keywords()
            {
                var pieces = wardList is null
                    ? LineText.Bare(line.Text).TrimEnd('.').Split([", ", "; "], StringSplitOptions.RemoveEmptyEntries) : [];
                for (var i = 0; i < keywords.Count; i++)
                {
                    var name = keywords[i].Keyword!;
                    var reading = wardList is null ? default : wardList[i];
                    if (name == Ward)
                    {
                        ManaWard(reading.Parameter!, reading.Arg, reading.Cost!);
                        continue;
                    }
                    var value = reading.Arg;
                    if (wardList is null && i < pieces.Length && Number.Match(pieces[i]) is { Success: true } m)
                    {
                        if (!int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
                        {
                            Report($"the keyword {name} has an invalid value");
                            continue;
                        }
                        value = parsed;
                    }
                    if (BattlefieldActivations.Contains(name)) found.UncheckedFaces.Add(side);
                    if (name == "Evoke")
                    {
                        // CR 702.74a: the alternative cost and its linked sacrifice trigger.
                        KeywordTrigger(name, value);
                        if (TurnCastPrice.PermanentPriceOf(line.Text) is { Keyword: AlternativePriceKeyword.Evoke } evoke && evoke.Equals(card.PrintedTurnPrice))
                            Count(found.Compared, "keyword: Evoke cost");
                        else Report("the printed evoke price is missing");
                    }
                    else if (name == SplitCards.FuseKeyword)
                    {
                        // Rule 702.102a: the physical card installs the fused cast way.
                        if (SplitCards.For(card) is not { } pair || !CastFaces.HasFuseCastRoute(pair, card))
                            Report("the split card does not install its fused cast way");
                        else if (card.Definition is not { HasFusableSpellFaces: true } || Marker(name, value))
                            Count(found.Compared, $"keyword: {name}");
                    }
                    else if (name is "Retrace" or "Jump-start")
                    {
                        var discard = CastCostRows.ReadPart(name == "Retrace" ? "discard a land card" : "discard a card");
                        if (CastWayDef.GraveyardOf(card) is { Costs: [var cost] } way
                            && cost == discard && way.ExileOnExit == (name == "Jump-start"))
                            Count(found.Compared, $"keyword: {name}");
                        else Report($"the printed {name} price or stack exit is missing");
                    }
                    else if (TurnCastPrice.ReadKind(line.Text) is not null)
                    {
                        if (AlternativeCastPriceFamily.ReadPrice(LineText.Bare(line.Text)) is { } price
                            && price.Equals(card.PrintedTurnPrice))
                            Count(found.Compared, $"keyword: {name} cost");
                        else Report($"the printed {name} price is missing");
                    }
                    else if (IsTriggering(name))
                    {
                        Marker(name, value);
                        KeywordTrigger(name, value);
                    }
                    else if (name == Flanking.Keyword)
                    {
                        // CR 702.25a: the combat rule creates its triggers when a blocker is assigned.
                        // Match each printed marker and the instance that the block event will read.
                        if (Marker(name, value))
                        {
                            if (card is Permanent bearer && ++flankingOrdinal <= Flanking.InstancesOn(bearer))
                                Count(found.Compared, "flanking rule instance");
                            else Report("the combat rule cannot find the printed flanking instance");
                        }
                    }
                    else if (name == Station.Keyword)
                    {
                        // CR 702.184a: an activated ability, so the activation comparison matches its installation.
                        if (!definitions.Any(Station.Is)) Report("Station has no typed activated ability");
                    }
                    else if (name == "Backup")
                    {
                        // CR 702.165a: the trigger is the line's typed frame, compared below.
                        Marker(name, value);
                        if (!frames.Any(f => f.Effect is EffectDef.Backup backup && backup.Count == value))
                            Report($"no typed Backup trigger for value {value}");
                    }
                    else if (name == CumulativeUpkeepFactory.Keyword)
                    {
                        // CR 702.24a: the frame comparison below checks the printed price.
                        Marker(name, null);
                        if (!frames.Any(f => f is { When: TriggerDef.YourStep { Step: StateMachine.StepStateType.Upkeep },
                                If: ConditionDef.SourceInZone { Zone: ZoneType.Battlefield }, Effect: EffectDef.CumulativeUpkeep }))
                            Report("no typed cumulative upkeep trigger");
                    }
                    else if (name == "Echo")
                    {
                        // CR 702.30a: the frame comparison below checks the typed condition and payment.
                        Marker(name, null);
                        if (!frames.Any(f => f is { If: ConditionDef.EchoAcquisition,
                                Effect: EffectDef.MayPay { Form: EffectDef.PaymentForm.Echo } }))
                            Report("no typed Echo trigger");
                    }
                    else if (ConstructedKeywordMarkers.IsPlain(name)) Marker(name, value);
                    else if (name == "Read ahead") ReadAheadAbility();
                    else if (name == "Morph")
                    {
                        Marker(name, value);
                        FaceDownCast(reading.FaceDown);
                    }
                    else if (name == "Equip")
                    {
                        Marker(name, value);
                        if (!definitions.OfType<EquipDef>().Any()) Report("Equip has no typed cost");
                    }
                    else if (name is KickerAbilityDetector.KickerKeyword or KickerAbilityDetector.MultikickerKeyword) Kickers();
                    else if (name == OffspringAbility.Keyword) OffspringMana();
                    else if (name == PrintedSquadDef.NameOfKeyword) SquadMana(PrintedKeywordLines.Parse(line.Text).SingleOrDefault(k => k.Name == name)?.Parameter);
                    else if (name == SuspendAbility.Keyword) SuspendCostAndTriggers();
                    else if (name is "Buyback" or "Entwine" or "Bargain" || name == "Escalate" && definitions.Any(node => node is OptionalCastPriceDef))
                        OptionalPrice(name);
                    else if (name == "Escalate") EscalateMana(reading.Parameter, reading.Cost);
                    else if (name == Changeling.Keyword) Marker(name, value);
                    // CR 702.44a, 614.1c: the marker; the definition comparison matches its entry replacement.
                    else if (name == Majik.Core.Keywords.SunburstFactory.Keyword) Marker(name, value);
                    else if (name == CardColors.DevoidKeyword) Devoid();
                    // CR 702.124a: partner changes deck construction only, so its marker is all a game holds of it.
                    // "Partner with [name]" and "Partner—[text]" read as the same keyword name but are other abilities.
                    else if (name == "Partner" && pieces is ["Partner"]) Marker(name, value);
                    else if (name is "Madness" or "Mayhem")
                    {
                        var parameter = PrintedKeywordLines.Parse(line.Text).SingleOrDefault(k => k.Name == name)?.Parameter;
                        var actual = card is Card discardCast ? name == "Madness" ? discardCast.PrintedMadnessCost
                            : discardCast.PrintedMayhem?.AlternativeManaCost : null;
                        if (parameter is not null && ReadFixedMana(parameter, out var price, out _) && price == actual)
                            Count(found.Compared, $"keyword: {name}");
                        else if (name == "Madness" && LaterKeywords.TryGetValue(name, out var later))
                            NotCompared($"Keyword, {name} ({later})");
                        else Report($"the printed {name} price is missing");
                    }
                    else if (LaterKeywords.ContainsKey(name)) NotCompared($"Keyword, {name} ({LaterKeywords[name]})");
                    else Report($"the keyword {name} has no comparison. When an existing comparison applies, " +
                        $"add its row to {GuardExpectations.Path} (e.g. constructed.trigger | Cascade | true, using tabs). " +
                        "A new comparison belongs in " +
                        $"Majik.Core.Api.Tests/DoneRecords/ConstructedTriggers.cs, {nameof(Check)} → {nameof(Keywords)}()");
                }
            }

            // CR 702.114a and 604.3: Devoid sets the card's color in every zone.
            void Devoid()
            {
                if (!Marker(CardColors.DevoidKeyword, null)) return;
                if (CurrentCharacteristics.Colors(card).Count != 0)
                    Report($"Devoid did not make the named deck card colorless in {card.Zone}");

                using var game = new TestGame(playersGame: true);
                var spell = game.Place(game.Alice, row.Name, ZoneType.Hand);
                CheckColor(game.PushSpell(game.Alice, spell).Card, ZoneType.Stack);
                foreach (var zone in Enum.GetValues<ZoneType>())
                {
                    if (zone is ZoneType.None or ZoneType.Stack || zone == ZoneType.Battlefield && card is not Permanent)
                        continue;
                    CheckColor(game.Place(game.Alice, row.Name, zone), zone);
                }

                void CheckColor(ICard installed, ZoneType zone)
                {
                    if (installed.Zone != zone)
                        Report($"the Devoid comparison could not put the card in {zone}");
                    else if (CurrentCharacteristics.Colors(installed).Count != 0)
                        Report($"Devoid did not make the card colorless in {zone}");
                }
            }

            // CR 702.155a: the face's own read ahead, which the chapter choice on entry reads.
            void ReadAheadAbility()
            {
                // Not consumed: the line's definition comparison matches this same ability.
                if (abilities.OfType<ReadAhead>().Any()) Count(found.Compared, "read ahead");
                else Report("no installed read ahead");
            }

            // CR 702.21a: the price belongs to the targeting trigger on the printed face.
            void ManaWard(string printed, int? arg, ManaCost cost)
            {
                if (Marker(Ward, arg, printed)) checkedWardMarkers.Add((side, Gate(line.Section)));
                var expected = new TriggerProgram.WardProgram(WardTriggerWiring.WardTriggerKind.SpellOrAbility,
                    WardTriggerWiring.WardPayment.Mana, Mana: cost);
                var live = Open().FirstOrDefault(t => t.Program is TriggerProgram.WardProgram installed
                    && installed.Kind == expected.Kind && installed.Payment == expected.Payment && installed.Amount == expected.Amount
                    && LiveBinding.SameMana(cost, installed.Mana) && t.CarriesOnlyItsProgram && IsOwnTrigger(card, t)
                    && card is Permanent bearer && LiveBinding.Difference(expected.Build(bearer, card.Owner!, Rebuilt), t) is null);
                if (live is null) Report($"no installed Ward trigger for {printed}");
                else
                {
                    consumed.Add(live);
                    checkedWard.Add((side, Gate(line.Section)));
                    Count(found.Compared, "ward trigger");
                }
            }

            // CR 702.33a: the cast option must carry the same cost as its own printed marker.
            void Kickers()
            {
                var printed = definitions.OfType<KickerDef>().ToArray();
                if (keywords.Count != 1 || printed.Length == 0)
                {
                    Report("Kicker has no supported typed cost to compare");
                    return;
                }

                foreach (var kicker in printed) Marker(kicker.KeywordName, null, kicker.ManaText);
                if (card is Card source && source.PrintedKickers.SequenceEqual(printed))
                    Count(found.Compared, "kicker prices");
                else
                    Report("The installed kicker prices differ from the definition.");
            }

            // CR 702.62a: one special action from hand and two distinct triggered abilities in exile.
            void SuspendCostAndTriggers()
            {
                if (keywords.Count != 1 || definitions.OfType<SuspendDef>().SingleOrDefault() is not { } printed)
                {
                    Report("Suspend has no supported fixed cost to compare");
                    return;
                }

                var parameter = SuspendOracleParser.Parameters(printed.TimeCounters, printed.Mana);
                Marker(SuspendAbility.Keyword, printed.TimeCounters, parameter);
                var installed = PrintedCastCosts.Suspend(card);
                if (installed is not null && installed.TimeCounters == printed.TimeCounters
                    && LiveBinding.SameMana(ManaCost.Parse(printed.Mana), installed.AlternativeManaCost))
                    Count(found.Compared, "suspend cost");
                else
                    Report($"expected Suspend {parameter}, found {installed?.Description ?? "no installed cost"}");

                foreach (var kind in Enum.GetValues<SuspendTrigger>())
                {
                    var expected = TriggerProgram.OfKeyword(kind);
                    var live = Open().FirstOrDefault(t => t.Program == expected && Difference(expected.Frame, card, t) is null);
                    if (live is null) Report($"no installed Suspend {kind} trigger");
                    else
                    {
                        consumed.Add(live);
                        Count(found.Compared, "suspend trigger");
                    }
                }
            }

            // CR 702.157b, 607.2i: check the marker, cast price and trigger of this instance.
            void SquadMana(string? text)
            {
                var ordinal = squadOrdinal++;
                if (card is not Permanent bearer || PrintedSquadDef.ReadPrice(text) is not { } cost
                    || definitions.OfType<PrintedSquadDef>().SingleOrDefault()?.Price.Cost != text)
                {
                    Report("Squad has no supported typed cost to compare");
                    return;
                }

                Marker(PrintedSquadDef.NameOfKeyword, null, text);
                var expected = new SquadInstance(row.Name, ordinal, cost);
                if (!card.PrintedSquad.Contains(expected))
                    Report($"no installed squad cost for instance {ordinal} at {text}");
                var live = Open().FirstOrDefault(t => t.Program is TriggerProgram.SquadProgram program
                    && program.Instance == expected && t.CarriesOnlyItsProgram && IsOwnTrigger(card, t)
                    && LiveBinding.Difference(SquadAbility.Build(bearer, card.Owner!, expected, restored: null), t) is null);
                if (live is null) Report($"no installed squad trigger for instance {ordinal} at {text}");
                else
                {
                    consumed.Add(live);
                    Count(found.Compared, "squad trigger");
                }
            }

            // CR 702.175b, 607.2i: the marker, offered price and entry trigger are one occurrence.
            void OffspringMana()
            {
                if (keywords.Count != 1 || definitions.OfType<PrintedOffspringDef>().SingleOrDefault() is not { } printed
                    || PrintedOffspringFamily.ReadMana(printed.Price.Cost) is not { } cost)
                {
                    Report("Offspring has no supported typed cost to compare");
                    return;
                }

                checkedOffspring = true;
                Marker(OffspringAbility.Keyword, null, printed.Price.Cost);
                var expected = new OffspringPayment(row.Name, 0, cost);
                var actual = PrintedCastCosts.Offspring(card);
                if (actual is [var payment] && Matches(payment))
                    Count(found.Compared, "offspring mana");
                else
                    Report($"expected one linked Offspring payment for {printed.Price.Cost}");

                var live = Open().FirstOrDefault(t => t.Program is TriggerProgram.OffspringProgram program
                    && Matches(program.Payment) && t.CarriesOnlyItsProgram && IsOwnTrigger(card, t)
                    && card is Permanent bearer
                    && LiveBinding.Difference(OffspringAbility.Build(bearer, card.Owner!, expected, restored: null), t) is null);
                if (live is null) Report($"no installed Offspring trigger linked to {printed.Price.Cost}");
                else
                {
                    consumed.Add(live);
                    Count(found.Compared, "offspring trigger");
                }

                bool Matches(OffspringPayment payment) => payment.PrintedName == expected.PrintedName
                    && payment.Instance == expected.Instance && LiveBinding.SameMana(cost, payment.Cost);
            }

            void OptionalPrice(string name)
            {
                var family = new OptionalCastPriceFamily();
                if (family.Read(row, line.Text) is { } expected
                    && family.Define(expected) is [OptionalCastPriceDef price]
                    && card.Owner is { Game.Services: { } services } owner
                    && SpellDefinitionResolverFactory.Create(EmbeddedCardRepository.Shared, services)!
                        (card, owner, services.Stack)?.OptionalPrice == price)
                    Count(found.Compared, $"keyword: {name}");
                else Report($"the printed {name} price is missing");
            }

            // CR 702.120a: the casting definition supplies the additional cost per extra mode.
            void EscalateMana(string? printed, ManaCost? readCost)
            {
                printed ??= PrintedKeywordLines.Parse(line.Text).FirstOrDefault(k => k.Name == "Escalate")?.Parameter;
                if (printed is null || !printed.StartsWith('{'))
                {
                    Report("Escalate has no printed mana cost to compare");
                    return;
                }
                if (card.Owner is not { Game.Services: { } services } owner)
                {
                    Report("no game to resolve the installed Escalate cost");
                    return;
                }

                var spell = SpellDefinitionResolverFactory.Create(EmbeddedCardRepository.Shared, services)!
                    (card, owner, services.Stack);
                var installed = spell?.Escalate?.BuildPerModeCost(card);
                var actual = spell?.OptionalPrice is { Kind: OptionalPriceKind.Escalate, Costs: [CostDef.Mana mana] }
                    ? ManaCost.Parse(mana.Cost) : (installed as EscalateManaAdditionalCost)?.EscalateCost;
                if (readCost is null ? actual?.Equals(ManaCost.Parse(printed)) == true : LiveBinding.SameMana(readCost, actual))
                {
                    claimLine?.Invoke(line.Number);
                    Count(found.Compared, "escalate mana");
                    return;
                }

                var description = actual is null ? installed?.Description : $"Escalate {actual.ToBraceString()}";
                Report($"expected Escalate {printed}, found {description ?? "no installed cost"}");
            }

            // CR 702.37a: the price is on the static ability, not on the marker.
            void FaceDownCast(FaceDownCastDef? printed)
            {
                printed ??= PrintedKeywordLines.Parse(line.Text).Select(FaceDownCastDef.Read).FirstOrDefault(d => d is not null);
                var live = abilities.OfType<FaceDownCastAbility>().FirstOrDefault(a => !consumed.Contains(a)
                    && ReferenceEquals(a.Source, card) && ReferenceEquals(a.Controller, card.Owner) && a.Definition == printed);
                if (live is null) Report($"no installed face-down cast ability for {printed?.TurnUpCost.Cost ?? "a price with no frame"}");
                else
                {
                    consumed.Add(live);
                    Count(found.Compared, "face-down cast");
                }
            }

            bool Marker(string name, int? value, string? parameter = null)
            {
                claimLine?.Invoke(line.Number);
                var marker = line.Section.Kind == SectionKind.LevelBand
                    ? LevelerSections.BoundsOf(line.Section.Label) is { } band
                        ? ConstructedKeywordMarkers.FindLevelBand(abilities, consumed, card, side, band.Min, band.Max, name, value, parameter)
                        : null
                    : ConstructedKeywordMarkers.Find(abilities, consumed, card, side, Gate(line.Section), name, value, parameter);
                if (marker is null) Report($"no installed {name} occurrence{(value is null ? "" : $" for value {value}")}");
                else if (parameter is not null && marker.Parameter != parameter && (marker.Parameter is not null || value is null))
                    Report($"expected {name} marker cost {parameter}, found {marker.Parameter ?? "no printed parameter"}");
                else
                {
                    consumed.Add(marker);
                    Count(found.Compared, "keyword marker");
                    return true;
                }
                return false;
            }

            void KeywordTrigger(string name, int? value)
            {
                claimLine?.Invoke(line.Number);
                string? difference = null;
                foreach (var live in Open().Where(t => t.CarriesOnlyItsProgram))
                {
                    var expected = live.Program switch
                    {
                        TriggerProgram.KeywordProgram program when program.Value == value
                            && string.Equals(program.Keyword, name, StringComparison.OrdinalIgnoreCase) =>
                            program.Build(card, card.Owner!, Rebuilt),
                        TriggerProgram.FrameProgram { Keyword: { } tag } when card is Permanent bearer && value is null
                            && string.Equals(tag, name, StringComparison.OrdinalIgnoreCase) && KeywordTriggers.Has(name) =>
                            KeywordTriggers.Build(name, bearer, card.Owner!, value, Rebuilt),
                        _ => null,
                    };
                    if (expected is null) continue;
                    difference = LiveBinding.Difference(expected, live);
                    if (difference is not null) continue;
                    consumed.Add(live);
                    Count(found.Compared, "keyword trigger");
                    return;
                }
                Report($"no installed {name} trigger{(value is null ? "" : $" for value {value}")}" +
                    (difference is null ? "" : $": {difference}"));
            }

            void Cycling(CyclingDef definition)
            {
                claimLine?.Invoke(line.Number);
                checkedCycling = true;
                string? difference = null;
                foreach (var live in abilities.OfType<ActivatedAbility>().Where(a => !consumed.Contains(a)
                    && a.Definition is CyclingDef && FaceOfAbility(card, a) == side && card.PrintedSectionGate(a) == Gate(line.Section)))
                {
                    difference = CyclingDifference(definition, card, live);
                    if (difference is not null) continue;
                    consumed.Add(live);
                    Count(found.Compared, "cycling");
                    return;
                }
                Report($"{difference ?? "no installed cycling ability"}; expected {definition}");
            }

            void ZonedKeyword(ZoneKeywordDef definition)
            {
                claimLine?.Invoke(line.Number);
                var keyword = definition.Marker;
                Marker(keyword.Name, keyword.Value, definition.Parameter);
                var zone = ZoneKeywords.Family(keyword.Name)?.Zone;
                var live = abilities.OfType<ActivatedAbility>().FirstOrDefault(a => !consumed.Contains(a)
                    && a.Definition == definition && a.KeywordName == keyword.Name && a.ActivatedFrom == zone
                    && a.Source == card && a.Controller == card.Owner
                    && FaceOfAbility(card, a) == side && card.PrintedSectionGate(a) == Gate(line.Section));
                if (live is null)
                {
                    Report($"no installed {keyword.Name} ability with the printed parameter {definition.Parameter}");
                    return;
                }
                consumed.Add(live);
                Count(found.Compared, "zone keyword");
            }

            void Characteristic()
            {
                claimLine?.Invoke(line.Number);
                if (!Changeling.IsEveryCreatureType(card)) Report("the card is not every creature type");
                else Count(found.Compared, "changeling types");
            }

            void Equip(EquipDef definition)
            {
                claimLine?.Invoke(line.Number);
                string? difference = null;
                var matched = false;
                foreach (var live in abilities.OfType<EquipActivatedAbility>().Where(a => !consumed.Contains(a)
                    && FaceOfAbility(card, a) == side && card.PrintedSectionGate(a) == Gate(line.Section)))
                {
                    difference = EquipDifference(definition, card, live);
                    if (difference is not null) continue;
                    if (matched)
                    {
                        // A later printed occurrence can still claim this identical activation (CR 702.6).
                        (extraEquip ??= new(ReferenceEqualityComparer.Instance)).Add(live);
                        continue;
                    }
                    consumed.Add(live);
                    Count(found.Compared, "equip");
                    matched = true;
                }
                if (!matched) Report($"{difference ?? "no installed equip ability"}; expected {definition}");
            }

            IEnumerable<TriggeredAbility> Open() => triggers.Where(t => !consumed.Contains(t)
                && FaceOfAbility(card, t) == side && card.PrintedSectionGate(t) == Gate(line.Section));

            void Replay(bool untypedOnly)
            {
                var events = LineEvents.Of(Word.Replace(SelfReference.Normalise(LineText.Bare(line.Text), row), ""));
                if (events is null) Report("cannot distinguish the events of separate trigger sentences");
                else found.Replay.Add(new ReplayLine(line.Number, line.RecordText, side,
                    paragraph, claim.ProvedBy, Triggered: true, UntypedOnly: untypedOnly, Events: events));
            }

            void NotCompared(string key)
            {
                Count(found.NotCompared, key);
                found.NotComparedLines.Add((line.Number, key));
            }

            void Report(string detail) => found.Problems.Add($"{row.Name} (face {line.Face ?? row.Name}, {line.Section}) " +
                $"line {line.Number} [{line.RecordText}] {string.Join(",", claim.ProvedBy)}: {detail}");
        }

        if (extraEquip is not null)
            foreach (var extra in extraEquip.Where(a => !consumed.Contains(a)))
                found.Problems.Add($"{row.Name}: installed twice: equip {extra.EquipCost}");

        if (checkedCycling)
            foreach (var extra in abilities.OfType<ActivatedAbility>().Where(a => !consumed.Contains(a)
                && (a.Definition is CyclingDef || ZoneKeywords.Of(a)?.Name is ZoneKeywords.Cycling or ZoneKeywords.Typecycling)))
                found.Problems.Add($"{row.Name}: unmatched cycling installation");

        if (squadOrdinal > 0)
        {
            if (card.PrintedSquad.Length != squadOrdinal) found.Problems.Add($"{row.Name}: unmatched squad cost");
            if (abilities.OfType<KeywordAbility>().Any(marker => !consumed.Contains(marker)
                && ConstructedKeywordMarkers.IsOwn(marker, card, PrintedSquadDef.NameOfKeyword)))
                found.Problems.Add($"{row.Name}: unmatched squad marker");
        }

        if (checkedOffspring && abilities.OfType<KeywordAbility>().Any(marker => !consumed.Contains(marker)
            && ConstructedKeywordMarkers.IsOwn(marker, card, OffspringAbility.Keyword)))
            found.Problems.Add($"{row.Name}: unmatched Offspring marker");

        // A matching price must not hide a second marker after every printed Ward has taken its own (CR 113.2c).
        if (checkedWardMarkers.Count > 0)
            foreach (var extra in abilities.OfType<KeywordAbility>().Where(marker => !consumed.Contains(marker)
                && ConstructedKeywordMarkers.IsOwn(marker, card, Ward) && checkedWardMarkers.Contains(ScopeOf(marker))))
            {
                var price = extra.Parameter ?? extra.Arg?.ToString(CultureInfo.InvariantCulture) ?? "no printed cost";
                found.Problems.Add($"{row.Name}: unmatched Ward marker: {price}");
            }

        // A second installation of what a line already has would trigger twice for one printed ability (CR 603.2).
        var used = triggers.Where(consumed.Contains).Select(t => t.Program).ToArray();
        foreach (var extra in triggers.Where(t => !consumed.Contains(t)))
        {
            // CR 702.21a: WardTriggerWiring still tags its legacy stack-bound firing when it cannot supply a program.
            if (extra.Program is TriggerProgram.WardProgram
                || extra.Program is null && string.Equals(extra.KeywordName, Ward, StringComparison.OrdinalIgnoreCase))
            {
                if (IsOwnTrigger(card, extra) && checkedWard.Contains(ScopeOf(extra)))
                    found.Problems.Add($"{row.Name}: unmatched Ward installation: {extra.Program?.ToString() ?? extra.KeywordName}");
            }
            else if (squadOrdinal > 0 && IsOwnTrigger(card, extra)
                && (extra.Program is TriggerProgram.SquadProgram || extra.KeywordName == PrintedSquadDef.NameOfKeyword))
                found.Problems.Add($"{row.Name}: unmatched squad installation");
            else if (checkedOffspring && IsOwnTrigger(card, extra)
                && (extra.Program is TriggerProgram.OffspringProgram || extra.KeywordName == OffspringAbility.Keyword))
                found.Problems.Add($"{row.Name}: unmatched Offspring installation");
            else if (extra.Program is { } program && (used.Contains(program)
                || program is TriggerProgram.TextProgram text && typedLines.Contains((text.When, Sentence(text.Effect)))))
                found.Problems.Add($"{row.Name}: installed twice: {program}");
        }
        return found;

        (int Face, SectionGate? Gate) ScopeOf(IAbility ability) => (FaceOfAbility(card, ability), card.PrintedSectionGate(ability));
    }

    private static string? CyclingDifference(CyclingDef definition, Card source, ActivatedAbility live)
    {
        if (!ReferenceEquals(live.Source, source) || !ReferenceEquals(live.Controller, source.Owner)
            || live.GrantedFrom is not null || live.ActivatedFromId is not null)
            return "cycling is not the card's own activation";
        if (live.ActivatedFrom != ZoneType.Hand || live.AlsoActivatedFrom is not null || live.IsSorcerySpeed
            || live.OnceEachTurn || live.TimesEachTurn is not null || live.CanActivateCheck is not null || live.CanActivateCheckCtx is not null
            || live.KeywordName != definition.KeywordName || live.RequiresAttachment || live.TargetRequests.Count != 0
            || live.DamageDivision is not null || live.MinimumX != 0)
            return "cycling's permission, timing or targeting differs";
        if (live.Costs is not [var price, DiscardSelfCost { Cycling: true } discard] || !ReferenceEquals(discard.Self, source))
            return "cycling must pay the price, then discard its source as a cycling cost";
        if ((definition.Price, price) switch
        {
            (CostDef.Mana expected, ManaCostCost paid) => ManaCost.Parse(expected.Cost) != paid.Cost,
            (CostDef.Life expected, PayLifeCost paid) => expected.Amount != paid.Amount,
            _ => true,
        })
            return "cycling's price differs";
        if (definition.Quality.Count > 0)
            return live.Effects is [TypedCyclingFactory.SearchEffect search] && ReferenceEquals(search.Source, source)
                && search.Quality == definition.Quality ? null : "typecycling's search quality differs";
        if (live.Effects is not [ActivatedAbilityDef.BoundEffect draw] || !ReferenceEquals(draw.Source, source)
            || draw.Node != new EffectDef.Draw(QuantityDef.Of(1)))
            return "cycling must draw one card for the controller on resolution";
        return null;
    }

    private static void Count(Dictionary<string, int> counts, string key) =>
        counts[key] = counts.GetValueOrDefault(key) + 1;

    internal static SectionGate? Gate(LineSection section) => section.Kind switch
    {
        SectionKind.ClassLevel when int.TryParse(section.Label, CultureInfo.InvariantCulture, out var level) =>
            SectionGate.AtLevel(level),
        SectionKind.Case when section.Label == "Solved" => SectionGate.WhileSolved,
        _ => null,
    };

    /// <summary>The records the line's family proofs stand for.</summary>
    private static List<AbilityDef> Definitions(CardEntity row, PrintedLine line, CardRecordLine claim) =>
        Read(row, line, claim).Abilities;

    /// <summary>The records, and the spell ability, the line's family proofs stand for.</summary>
    internal static (List<AbilityDef> Abilities, SpellDef? Spell) Read(CardEntity row, PrintedLine line, CardRecordLine claim)
    {
        var definitions = new List<AbilityDef>();
        SpellDef? spell = null;
        foreach (var citation in claim.ProvedBy)
        {
            var open = citation.IndexOf('(');
            if (!citation.StartsWith(CardRecords.FamilyProofPrefix, StringComparison.Ordinal)
                || open <= CardRecords.FamilyProofPrefix.Length) continue;
            foreach (var family in ConstructedLines.CitationReaders[citation[CardRecords.FamilyProofPrefix.Length..open]])
            {
                if (family.Uncite(citation, row, line) is not { } reading || claim.Text != line.RecordText) continue;
                var (read, readSpell) = DefinitionGenerator.DefineReading(row, line, family, reading);
                spell ??= readSpell;
                // Alternative proofs may repeat an operation. Keep every occurrence within one
                // reading (CR 113.2c), comparing only against earlier proofs of the same line.
                if (definitions.Count == 0) definitions.AddRange(read);
                else definitions.AddRange(read.Where(d => !definitions.Contains(d)).ToArray());
            }
        }
        return (definitions, spell);
    }

    /// <summary>The first spell a citation of the line reads it as, with that reading, or null.</summary>
    internal static (LineReading Reading, SpellDef Spell)? SpellReading(CardEntity row, PrintedLine line, CardRecordLine claim)
    {
        foreach (var citation in claim.ProvedBy)
        {
            var open = citation.IndexOf('(');
            if (!citation.StartsWith(CardRecords.FamilyProofPrefix, StringComparison.Ordinal)
                || open <= CardRecords.FamilyProofPrefix.Length) continue;
            foreach (var family in ConstructedLines.CitationReaders[citation[CardRecords.FamilyProofPrefix.Length..open]])
            {
                if (family.Uncite(citation, row, line) is not { } reading) continue;
                if (DefinitionGenerator.DefineReading(row, line, family, reading).Item2 is { } spell) return (reading, spell);
            }
        }
        return null;
    }

    // The event and effect of a line the text binder reads (CR 603.1), from the printed words alone.
    private static (TextWhen When, string Effect)? TextOf(CardEntity row, PrintedLine line)
    {
        var text = Word.Replace(SelfReference.Normalise(LineText.Bare(line.Text), row), "");
        var comma = text.IndexOf(", ", StringComparison.Ordinal);
        if (comma < 0) return null;
        TextWhen? when = text[..comma] switch
        {
            "When ~ enters" => TextWhen.EntersSelf,
            "When ~ dies" => TextWhen.DiesSelf,
            "Whenever ~ attacks" => TextWhen.AttacksSelf,
            "Whenever ~ deals combat damage to a player" => TextWhen.DealsCombatDamageToAPlayerSelf,
            "At the beginning of your upkeep" => TextWhen.YourUpkeep,
            "At the beginning of your end step" => TextWhen.YourEndStep,
            "Whenever a land you control enters" or "Whenever a land enters under your control" =>
                TextWhen.LandEntersUnderYourControl,
            "Whenever another creature you control enters" or "Whenever another creature enters under your control" =>
                TextWhen.AnotherCreatureYouControlEnters,
            _ => null,
        };
        return when is { } known ? (known, Sentence(text[(comma + 2)..])) : null;
    }

    private static string Sentence(string effect) => LineText.Bare(effect).Trim().TrimEnd('.').TrimEnd();

    internal static string? Difference(TriggeredAbilityDef frame, Card card, TriggeredAbility live) =>
        !live.CarriesOnlyItsProgram ? "the ability holds more than its frame"
        : LiveBinding.Difference(frame.Build(card, card.Owner!, Rebuilt), live);

    private static string? EquipDifference(EquipDef definition, Card card, EquipActivatedAbility live)
    {
        var cost = ManaCost.Parse(definition.Cost);
        if (!ReferenceEquals(live.Source, card) || card is not Permanent) return "the source differs";
        if (live.EquipCost != cost || live.Costs is not [Costs.ManaCostCost paid] || paid.Cost != cost)
            return $"the cost differs: {live.EquipCost}";
        if (!live.IsSorcerySpeed || !live.AttachesSourceToTarget) return "the window or attachment differs";
        if (ActivationZone.Of(live) != ZoneType.Battlefield) return "the activation zone differs";
        if (!ReferenceEquals(live.Controller, card.Owner)) return "the controller differs";
        // CR 702.6a — the one request is the class's own "creature you control", with no restriction of the card's.
        if (live.Restricted || live.PricesItself
            || live.TargetRequests is not [var request] || !ReferenceEquals(request, live.TargetCreature))
            return "the attachment target or the cost's provider differs";
        var printed = new EquipActivatedAbility((Permanent)card, cost);
        if (!LiveBinding.Same(printed.TargetCreature, live.TargetCreature)) return "the attachment target differs";
        return live.Effects.Count == 1 && LiveBinding.Same(printed.Effects[0], live.Effects[0])
            ? null : "the effect differs";
    }
}
