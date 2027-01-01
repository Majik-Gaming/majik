using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.CardData.Parsing;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Simulation;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.CardData;

/// <summary>
/// #3839 — gives every card the keyword abilities it prints (CR 702), read
/// from the card data. The embedded seed carries no keyword list, so the
/// keywords come from the oracle text's keyword lines
/// (<see cref="PrintedKeywordLines"/>); an entity that does carry a
/// <see cref="CardEntity.Keywords"/> list (a hand-built test entity) uses that
/// list instead. Each keyword becomes a <see cref="KeywordAbility"/> marker
/// with its printed parameter (Ward {2}, Modular 1, Protection from Demons),
/// unless the card's factory already attached that keyword. Prowess, Undying
/// and Evoke also get their triggered ability (CR 702.108, 702.93, 702.74a)
/// unless the factory already wired it. Each printed Prowess instance has
/// its own trigger (CR 702.108b).
/// </summary>
public static class KeywordBinder
{
    private static void BindUncounterable(ICard card, CardEntity entity, Player controller)
    {
        var row = entity.CanonicalRow ?? entity;
        var front = row.Faces.FirstOrDefault();
        var oracle = string.IsNullOrWhiteSpace(row.OracleText) ? front?.OracleText : row.OracleText;
        var type = string.IsNullOrWhiteSpace(row.OracleText) ? front?.TypeLine : row.TypeLine;
        if (PrintedUncounterable.Reads(oracle, PrintedLines.IsClass(type))
            && !card.Abilities.OfType<KeywordAbility>().Any(KeywordMarkers.IsUncounterable))
            card.AddAbility(new KeywordAbility(KeywordMarkers.Uncounterable, card, controller));
    }

    private static void BindAttackRequirement(ICard card, CardEntity entity, Player controller)
    {
        // CR 604.1, 508.1d — the whole printed ability is intrinsic to this face.
        if (entity.OracleText?.Contains(AttackEachCombatFamily.Sentence, StringComparison.Ordinal) != true
            || !LineText.HasOneFace(entity) || !LineText.IsA(entity, "Creature")
            || card.Abilities.OfType<KeywordAbility>().Any(k =>
                string.Equals(k.Keyword, CombatAbilities.AttacksEachCombat, StringComparison.OrdinalIgnoreCase)))
            return;

        if (PrintedLines.Of(entity).Any(line => line is { Number: > 0, Face: null, IsModal: false, Section.Kind: SectionKind.None }
            && AttackEachCombatFamily.Matches(entity, line.Text)))
            card.AddAbility(new KeywordAbility(CombatAbilities.AttacksEachCombat, card, controller));
    }

    // CR 702.37a. The card data's keyword list names morph without its price, so the price is read off the printed
    // line. A definition card gets the same ability from its frame and never reaches this binder.
    private static void BindFaceDownCast(ICard card, CardEntity entity, Player controller)
    {
        if (entity.OracleText?.Contains("morph ", StringComparison.OrdinalIgnoreCase) != true
            || card.Abilities.OfType<FaceDownCastAbility>().Any()) return;

        foreach (var keyword in PrintedKeywordLines.Parse(entity.OracleText))
            if (Majik.Core.Definitions.FaceDownCastDef.Read(keyword) is { } frame)
                card.AddAbility(frame.CreateAbility(card, controller));
    }

    // CR 506.5, 509.1c — count each printed marker and the ones the factory already supplied.
    private static void BindCombatDeclarations(ICard card, CardEntity entity, Player controller)
    {
        foreach (var printed in CombatDeclarationFamily.PrintedMarkers(entity).GroupBy(marker => marker))
        {
            var have = card.Abilities.OfType<KeywordAbility>().Count(k =>
                string.Equals(k.Keyword, printed.Key, StringComparison.OrdinalIgnoreCase));
            for (var i = have; i < printed.Count(); i++)
                card.AddAbility(new KeywordAbility(printed.Key, card, controller));
        }
    }

    private static void BindBlockingRestrictions(ICard card, CardEntity entity, Player controller)
    {
        if (entity.OracleText is not { } text
            || (!text.Contains("can't b", StringComparison.Ordinal) && !text.Contains("can block only", StringComparison.Ordinal))
            || !BlockingRestrictionFamily.CanRead(entity)) return;

        // CR 509.1b, 613.1f — the marker is an intrinsic ability read at declaration.
        foreach (var line in PrintedLines.Of(entity))
        foreach (var marker in BlockingRestrictionFamily.MarkersFor(entity, line))
        {
            if (!card.Abilities.OfType<KeywordAbility>().Any(k => string.Equals(k.Keyword, marker, StringComparison.OrdinalIgnoreCase)))
                card.AddAbility(new KeywordAbility(marker, card, controller));
        }
    }

    /// <summary>#3892 — adds the printed protection unless the card already
    /// has a protection from each of its qualities.</summary>
    internal static void BindPrintedProtection(ICard card, string from)
    {
        var have = card.Abilities.OfType<ProtectionAbility>().SelectMany(p => p.Qualities).ToHashSet();
        // One ProtectionAbility per quality (CR 702.16g: "protection from X
        // and from Y" is two protection abilities).
        foreach (var token in Majik.Core.Rules.ProtectionQuality.Tokens(from))
        {
            if (have.Contains(Majik.Core.Rules.ProtectionQuality.ParseOne(token))) continue;
            card.AddAbility(new ProtectionAbility(token) { FromCardData = true });
        }
    }

    private static void BindCrewOrSaddle(
        Permanent card, CardEntity entity, Player controller, string keyword, int needed)
    {
        var crew = keyword.Equals("Crew", StringComparison.OrdinalIgnoreCase);
        if (!crew && !keyword.Equals("Saddle", StringComparison.OrdinalIgnoreCase)) return;
        var label = $"{(crew ? "Crew" : "Saddle")} {needed}";
        if (card.Abilities.OfType<ActivatedAbility>().Any(a => a.Label == label)) return;

        // CR 301.7a — a crewed Vehicle has its printed power and toughness. A
        // "*" no ability of the card defines would make it a 0/0, so such a
        // Vehicle is not given a crew ability.
        if (crew
            && ((!int.TryParse(entity.Power, out _) && card.CharacteristicPowerToughness?.Power is null)
                || (!int.TryParse(entity.Toughness, out _) && card.CharacteristicPowerToughness?.Toughness is null)))
            return;

        if (card.Controller == null) card.SetController(controller);
        card.AddAbility(crew
            ? CrewAndSaddle.Crew(card, controller, needed)
            : CrewAndSaddle.Saddle(card, controller, needed));
    }

    private static void BindNinjutsu(Permanent card, Player controller, PrintedKeyword kw)
    {
        var commander = kw.Name.Equals(Ninjutsu.CommanderKeyword, StringComparison.OrdinalIgnoreCase);
        if (!commander && !kw.Name.Equals(Ninjutsu.Keyword, StringComparison.OrdinalIgnoreCase)) return;
        // A ninjutsu cost that is not mana alone is not bound.
        if (kw.Parameter is not { } printed || !printed.StartsWith('{') || Ninjutsu.Of(card) is not null) return;
        card.AddAbility(Ninjutsu.Build(card, card.Owner ?? controller, Majik.Core.ValueObjects.ManaCost.Parse(printed), commander));
    }

    /// <summary>The keywords <paramref name="entity"/> prints.</summary>
    public static IReadOnlyList<PrintedKeyword> PrintedKeywords(CardEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var listed = ParseKeywordsArray(entity.Keywords);
        if (listed.Count == 0) return PrintedKeywordLines.Parse(entity.OracleText);
        var result = new List<PrintedKeyword>();
        foreach (var name in listed)
        {
            if (KeywordNames.TryCanonical(name, out var printed)
                && (!NeedsPrintedDetails(printed)
                    || printed == StormHelper.Keyword && string.IsNullOrWhiteSpace(entity.OracleText)))
                result.Add(new PrintedKeyword(printed, null, null));
        }
        // The keyword-name list has neither the number nor reliable occurrence counts.
        result.AddRange(PrintedKeywordLines.Parse(entity.OracleText)
            .Where(k => IsBoundByNumber(k.Name) || IsBloodthirst(k) || k.Name == PrintedManaWardDef.WardKeyword
                || k is { Name: Myriad.Keyword or StormHelper.Keyword or CascadeHelper.Keyword or Demonstrate.Keyword, Parameter: null }));
        return result;
    }

    private static bool NeedsPrintedDetails(string name) =>
        IsBoundByNumber(name) || BloodthirstReplacement.IsKeyword(name)
        || name is Myriad.Keyword or StormHelper.Keyword or CascadeHelper.Keyword or Demonstrate.Keyword or PrintedManaWardDef.WardKeyword;

    public static void Bind(ICard card, CardEntity entity, Player controller,
        ContinuousEffectsService? effects = null)
    {
        if (card == null) throw new ArgumentNullException(nameof(card));
        if (entity == null) throw new ArgumentNullException(nameof(entity));
        if (controller == null) throw new ArgumentNullException(nameof(controller));
        Majik.Core.Definitions.DefinitionRoute.Refuse(card, "the keyword binder");

        BindUncounterable(card, entity, controller);
        BindAttackRequirement(card, entity, controller);
        BindBlockingRestrictions(card, entity, controller);
        BindCombatDeclarations(card, entity, controller);
        BindFaceDownCast(card, entity, controller);
        var printedKeywords = PrintedKeywords(entity);
        List<PrintedKeyword>? numbered = null;
        if (card is Permanent permanent)
        {
            BindBloodthirst(permanent, printedKeywords, controller);
            if (entity.OracleText?.Contains("ard {", StringComparison.Ordinal) == true)
                BindPrintedManaWard(permanent, printedKeywords, controller);
        }
        var prowessCount = 0;
        var myriadCount = 0;
        var stormOrdinal = 0;
        var demonstrateOrdinal = 0;
        foreach (var kw in printedKeywords)
        {
            // CR 702.178a — the printed paragraph is the static grant that builds
            // its child. Its keyword identity comes from that same ability.
            if (kw.Name == SpeedRules.MaxSpeed || BloodthirstReplacement.IsKeyword(kw.Name)) continue;
            if (card is Permanent
                && (KeywordTriggers.RequiresValue(kw.Name)
                        && (BuiltCard.AsCreature(card) is not null || KeywordTriggers.IsOnAnyPermanent(kw.Name))
                    || HasNumberedMarker(kw.Name) && kw.Arg is not null))
            {
                (numbered ??= []).Add(kw);
                continue;
            }
            if (kw.Name == ProwessFactory.Keyword && ++prowessCount > 1) continue;
            var existing = card.Abilities.OfType<KeywordAbility>()
                .Where(k => string.Equals(k.Keyword, kw.Name, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (existing.Count == 0 || (kw.Arg is not null && existing.All(k => k.Arg != kw.Arg)))
            {
                // The data's parameter wins over a hand-typed marker without it
                // (a factory's bare "Ward" on a Ward {2} card).
                if (card is Card concrete)
                {
                    foreach (var stale in existing) concrete.RemoveAbility(stale);
                }
                card.AddAbility(new KeywordAbility(kw.Name, card, controller, kw.Arg)
                {
                    Parameter = kw.Parameter,
                    // A marker that replaces a factory's own keeps the factory's claim.
                    FromCardData = existing.Count == 0,
                });
            }

            // #3892 — CR 702.16: the printed "Protection from X" is bound from
            // the card data, one mechanism for every card; a factory does not
            // hand-wire it.
            if (kw.Printed.StartsWith("Protection from ", StringComparison.OrdinalIgnoreCase))
                BindPrintedProtection(card, kw.Printed["Protection ".Length..]);

            // #4485 — CR 702.122a / 702.171a: crew and saddle are activated
            // abilities, bound for every card that prints them.
            if (card is Permanent crewed && kw.Arg is { } needed)
                BindCrewOrSaddle(crewed, entity, controller, kw.Name, needed);

            // #4166 — CR 702.49a: ninjutsu is an activated ability that works
            // from the hand, bound for every card that prints it (Kaito, Bane
            // of Nightmares is a planeswalker).
            if (card is Permanent ninja) BindNinjutsu(ninja, controller, kw);

            if (kw.Name == Myriad.Keyword) myriadCount += kw.Parameter is null ? 1 : 0;
            else if (kw is { Name: StormHelper.Keyword, Parameter: null })
                BindKeywordTrigger(card, kw, controller, ++stormOrdinal);
            else if (kw is { Name: Demonstrate.Keyword, Parameter: null })
                BindKeywordTrigger(card, kw, controller, ++demonstrateOrdinal);
            else if (kw.Name != ProwessFactory.Keyword) BindKeywordTrigger(card, kw, controller);
        }
        if (myriadCount > 0 && BuiltCard.AsCreature(card) is { } myriadBearer)
        {
            // CR 702.116b. Each printed instance is a separate ability.
            if (myriadBearer.Controller is null) myriadBearer.SetController(controller);
            var existing = card.Abilities.OfType<TriggeredAbility>().Count(t => t.KeywordName == Myriad.Keyword);
            for (var i = existing; i < myriadCount; i++)
                card.AddAbility(KeywordTriggers.Build(Myriad.Keyword, myriadBearer, controller));
        }
        if (numbered is not null && card is Permanent numberedBearer)
            BindNumbered(numberedBearer, numbered, controller, effects, bindMarkers: true);
        if (prowessCount > 0 && effects is not null && BuiltCard.AsCreature(card) is { } bearer)
            BindProwess(bearer, prowessCount, controller, effects);

        // #4863 — CR 113.6, 602.2: the keywords that are activated abilities
        // of a card in its owner's hand or graveyard (cycling, transmute,
        // reinforce; unearth, embalm, eternalize, scavenge) are bound for
        // every card that prints them, a spell as well as a permanent.
        ZoneKeywords.Bind(card, controller, printedKeywords);
        // #5068 — and the abilities a card prints with an effect of its own
        // for those zones (channel, "exile this card from your graveyard").
        PrintedZoneAbilities.Bind(card, entity, controller);
    }

    /// <summary>
    /// The triggered ability <paramref name="kw"/> stands for (CR 702), put on
    /// <paramref name="card"/> unless it has it, for printed cards and tokens (CR 111.4).
    /// </summary>
    internal static void BindKeywordTrigger(ICard card, PrintedKeyword kw, Player controller, int ordinal = 1)
    {
        if (kw.Name is StormHelper.Keyword or Demonstrate.Keyword)
        {
            // CR 702.40b, 702.144a. Rebinding fills in printed occurrences and leaves grants independent.
            if (kw.Parameter is null && card.Abilities.OfType<TriggeredAbility>()
                .Count(trigger => trigger.KeywordName == kw.Name && !trigger.IsGranted) < ordinal)
                card.AddAbility(kw.Name == StormHelper.Keyword ? StormHelper.Build(card, controller) : Demonstrate.Build(card, controller));
            return;
        }

        // Some keyword triggers can be installed on any permanent (CR 702.83a, 702.93a).
        if (KeywordTriggers.IsOnAnyPermanent(kw.Name)
            && card is Permanent anyBearer && !HasKeywordTrigger(card, kw.Name))
        {
            if (anyBearer.Controller == null) anyBearer.SetController(controller);
            card.AddAbility(KeywordTriggers.Build(kw.Name, anyBearer, controller));
        }

        // Rules 702.92a, 702.163a, 702.182a. Bind these before the creature-only triggers.
        if (kw.Parameter is null && EquipmentEntry.PrintedToken(kw.Name) is { } entryToken
            && card is Permanent equipment && !HasKeywordTrigger(card, kw.Name))
            card.AddAbility(EquipmentEntry.Build(equipment, controller, kw.Name, entryToken));

        if (BuiltCard.AsCreature(card) is not { } creature) return;
        if (HasKeywordTrigger(card, kw.Name)) return;

        // Keywords that are triggered abilities beyond the marker.
        if (KeywordTriggers.Has(kw.Name))
        {
            // #4218, #5694 — CR 702.91a battle cry, 702.121a melee.
            if (creature.Controller == null) creature.SetController(controller);
            card.AddAbility(KeywordTriggers.Build(kw.Name, creature, controller));
        }
        else if (kw.Name.Equals("Mobilize", StringComparison.OrdinalIgnoreCase) && kw.Arg is { } mobilized)
        {
            // #4431 — CR 702.181a, one mechanism for every Mobilize N. A
            // "Mobilize X" has no number and is not bound.
            if (creature.Controller == null) creature.SetController(controller);
            Majik.Core.Keywords.MobilizeHelper.AttachTo(creature, mobilized);
        }
        else if (Costs.TurnCastPrice.ReadKind(kw.Name + " ") is { Brings: not Costs.PriceBrings.Nothing } price)
        {
            // CR 702.74a, 702.109a, 702.152a — what the keyword's price brings, each conditional on that price being paid.
            if (creature.Controller == null) creature.SetController(controller);
            if (Keywords.PaidPriceAbilities.IsAttached(creature, price)) return;
            foreach (var brought in Keywords.PaidPriceAbilities.BroughtTo(creature, controller, price))
                card.AddAbility(brought);
        }
    }

    // CR 702.21a. The legacy route and the definition route build the same ward.
    private static void BindPrintedManaWard(Permanent bearer, IReadOnlyList<PrintedKeyword> keywords, Player controller)
    {
        var printed = keywords.Select(PrintedManaWardDef.Read).OfType<PrintedManaWardDef>().ToArray();
        if (printed.Length == 0) return;

        // Preserve markers that describe a separately built nonmana or granted ward.
        var markers = bearer.AbilitiesOnUpFace.OfType<KeywordAbility>()
            .Where(marker => marker.Keyword == PrintedManaWardDef.WardKeyword && !marker.FromCountedGrant
                && (marker.Parameter is null || ManaCostFamily.IsFixedCost(marker.Parameter))).ToArray();
        if (!markers.Select(marker => marker.Parameter).SequenceEqual(printed.Select(ward => ward.Price.Cost)))
        {
            foreach (var marker in markers) bearer.RemoveAbility(marker);
            foreach (var ward in printed) bearer.AddAbility(ward.Marker(bearer, controller));
        }

        var existing = bearer.AbilitiesOnUpFace.OfType<TriggeredAbility>().Where(trigger => !trigger.IsGranted
            && trigger.Program is TriggerProgram.WardProgram
            {
                Kind: WardTriggerWiring.WardTriggerKind.SpellOrAbility,
                Payment: WardTriggerWiring.WardPayment.Mana,
            }).ToArray();
        if (existing.Select(trigger => ((TriggerProgram.WardProgram)trigger.Program!).Mana)
            .SequenceEqual(printed.Select(ward => ValueObjects.ManaCost.Parse(ward.Price.Cost))))
            return;

        foreach (var trigger in existing) bearer.RemoveAbility(trigger);
        foreach (var ward in printed) bearer.AddAbility(ward.Build(bearer, controller));
    }

    // A keyword whose printed instances each carry a number: the name list of a card has neither the number nor how often.
    private static bool IsBoundByNumber(string keyword) =>
        KeywordTriggers.RequiresValue(keyword) || HasNumberedMarker(keyword);

    private static bool HasNumberedMarker(string keyword) =>
        KeywordMarkers.IsNumbered(keyword) || keyword == Majik.Core.Definitions.EffectDef.Backup.Keyword;

    private static bool IsBloodthirst(PrintedKeyword keyword) =>
        BloodthirstReplacement.IsKeyword(keyword.Name) && (keyword.Parameter == "X"
            || keyword.Arg is >= 0 && keyword.Parameter is { } parameter && parameter.All(char.IsAsciiDigit));

    // CR 702.54c. A factory's marker and the same printed occurrence are one ability.
    private static void BindBloodthirst(Permanent card, IReadOnlyList<PrintedKeyword> printed, Player controller)
    {
        if (!printed.Any(IsBloodthirst)) return;
        var values = printed.Where(IsBloodthirst).Select(k => k.Arg).ToArray();
        var existing = card.AbilitiesOnUpFace.OfType<KeywordAbility>()
            .Where(k => BloodthirstReplacement.IsKeyword(k.Keyword) && !k.FromCountedGrant).ToArray();
        if (existing.All(BloodthirstReplacement.IsMarker) && values.SequenceEqual(existing.Select(k => k.Arg))) return;

        foreach (var marker in existing) card.RemoveAbility(marker);
        foreach (var value in values)
            card.AddAbility(BloodthirstReplacement.Marker(card, controller, value, fromCardData: true));
    }

    /// <summary>Reconcile the intrinsic multiset of numbered keywords: a marker for each printed instance (CR 702.164b),
    /// and its trigger for a keyword that is a triggered ability. A factory's marker and the same printed instance are one
    /// ability. A layer 6 grant has its own lifetime and instance (CR 613.1f).</summary>
    internal static void BindNumbered(Permanent bearer, IEnumerable<PrintedKeyword> printed, Player controller,
        ContinuousEffectsService? effects, bool bindMarkers)
    {
        var grants = (effects ?? bearer.ActiveEffects)?.GrantedAbilityObjects(bearer, includeCopied: false);
        var liveTriggers = bearer.Zone == ZoneType.Battlefield ? controller.Game?.Services.Triggers : null;
        foreach (var group in printed.GroupBy(k => k.Name, StringComparer.OrdinalIgnoreCase))
        {
            var values = group.Where(k => k.Arg is >= 0).ToArray();
            var instances = values.CountBy(k => k.Arg!.Value).ToDictionary();
            var missingMarkers = bindMarkers ? instances : null;
            // Reconcile only triggers this binder builds. Backup's entry frames are bound from
            // the paragraph by OracleTriggeredAbilityBinder, one per printed instance (CR 702.165a).
            var missingTriggers = KeywordTriggers.RequiresValue(group.Key) ? new Dictionary<int, int>(instances) : null;
            List<IAbility>? surplus = null;
            foreach (var ability in bearer.AbilitiesOnUpFace)
            {
                if (grants?.Contains(ability) == true) continue;
                if (missingTriggers is not null && ability is TriggeredAbility trigger
                    && string.Equals(trigger.KeywordName, group.Key, StringComparison.OrdinalIgnoreCase)
                    && !Consume(missingTriggers, trigger.KeywordValue))
                    (surplus ??= []).Add(trigger);
                if (missingMarkers is not null && ability is KeywordAbility marker
                    && string.Equals(marker.Keyword, group.Key, StringComparison.OrdinalIgnoreCase)
                    && !Consume(missingMarkers, marker.Arg))
                    (surplus ??= []).Add(marker);
            }
            if (surplus is not null)
            {
                foreach (var ability in surplus)
                {
                    bearer.RemoveAbility(ability);
                    if (ability is TriggeredAbility trigger) liveTriggers?.RetireTriggeredAbility(trigger);
                }
            }
            foreach (var kw in values)
            {
                var value = kw.Arg!.Value;
                if (missingMarkers is not null && Consume(missingMarkers, value))
                    bearer.AddAbility(new KeywordAbility(kw.Name, bearer, controller, value)
                    {
                        Parameter = kw.Parameter,
                        FromCardData = true,
                    });
                if (missingTriggers is not null && Consume(missingTriggers, value))
                {
                    var trigger = KeywordTriggers.Build(kw.Name, bearer, controller, value);
                    bearer.AddAbility(trigger);
                    liveTriggers?.RegisterTriggeredAbility(trigger);
                }
            }
        }
    }

    private static bool Consume(Dictionary<int, int> counts, int? value)
    {
        if (value is not { } number || counts.GetValueOrDefault(number) == 0) return false;
        counts[number]--;
        return true;
    }

    /// <summary>
    /// CR 702.108b. Reconcile the printed instances against the bearer's own
    /// triggers, including the abilities a token copy brings. A layer 6 grant
    /// adds an independent instance. Discard stale factory bindings (#3871).
    /// </summary>
    internal static void BindProwess(Permanent bearer, int printed, Player controller, ContinuousEffectsService effects)
    {
        var grants = bearer.Zone == ZoneType.Battlefield
            ? effects.GrantedAbilityObjects(bearer, includeCopied: false) : null;
        List<TriggeredAbility>? stale = null;
        var live = 0;
        foreach (var ability in bearer.AbilitiesOnUpFace)
        {
            if (ability is not TriggeredAbility trigger
                || !string.Equals(trigger.KeywordName, ProwessFactory.Keyword, StringComparison.OrdinalIgnoreCase)
                || grants?.Contains(trigger) == true) continue;
            if (ProwessFactory.PumpsOn(trigger, effects)) live++;
            else (stale ??= []).Add(trigger);
        }
        if (stale is not null)
            foreach (var dead in stale) bearer.RemoveAbility(dead);
        if (live >= printed) return;

        if (bearer.Controller is null) bearer.SetController(controller);
        for (var i = live; i < printed; i++)
            bearer.AddAbility(ProwessFactory.Build(bearer, effects));
    }

    private static bool HasKeywordTrigger(ICard card, string keyword) =>
        card.Abilities.OfType<TriggeredAbility>().Any(t =>
            string.Equals(t.KeywordName, keyword, StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<string> ParseKeywordsArray(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json == "[]")
        {
            return Array.Empty<string>();
        }

        try
        {
            var result = JsonSerializer.Deserialize<List<string>>(json);
            return (IReadOnlyList<string>?)result ?? Array.Empty<string>();
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }
    }
}
