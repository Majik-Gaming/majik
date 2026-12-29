using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DoneRecords;
using Majik.Core.Api.Tests.DoneRecords.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal enum ReadTime { Unknown, Layers, Offer, Pay, Mana, Resolve, Event, LookBack, PreCheck, Expiry }

internal readonly record struct ReadKey(string Reader, string Role, string Property, ReadTime Time)
{
    public override string ToString() => $"{Role}/{Property}/{Time}";
}

internal readonly record struct LineSlot(string Card, int Line, int Face, LineSection Section, string Citation, string Path);
internal sealed record ReadSlot(LineSlot Line, ReadKey Key, object? Node, bool Playable, string? Exclusion = null);

internal static class SecondEffectReads
{
    internal const string Tron = nameof(TronLandHelper);
    private const string Named = "named proofs";
    private const string OffBattlefield = "CR 109.2, 400.1 (off the battlefield, with no characteristic read)";
    private const string PlayerOnly = "CR 109.2, 608.2h (a count of players, life or cards in hand)";
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> Children = new();
    private static readonly CharacteristicSet[] Characteristics = Enum.GetValues<CharacteristicSet>()
        .Where(flag => flag is not (CharacteristicSet.None or CharacteristicSet.All)).ToArray();

    internal static IReadOnlyList<ReadSlot> Catalog(IReadOnlySet<string>? names = null)
    {
        var repo = EmbeddedCardRepository.Shared;
        var slots = new List<ReadSlot>();
        foreach (var (name, record) in CardRecords.All.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (names is not null && !names.Contains(name)) continue;
            if (repo.GetByName(name) is not { IsAnotherPrinting: false } card || card.Name != name) continue;
            // The published catalog counts complete, current records. Evidence also checks game admission.
            var playable = CardRecords.Judge(card, record) is null;
            var printed = PrintedLines.Of(card).ToDictionary(line => line.Number);
            foreach (var claim in record.Lines)
            foreach (var citation in claim.ProvedBy.DefaultIfEmpty(""))
            {
                printed.TryGetValue(claim.Line, out var line);
                var location = new LineSlot(name, claim.Line, line is null ? -1 : ConstructedLines.FaceOf(card, line.Face),
                    line?.Section ?? default, citation, "");
                if (line is null || line.RecordText != claim.Text)
                    slots.Add(Unknown(location, ReaderName(citation), "stale occurrence", playable));
                else if (claim.Line == 0)
                    slots.Add(new(location, new("characteristics", "printed frame", "none", ReadTime.Unknown),
                        null, playable, "CR 109.3, 201–208 (printed frame)"));
                else
                    slots.AddRange(ReadCitation(card, line, location, playable));
            }
        }
        return slots;
    }

    private static IEnumerable<ReadSlot> ReadCitation(CardEntity card, PrintedLine line, LineSlot location, bool playable)
    {
        var citation = location.Citation;
        var reader = ReaderName(citation);
        if (reader == Named)
        {
            if (citation is
                nameof(EldraziTronLandsInAGameTests) + "." + nameof(EldraziTronLandsInAGameTests.UrzasMine_MakesTwoWithBothOtherTronLands_OneOtherwise)
                or nameof(EldraziTronLandsInAGameTests) + "." + nameof(EldraziTronLandsInAGameTests.UrzasPowerPlant_MakesTwoWithBothOtherTronLands_OneOtherwise)
                or nameof(EldraziTronLandsInAGameTests) + "." + nameof(EldraziTronLandsInAGameTests.UrzasTower_MakesThreeWithBothOtherTronLands_OneOtherwise)
                or nameof(EldraziTronLandsInAGameTests) + "." + nameof(EldraziTronLandsInAGameTests.Tron_TheThreeLandsAlone_PaySevenMana_AndTwoOfThemDoNot))
            {
                var mana = location with { Path = Tron };
                // CR 605.3b: the lands are read as the mana ability immediately resolves.
                yield return new(mana, new(Tron, "operand/mana condition", "copy", ReadTime.Mana), Tron, playable);
                yield return new(mana, new(Tron, "operand/mana condition", "Subtypes", ReadTime.Mana), Tron, playable);
            }
            else yield return Unknown(location, Named, citation.Length == 0 ? "no citation" : citation, playable);
            yield break;
        }

        var matched = false;
        foreach (var family in ConstructedLines.CitationReaders[reader])
        {
            if (family.ReadCited(card, line, citation) is not { } reading) continue;
            matched = true;
            var (abilities, spell) = DefinitionGenerator.DefineReading(card, line, family, reading);
            for (var slot = 0; slot < abilities.Count; slot++)
                foreach (var read in Walk(abilities[slot], location with { Path = $"ability[{slot}]" }, family.Name, playable))
                {
                    yield return read;
                    if (read is ({ Key.Reader: "triggered", Node: TriggerDef.EntersSelf }
                        or { Key.Reader: "enters-tapped", Node: EntersTappedDef })
                        && location.Face >= 0 && location.Face < card.Print.Faces.Count)
                        foreach (var entry in EntryAbilitySecondEffects.Refine(read, card.Print.Faces[location.Face].Printed))
                            yield return entry;
                }
            if (spell is not null)
                foreach (var read in Walk(spell, location with { Path = "spell" }, family.Name, playable))
                    yield return read;
            if (abilities.Count == 0 && spell is null)
                yield return Unknown(location, family.Name, "no typed definition", playable);
        }
        if (!matched) yield return Unknown(location, reader, "citation no longer reads", playable);
    }

    private static string ReaderName(string citation)
    {
        if (!citation.StartsWith(CardRecords.FamilyProofPrefix, StringComparison.Ordinal)) return Named;
        var open = citation.IndexOf('(');
        return open < 0 ? citation : citation[CardRecords.FamilyProofPrefix.Length..open];
    }

    internal static IReadOnlyList<ReadSlot> Walk(object definition, LineSlot line, string reader, bool playable)
    {
        var slots = new List<ReadSlot>();
        Visit(definition, line.Path, "operand", ReadTime.Resolve);
        return slots;

        void Visit(object node, string path, string role, ReadTime time, ObjectFilter? expression = null)
        {
            var type = node.GetType();
            var location = line with { Path = path };
            var start = slots.Count;
            expression ??= node as ObjectFilter;
            // A new record type is read from its own file, ahead of the cases below (project item 358013513): a case for
            // it here would conflict with every other new one. The switch takes edits to its existing cases only.
            if (SecondEffectReadRegistry.All.TryGetValue(type, out var own))
            {
                var context = new ReadContext(slots, location, reader, playable, node, definition, role, time, expression, Visit);
                if (own.Read(node, ref context) == ReadFlow.Stop) return;
                (role, time) = (context.Role, context.Time);
            }
            else switch (node)
            {
                case AbilityDef.Keyword { Name: UndyingFactory.Keyword } when reader == "undying":
                    Add("source/undying", "counter cancellation", ReadTime.PreCheck);
                    return;
                case ContinuousEffectDef:
                    role = "operand/static selector"; time = ReadTime.Layers;
                    break;
                case Affected.Each each when each.ManaValue is not null:
                    Add(role + "/group", "ManaCost", time);
                    Add(role + "/group", "copy", time);
                    break;
                case TimingDef { If: null }:
                    Exclude("CR 602.5b, 602.5d, 307.1 (fixed activation window and limit)");
                    return;
                case TimingDef:
                    role = "operand/activation"; time = ReadTime.Offer;
                    break;
                case CostDef.Mana:
                    Exclude("CR 107.3, 118.1 (fixed or announced printed mana component)");
                    return;
                case TapManaDef { IsPlainTap: true }:
                    Exclude("CR 106.1, 605.3b (fixed mana output)");
                    return;
                case TapManaDef:
                    role = "operand/mana condition"; time = ReadTime.Mana;
                    break;
                case ManaOutputSet.CouldProduce reflected:
                    Add("operand/mana output", "copy", ReadTime.Mana);
                    Add("operand/mana output", "Types", ReadTime.Mana);
                    Add("operand/mana output", "Controller", ReadTime.Mana);
                    if (reflected.Lands == ReflectedLands.GateYouControl) Add("operand/mana output", "Subtypes", ReadTime.Mana);
                    if (reflected.Lands == ReflectedLands.BasicYouControl) Add("operand/mana output", "Supertypes", ReadTime.Mana);
                    return;
                case SuspendDef:
                    Add("source/suspend cast", "cost increase", ReadTime.Pay);
                    Add("source/suspend cast", "stack interaction", ReadTime.Resolve);
                    return;
                case StaticFlashbackGrantDef grant:
                    var grantRole = grant.DuringYourTurn ? "source/own-turn graveyard grant" : "source/graveyard grant";
                    Add(grantRole, "Controller", ReadTime.Offer);
                    Add(grantRole, "cost increase", ReadTime.Offer);
                    return;
                case EntersTappedDef:
                    Add("source/entry replacement", "Abilities", ReadTime.Event);
                    return;
                case EnchantCreatureFamily.EnchantCreatureDef
                {
                    Allowed: EnchantCreatureFamily.Host.CreatureYouControl
                        or EnchantCreatureFamily.Host.CreatureAnOpponentControls
                        or EnchantCreatureFamily.Host.CreatureYouDontControl,
                }:
                    Add("target/enchant host", "Controller", ReadTime.Resolve);
                    Add("operand/attachment", "Controller", ReadTime.PreCheck);
                    return;
                case RevealOrEntersTappedDef reveal:
                    Add("source/entry replacement", "Abilities", ReadTime.Event);
                    // CR 709.4, 712.8a, 715.4: the revealed card is read in the hand.
                    Add("operand/revealed card in Hand", "other faces", ReadTime.Event);
                    if (reveal.OrElse is not null)
                        slots.Add(Unknown(location, reader, "operand/reveal exception", playable));
                    return;
                // "Unless you control a Plains or Island": a copy, a changed subtype or a changed controller each
                // answer it differently (CR 305.7, 614.12, 707.2), and the land can lose the line itself.
                case EntersTappedUnlessDef when reader == "enters-tapped-unless-you-control":
                    Add("source/entry replacement", "Abilities", ReadTime.Event);
                    Add("operand/entry condition", "Subtypes", ReadTime.Event);
                    Add("operand/entry condition", "copy", ReadTime.Event);
                    Add("operand/entry condition", "Controller", ReadTime.Event);
                    return;
                case TargetSpec target:
                    var targetRole = reader == "triggered" && target.Filter is ZoneSelector { Zone: ZoneType.Battlefield }
                        ? TriggerTargetRole(target)
                        : "target";
                    if (target.Filter is ZoneSelector { Zone: ZoneType.Battlefield })
                        Add(targetRole, "zone identity", ReadTime.Resolve);
                    if (target.Filter is StackObjectSelector)
                        Add("target/stack entry", "entry identity", ReadTime.Resolve);
                    if (target.Rules.ControlledByRequest is not null)
                    {
                        Add("target/earlier target's controller", "Controller", ReadTime.Offer);
                        Add("target/earlier target's controller", "Controller", ReadTime.Resolve);
                    }
                    if (target.Rules.DistinctFromRequest is not null)
                        Add("target/earlier target", "zone identity", ReadTime.Offer);
                    if (target.EachOpponent)
                    {
                        Add("target/opponent seat", "Controller", ReadTime.Offer);
                        Add("target/opponent seat", "Controller", ReadTime.Resolve);
                    }
                    var firstFilterRead = slots.Count;
                    Visit(target.Filter, path + ".Filter", "target", ReadTime.Offer);
                    Visit(target.Filter, path + ".Filter", "target", ReadTime.Resolve);
                    if (targetRole != "target")
                    {
                        // Split the typed card-type reads as well as identity. Other properties keep their own keys.
                        for (var i = firstFilterRead; i < slots.Count; i++)
                        {
                            var filterRead = slots[i];
                            if (filterRead.Key.Role == "target/HasCardType")
                                slots[i] = filterRead with { Key = filterRead.Key with { Role = targetRole + "/HasCardType" } };
                        }
                    }
                    if (target.MaximumQuantity is { } ceiling)
                        Visit(ceiling, path + ".MaximumQuantity", "target ceiling", ReadTime.Offer);
                    if (target.CountIsX)
                    {
                        Add("target/exact count", "cost increase", ReadTime.Offer);
                        Add("target/exact count", "copy", ReadTime.Resolve);
                    }
                    return;
                case StackObjectSelector:
                    Add("target/stack entry", "copy", time);
                    return;
                case EffectDef.PutCounters { Who: Affected.ThisObject } put
                    when CardText.Families.CounterWords.Of(put.Counter) is { Kind: CardText.Families.CounterWordKind.Marker }:
                    Add("source/named counter placement", "counter replacement", ReadTime.Resolve);
                    break;
                case SourceSelector:
                    role = "source/selector";
                    break;
                case AttachedToSelector:
                    role = "operand/attachment";
                    break;
                // CR 709.4, 712.8a, 715.4: a split, double-faced or adventurer card off the battlefield is
                // another way to play, so a read of characteristics there has a second effect to be played beside.
                case ZoneSelector { Zone: not ZoneType.Battlefield } zone when ReadsCharacteristics(zone.Filter):
                    Add(role + "/card in " + zone.Zone, "other faces", time);
                    if (zone.Zone == ZoneType.Stack) Add(role + "/card in " + zone.Zone, "copy", time);
                    return;
                case EffectDef.CreatePredefinedTokens when reader == "zone-ability":
                    Add("token recipient", "Controller", ReadTime.Resolve);
                    return;
                case CostDef.Discard { Filter: { } filter } when ReadsCharacteristics(filter):
                    Add("resource/Discard", "other faces", ReadTime.Pay);
                    return;
                case CostZoneAmount { Zone: not ZoneType.Battlefield } amount
                    when amount.Filter is not null || amount.Measure != CostZoneMeasure.Count:
                    Add("resource/cost " + amount.Measure, "other faces", ReadTime.Pay);
                    return;
                case ZoneSelector { Zone: not ZoneType.Battlefield }:
                case CostDef.Discard:
                case CostZoneAmount { Zone: not ZoneType.Battlefield }:
                    Exclude(OffBattlefield);
                    return;
                // CR 107.3b, 707.10: X is 0 when the spell is cast without paying, and a copy keeps the original's.
                case QuantityDef.X:
                    Add("operand/announced X", "copy", time);
                    return;
                case QuantityDef.CastManaSpent:
                    Add("operand/cast payment", "copy", ReadTime.Resolve);
                    Add("operand/cast payment", "locked price", ReadTime.Resolve);
                    return;
                case QuantityDef.SourcePower when definition is TriggeredAbilityDef { Effect: EffectDef.Instructions }:
                    Add("source/power damage", "Power", ReadTime.Resolve);
                    Add("source/power damage", "counter replacement", ReadTime.Resolve);
                    Add("source/power damage", "zone identity", ReadTime.Resolve);
                    Add("source/power damage", "damage prevention", ReadTime.Resolve);
                    return;
                case QuantityDef.OpponentsAttackedThisTurn when role == "spell/cost filter":
                    Add("spell/cost history", "distinct opponents attacked", ReadTime.Pay);
                    return;
                case QuantityDef.OpponentsAttackedThisTurn when role == "target ceiling":
                    Add(role, "departed opponent", time);
                    return;
                case QuantityDef.OpponentsAttackedThisTurn when definition is TriggeredAbilityDef { Effect: EffectDef.ExileTopForPlay }:
                    Add("operand/attack history", "departed opponent", ReadTime.Resolve);
                    return;
                case EffectDef.CreatePredefinedTokens { Creator: not null }:
                    Add("operand/token creator", "copy targets", ReadTime.Resolve);
                    Add("operand/token creator", "player hexproof", ReadTime.Offer);
                    Add("operand/token creator", "departed player", ReadTime.Resolve);
                    break;
                case QuantityDef.Fixed or Quantity.Constant:
                    Exclude("CR 107.1, 608.2h (value fixed)");
                    return;
                case QuantityDef.Opponents or QuantityDef.HandSize or Quantity.LifeOfYou
                    or CostZoneAmount { Scope: CostZoneScope.Opponents, Filter: null }:
                    Exclude(PlayerOnly);
                    return;
                case CountedPowerToughnessDef { Power: Quantity.DistinctOf } or CountedPowerToughnessDef { Toughness: Quantity.DistinctOf }:
                    time = ReadTime.Layers;
                    break;
                case Quantity.DistinctOf { Measure: Quantity.DistinctMeasure.Name }:
                    role = "operand/count";
                    Add(role, "Name", time);
                    Add(role, "copy", time);
                    break;
                case QuantityDef.CountOf or Quantity.CountOf:
                    role = "operand/count";
                    break;
                case Quantity.GreatestPowerOf { Selector: ZoneSelector { Zone: ZoneType.Battlefield } }:
                    Add("operand/count", "Power", time);
                    Add("operand/count", "copy", time);
                    break;
                case Quantity.GreatestManaValueOf { Selector: ZoneSelector { Zone: ZoneType.Battlefield } }:
                    Add("operand/count", "ManaCost", time);
                    Add("operand/count", "copy", time);
                    break;
                case ConditionDef:
                    role += "/condition";
                    break;
                case CostDef:
                    role = "resource/" + type.Name; time = ReadTime.Pay;
                    if (node is CostDef.Sacrifice or CostDef.TapPermanents or CostDef.TapTotalPower)
                        Add(role, "Controller", time);
                    if (node is CostDef.TapPermanents or CostDef.TapTotalPower)
                        slots.Add(Unknown(location, reader, role + "/filter", playable));
                    break;
                case CostZoneAmount amount:
                    role = "resource/cost " + amount.Measure; time = ReadTime.Pay;
                    Add(role, "copy", time);
                    if (amount.Scope != CostZoneScope.All) Add(role, "Controller", time);
                    if (amount.Measure == CostZoneMeasure.ManaValue) Add(role, "ManaCost", time);
                    if (amount.Measure == CostZoneMeasure.Power || amount.MinimumPower is not null) Add(role, "Power", time);
                    break;
                case CostModifierDef modifier:
                    role = "spell/cost filter"; time = ReadTime.Pay;
                    if (modifier.Lifetime == ModifierLifetime.Battlefield) Add("source/cost modifier", "Controller", time);
                    break;
                case CostSpellFilter when role.StartsWith("spell/", StringComparison.Ordinal):
                    Add(role + "/" + type.Name, "chosen face", time);
                    break;
                case CostSpellFilter.Type or CostSpellFilter.PermanentCard:
                    Add(role + "/" + type.Name, "Types", time);
                    break;
                case CostSpellFilter.Subtype:
                    Add(role + "/" + type.Name, "Subtypes", time);
                    break;
                case CostSpellFilter.Supertype:
                    Add(role + "/" + type.Name, "Supertypes", time);
                    break;
                case CostSpellFilter.Color or CostSpellFilter.Monocolored or CostSpellFilter.Multicolored:
                    Add(role + "/" + type.Name, "Colors", time);
                    break;
                case CostSpellFilter.Except:
                    role += "/negated";
                    break;
                case CostSpellFilter when node is not (CostSpellFilter.Both or CostSpellFilter.Either):
                    slots.Add(Unknown(location, reader, role + "/" + type.Name, playable));
                    break;
                case TriggerDef.ObjectLeaves leaves:
                    role = leaves.OneOrMore ? "subject/batch" : "subject/per object"; time = ReadTime.LookBack;
                    Add(role, "simultaneous departure", time);
                    if (leaves.Whose != TriggerPlayer.APlayer) Add(role, "Controller", time);
                    break;
                case TriggerDef.ObjectEnters enters:
                    role = enters.OneOrMore ? "subject/batch" : "subject/per object"; time = ReadTime.Event;
                    if (enters.OneOrMore) Add(role, "simultaneous entry", time);
                    if (enters.Whose != TriggerPlayer.APlayer) Add(role, "Controller", time);
                    break;
                case TriggerDef.DiesSelf:
                    Add("source/death", "simultaneous departure", ReadTime.LookBack);
                    return;
                case TriggerDef.EntersSelf:
                    Add("source/entry", "Abilities", ReadTime.Event);
                    return;
                case TriggerDef.ObjectAttacks attacks:
                    role = "subject/per object"; time = ReadTime.Event;
                    if (attacks.Whose != TriggerPlayer.APlayer) Add(role, "Controller", time);
                    break;
                case TriggerDef:
                    slots.Add(Unknown(location, reader, "subject/" + type.Name, playable));
                    return;
                case EffectDef.LookAndDistribute distribution:
                    Add("operand/private library look", "library order", ReadTime.Resolve);
                    if (distribution.Remainder == EffectDef.LookRemainder.ChosenBottom)
                        Add("operand/private library look", "chosen bottom order", ReadTime.Resolve);
                    if (distribution.Remainder == EffectDef.LookRemainder.RandomBottom)
                        Add("operand/private library look", "random bottom order", ReadTime.Resolve);
                    if (distribution.Destinations.Contains(EffectDef.LookDestination.ExileForPlay))
                        Add("operand/play permission", "cast cost", ReadTime.Offer);
                    break;
                case EffectDef.Exile { MayExileSecondInOwnMain: true }:
                    Add("cast condition", "caster's own main phase", ReadTime.Resolve);
                    break;
                case EffectDef.ExileTopForPlay:
                    Add("operand/unpriced play permission", "alternative price", ReadTime.Offer);
                    Add("operand/unpriced play permission", "chosen face", ReadTime.Offer);
                    Add("operand/play permission", "zone identity", ReadTime.Expiry);
                    break;
                case GraveyardCastPermissionDef:
                    Add("source/cast permission", "alternative price", ReadTime.Offer);
                    Add("source/cast permission", "zone identity", ReadTime.Offer);
                    return;
                case EffectDef.GrantGraveyardFlashback:
                    const string flashbackRole = "operand/graveyard flashback grant";
                    Add(flashbackRole, "graveyard removal", ReadTime.Resolve);
                    Add(flashbackRole, "cost increase", ReadTime.Pay);
                    Add(flashbackRole, "live provider", ReadTime.Expiry);
                    Add(flashbackRole, "cast restriction", ReadTime.Offer);
                    return;
                case StaticFlashPermissionDef:
                    role = "spell/flash permission"; time = ReadTime.Offer;
                    Add("source/flash permission", "Controller", time);
                    Add("source/flash permission", "Abilities", time);
                    break;
                case LinkDef:
                    Add(role + "/link", "zone identity", time);
                    break;
                case DurationCondition duration:
                    Add(duration.Object == DurationObject.Source ? "source/duration" : "operand/duration",
                        duration.State.ToString(), ReadTime.Expiry);
                    return;
                case DurationDef when node.Equals(DurationDef.WhileAbilityExists):
                    Add("source/duration", "Abilities", ReadTime.Layers);
                    return;
                case DurationDef when node.Equals(DurationDef.UntilYouLoseControl):
                    Add("operand/duration", "Controller", ReadTime.Expiry);
                    return;
                case DurationDef when node is not DurationDef.Conditional:
                    Add("operand/duration", "expiry", ReadTime.Expiry);
                    return;
                case ObjectFilter filter when filter is not (ObjectFilter.And or ObjectFilter.Or or ObjectFilter.Not
                    or ObjectFilter.YouControlOne or ObjectFilter.YouControlSeveral or ObjectFilter.AnyOnTheBattlefield
                    or ObjectFilter.WithAttached or ObjectFilter.ReadAs or ObjectFilter.ExiledWithIt or ObjectFilter.LiveOnly):
                    if (filter is ObjectFilter.AnyObject or ObjectFilter.NotTheSource)
                    {
                        Exclude("CR 109.2, 400.7 (identity or zone membership)");
                        return;
                    }
                    if (filter.Reads != CharacteristicSet.None)
                    {
                        var leaf = role + "/" + type.Name;
                        if ((filter.Reads & ~CharacteristicSet.Controller) != 0) Add(leaf, "copy", time);
                        foreach (var characteristic in Characteristics)
                            if ((filter.Reads & characteristic) != 0) Add(leaf, characteristic.ToString(), time);
                    }
                    break;
                case ObjectFilter.Not:
                    role += "/negated";
                    break;
                case ObjectFilter.YouControlOne or ObjectFilter.YouControlSeveral:
                    role = "operand/condition";
                    Add(role, "Controller", time);
                    break;
                case ObjectFilter.AnyOnTheBattlefield:
                    role = "operand/condition";
                    break;
                case ObjectFilter.ExiledWithIt:
                    Add("operand/link", "zone identity", time);
                    Exclude(OffBattlefield);
                    return;
            }

            foreach (var property in Children.GetOrAdd(type, ChildProperties))
            {
                if (property.GetValue(node) is not { } child) continue;
                var next = path + "." + property.Name;
                if (child is IEnumerable items)
                {
                    var i = 0;
                    foreach (var item in items) Visit(item!, $"{next}[{i++}]", role, time, expression);
                }
                else if (node is TriggeredAbilityDef && property.Name == nameof(TriggeredAbilityDef.If))
                {
                    Visit(child, next, "operand/intervening", ReadTime.Event);
                    Visit(child, next, "operand/intervening", ReadTime.Resolve);
                }
                else if (node is TapManaDef && property.Name == nameof(TapManaDef.ActivationCondition))
                    Visit(child, next, role, ReadTime.Offer);
                else Visit(child, next, role, time, expression);
            }

            // An operation that holds nothing but fixed values still does something with them (a discover, a free
            // cast up to a mana value): it is unclassified, and its values being fixed does not exclude it.
            // A selector or filter that picks by identity alone is excluded for that, not unclassified.
            if (slots.Count == start
                || node is not (Selector or ObjectFilter) && slots.Skip(start).All(slot => slot.Exclusion is not null))
                slots.Add(Unknown(location, reader, role + "/" + type.Name, playable));

            void Add(string at, string property, ReadTime when) =>
                slots.Add(new(location, new(reader, at, property, when), (object?)expression ?? node, playable));
            void Exclude(string reason) =>
                slots.Add(new(location, new(reader, role + "/" + type.Name, "none", time), node, playable, reason));
        }
    }

    // CR 115.1d, 115.3, 603.3d, 608.2b: the source exclusion, optional number, and partial resolution
    // of a group need evidence beyond a required single target.
    private static string TriggerTargetRole(TargetSpec target)
    {
        var role = target.Rules.NotItsSource ? "target/another" : "target";
        if (target.Min == 0) role += target.Max > 1 ? "/up to several" : "/up to one";
        else if (target.Max > target.Min) role += "/one or several";
        else if (target.Max > 1) role += "/required group";
        return role;
    }

    private static bool ReadsCharacteristics(ObjectFilter filter) =>
        (filter.Reads & ~CharacteristicSet.Controller) != CharacteristicSet.None;

    // Traverse the immutable operation data, including the element types of definition sequences.
    private static PropertyInfo[] ChildProperties(Type type) => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.GetIndexParameters().Length == 0 && IsOperation(p.PropertyType)).ToArray();

    private static bool IsOperation(Type type) =>
        typeof(IDefinitionData).IsAssignableFrom(type) || typeof(Selector).IsAssignableFrom(type)
        || typeof(ObjectFilter).IsAssignableFrom(type) || typeof(CostAmount).IsAssignableFrom(type)
        || typeof(CostSpellFilter).IsAssignableFrom(type) || typeof(LayerPart).IsAssignableFrom(type)
        || typeof(Quantity).IsAssignableFrom(type) || typeof(PtFormula).IsAssignableFrom(type)
        || typeof(DurationDef).IsAssignableFrom(type) || typeof(Delegate).IsAssignableFrom(type)
        || type == typeof(DurationCondition) || type == typeof(ContinuousEffectDef) || type == typeof(TargetSpec)
        || type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(Seq<>)
            || type.GetGenericTypeDefinition() == typeof(System.Collections.Immutable.ImmutableArray<>))
            && IsOperation(type.GetGenericArguments()[0]);

    private static ReadSlot Unknown(LineSlot line, string reader, string role, bool playable) =>
        new(line, new(reader, role, "uncovered", ReadTime.Unknown), null, playable);
}
