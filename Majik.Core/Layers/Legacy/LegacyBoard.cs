using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using LiveGame = Majik.Core.Game.Game;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Layers.Legacy;

/// <summary>
/// A live game as the arguments of <see cref="LayerEngine.Compute"/>, with what
/// the capture found (structural step 6.2, #4584).
/// </summary>
/// <param name="Board">Every card of every zone before any effect, and the players.</param>
/// <param name="Effects">The effects in force that are not a static ability of an object of the board.</param>
/// <param name="OpaqueParts">How many legacy effects stand in the capture as an opaque part: the
/// count that the ports of steps 6.6 to 6.9 bring to zero.</param>
internal sealed record LegacyCapture(BoardState Board, IReadOnlyList<ActiveEffect> Effects, int OpaqueParts)
{
    internal IReadOnlyList<ManaCharacteristics.Effect> Uncertain { get; init; } = [];

    /// <summary>The characteristics of every object of the capture.</summary>
    public CharacteristicsView Compute() => LayerEngine.Compute(Board, Effects);
}

/// <summary>The type layer's actual order and membership, bound to the effects in the live service.</summary>
internal sealed record LiveTypeLayer(CharacteristicsView View, Dictionary<ObjectRef, List<LiveTypeLayer.Step>> Applications)
{
    internal readonly record struct Step(ContinuousEffect Effect, LayerPart Part);

    internal bool Includes(ContinuousEffect effect, ObjectRef target)
    {
        if (!Applications.TryGetValue(target, out var steps)) return false;
        foreach (var step in steps)
            if (ReferenceEquals(step.Effect, effect)) return true;
        return false;
    }

    internal void Apply(Permanent permanent, PermanentCharacteristics chars)
    {
        if (!Applications.TryGetValue(permanent.Ref, out var steps)) return;
        foreach (var step in steps)
        {
            if (step.Part is LayerPart.Type type)
                LiveDefinition.Apply(type.Change, chars, step.Effect.StaticAbilityOf as Permanent);
            else step.Effect.ApplyIn(Layer.Type, chars);
        }
    }
}

/// <summary>
/// The bridge from the legacy layer system to <see cref="LayerEngine"/>
/// (structural step 6.2, #4584): it reads a live game once and gives the board
/// and the effects in force as values. It is the only code of the layer engine
/// that reads a game, and it goes when the last effect class is ported and the
/// reads switch (steps 6.6 to 6.10).
///
/// <para>Every <see cref="ContinuousEffect"/> that changes characteristics and
/// is in force becomes an effect of the engine, in the sublayer of its declared
/// <see cref="Layer"/>:</para>
/// <list type="bullet">
///   <item>a <see cref="StaticAbilityEffect"/> whose source is on the battlefield
///   is a static ability <b>of that object</b>, so the engine finds it in the view
///   and an effect that removes the object's abilities stops it (CR 613.6); any
///   other effect is one a spell or ability created (CR 611.2);</item>
///   <item>an <see cref="IDefinedEffect"/> is data already and is taken as it is
///   (structural steps 6.6 to 6.8, #4588, #4589, #4590, #5158: every copy, control, type,
///   colour, keyword, "loses all abilities", and power and toughness effect of the engine);</item>
///   <item>every other class is an <see cref="LayerPart.Opaque"/> part: the set of
///   objects it affects is its own <see cref="ContinuousEffect.AppliesTo(Permanent)"/>,
///   asked when the part first applies, and what it does is its own
///   <see cref="ContinuousEffect.Apply(PermanentCharacteristics)"/> on the row of
///   the view so far. Both may read the live game: that is what a port removes.</item>
/// </list>
/// <para>An object's own characteristic-defining power and toughness and its own
/// "gets +N/+N" (<see cref="Permanent.CharacteristicPowerToughness"/>,
/// <see cref="Permanent.PowerToughnessModifier"/>) are static abilities of the
/// object too, in layers 7a and 7c.</para>
/// <para>What a row holds is what the legacy working set holds: name, mana cost,
/// colours, types, keywords, power and toughness, and the controller. The other
/// abilities of a card stay on the card object until its definition is data
/// (structural step 9).</para>
/// </summary>
internal static class LegacyBoard
{
    /// <summary>The zones a game keeps cards in (CR 400.1); the sideboard is outside the game.</summary>
    private static readonly ZoneType[] Zones =
        Enum.GetValues<ZoneType>().Where(z => z is not (ZoneType.None or ZoneType.Sideboard)).ToArray();
    private static readonly ZoneType[] BattlefieldOnly = [ZoneType.Battlefield];
    private static readonly ZoneType[] CombatZones = [ZoneType.Battlefield, ZoneType.Graveyard, ZoneType.Command];
    private static readonly LayerPart StartsInTypeLayer = new LayerPart.Type(TypeChange.Add());

    /// <summary>Reads <paramref name="game"/> as it is now. Call inside the game's scope.</summary>
    public static LegacyCapture Capture(LiveGame game) => Capture(game, null);

    /// <summary>The board as it would be with <paramref name="entry"/> made.</summary>
    internal static LegacyCapture CaptureAfter(LiveGame game, ZoneMoveIntent entry)
    {
        using var scope = game.EnterScope();
        return Capture(game, entry, replacements: null);
    }

    /// <summary>Project the public board at a combat declaration. Hidden zones contribute counts only (CR 400.2).</summary>
    internal static LegacyCapture CaptureForCombat(LiveGame game)
    {
        using var scope = game.EnterScope();
        return Capture(game, null, forCombat: true);
    }

    /// <summary>Read the battlefield during an ordered mana payment (CR 601.2g, 605.3a, 613).
    /// The projection changes board values only. Opaque effects leave their possible writes unknown.</summary>
    internal static ManaCharacteristics DuringManaPayment(LiveGame game, ManaPaymentState payment, Sublayer through)
    {
        using var scope = game.EnterScope();
        var captured = Capture(game, null, payment: payment, through: through);
        return new ManaCharacteristics(captured, through, captured.Uncertain);
    }

    /// <summary>The row a mana payment starts <paramref name="permanent"/> from, before any effect.</summary>
    internal static BoardObject PaymentRow(Permanent permanent, Player payer, ContinuousEffectsService layers) =>
        Captured.Of(permanent, ZoneType.Battlefield, payer, layers, null).ToBoardObject(null);

    private sealed class TypeOrigins
    {
        internal readonly Dictionary<AbilityDef, ContinuousEffect> Statics = new(ReferenceEqualityComparer.Instance);
        internal readonly List<ContinuousEffect> Created = [];
    }

    internal static LiveTypeLayer ReadTypeLayer(LiveGame game)
    {
        using var scope = game.EnterScope();
        var origins = new TypeOrigins();
        var capture = Capture(game, null, typeOrigins: origins);
        var (view, applications) = LayerEngine.ComputeThroughType(capture.Board, capture.Effects);
        var byRecipient = new Dictionary<ObjectRef, List<LiveTypeLayer.Step>>();
        foreach (var application in applications)
        {
            var effect = application.StaticAbility is { } ability ? origins.Statics[ability] : origins.Created[application.Created];
            var step = new LiveTypeLayer.Step(effect, application.Part);
            foreach (var recipient in application.Recipients)
            {
                if (!byRecipient.TryGetValue(recipient, out var steps)) byRecipient.Add(recipient, steps = []);
                steps.Add(step);
            }
        }
        return new(view, byRecipient);
    }

    /// <summary>CR 614.12. Run the usual layers against the entrant's prospective battlefield object.</summary>
    internal static ObjectCharacteristics? EntryCharacteristics(ZoneMoveIntent move, CharacteristicSet reads,
        ReplacementBus? replacements = null)
    {
        if (move.Card is not Permanent permanent || move.ToZone != ZoneType.Battlefield) return null;
        var game = Services.EntryCounters.EnteringController(move, permanent)?.Game;
        if (game is null) return null;
        var layers = game.Services.Effects;
        replacements ??= game.Services.Replacements;
        var ownStatics = EntryStaticsOf(permanent, move)?.Writes ?? CharacteristicSet.None;
        var fullBoard = (ownStatics & reads) != 0
            || WritesEntryFields(layers.EffectsWithoutSnapshots, permanent, reads)
            || WritesEntryFields(layers.NonlocalSnapshots, permanent, reads);
        var copy = CopyGifts.Latest(layers, permanent, asEntering: true);
        if (!fullBoard && copy is null && (move.KeywordsOnEntry.Count == 0 || (reads & CharacteristicSet.Abilities) == 0))
            return null;

        // CR 614.12. A token built from its own one-face snapshot needs its layer-1
        // value and the modifications to this intent. Other objects' isolated
        // snapshots cannot change that result. Use the same layer pass on one row.
        var local = !fullBoard && (copy is null || copy.Copy?.IsLocalTokenSnapshot == true)
            && ownStatics == CharacteristicSet.None
            && (reads & (CharacteristicSet.Power | CharacteristicSet.Toughness)) == 0;
        if (layers.TryReadEntry(move, replacements, local, out var cached)) return cached;
        var generation = layers.Generation;
        var registrations = replacements.RegistrationVersion;
        var capture = Capture(game, move, replacements, entryOnly: local, reuseEntryBoard: true);
        var projected = capture.Compute()[permanent.Ref];
        if (capture.OpaqueParts == 0 && generation == layers.Generation && registrations == replacements.RegistrationVersion)
            layers.RememberEntry(move, replacements, local, projected);
        return projected;
    }

    private static bool WritesEntryFields(IEnumerable<ContinuousEffect> effects, Permanent entrant, CharacteristicSet reads)
    {
        foreach (var effect in effects)
        {
            if (!effect.ChangesCharacteristics || !ContinuousEffectsService.CanWriteCharacteristicsOf(effect, entrant)) continue;
            if (effect is IDefinedEffect data)
            {
                var parts = data.Def.Parts;
                var part = 0;
                while (part < parts.Length && (parts[part].Changes & reads) == 0) part++;
                if (part == parts.Length) continue;
            }
            if (ReferenceEquals(effect.StaticAbilityOf, entrant)
                || ReferenceEquals((effect as IDefinedEffect)?.Anchor, entrant)
                || effect.IsLive())
                return true;
        }
        return false;
    }

    internal static bool EntryStaticsGrantKeyword(ZoneMoveIntent move, Permanent card, string keyword) =>
        EntryStaticsOf(card, move)?.GrantsKeyword(keyword) == true;

    // A counter can change a static's eligibility or the types other statics select.
    internal static bool EntryAbilitiesReadCounters(ZoneMoveIntent move, Permanent card, ContinuousEffectsService effects) =>
        (EntryStaticsOf(card, move)?.Writes ?? CharacteristicSet.None) != CharacteristicSet.None
        || CopyGifts.Latest(effects, card, asEntering: true) is not null
        || effects.EntryAbilitiesReadCounters();

    private static Definitions.EntryStaticAbilities? EntryStaticsOf(Permanent entrant, ZoneMoveIntent move)
    {
        if (entrant.IsFaceDown || entrant.Definition is not { } definition) return null;
        var ordinal = definition.Faces.Count == 1 ? 0 : move.EnteringFaceOrdinal;
        return definition.Faces[ordinal].EntryStatics;
    }

    /// <summary>CR 601.2a, 611.3a. The spell <paramref name="spell"/> would be, cast by
    /// <paramref name="caster"/>, with the abilities static abilities grant it on the stack; the same
    /// read for the offer and the cast. Null when no such grant is in force.
    /// <para>Every castable card is read several times for one offer, so the pass holds the spell
    /// and the permanents that grant to it, not the game: a grant on the stack selects by the spell alone
    /// (<see cref="SelectsBySpellAlone"/>, which a definition is refused without).</para></summary>
    internal static ObjectCharacteristics? CastCharacteristics(ICard spell, Player caster)
    {
        if (spell is not Card card || caster.Game is not { } game) return null;
        var layers = game.Services.Effects;
        var effects = layers.RegisteredEffects;
        List<Captured>? objects = null;
        // Asked of every cast: an index, so a game with no such grant allocates nothing.
        for (var i = 0; i < effects.Count; i++)
        {
            var effect = effects[i];
            if (StackGrantOf(effect) is not { } source) continue;
            objects ??= [Captured.Of(card, ZoneType.Stack, caster, layers, caster.Ref)];
            var holder = objects.Find(o => ReferenceEquals(o.Card, source));
            if (holder is null) objects.Add(holder = Captured.Of(source, source.Zone, caster, layers, null));
            holder.AddStatic((StaticAbilityEffect)effect, ((IDefinedEffect)effect).Def);
        }
        return objects is null ? null : LayerEngine.Compute(BoardOf(game, objects), [])[card.Ref];
    }

    /// <summary>The one permanent <paramref name="caster"/> controls that grants to spells on the
    /// stack, or null for none or several.</summary>
    internal static Permanent? OnlyStackGranter(Player caster)
    {
        if (caster.Game is not { } game) return null;
        Permanent? only = null;
        foreach (var effect in game.Services.Effects.RegisteredEffects)
        {
            if (StackGrantOf(effect) is not { } source || !ReferenceEquals(source.Controller, caster)) continue;
            if (only is not null && !ReferenceEquals(only, source)) return null;
            only = source;
        }
        return only;
    }

    // The permanent whose static ability grants to spells on the stack now. A static ability the
    // permanent has lost is not live (CR 613.1f, 613.8).
    private static Permanent? StackGrantOf(ContinuousEffect effect) =>
        effect is StaticAbilityEffect { Layer: Layer.Abilities, StaticAbilityOf: Permanent source }
            and IDefinedEffect { Def.Affects: ZoneSelector { Zone: ZoneType.Stack } }
        && effect.IsLive()
            ? source
            : null;

    /// <summary>Whether <paramref name="filter"/> reads only the spell and who controls it.</summary>
    internal static bool SelectsBySpellAlone(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And f => SelectsBySpellAlone(f.A) && SelectsBySpellAlone(f.B),
        ObjectFilter.Or f => SelectsBySpellAlone(f.A) && SelectsBySpellAlone(f.B),
        ObjectFilter.Not f => SelectsBySpellAlone(f.A),
        _ => filter is ObjectFilter.AnyObject or ObjectFilter.ControlledByYou or ObjectFilter.HasCardType
            or ObjectFilter.HasCardSubtype or ObjectFilter.HasCardSupertype or ObjectFilter.IsHistoricObject or ObjectFilter.HasColor,
    };

    private static LegacyCapture Capture(LiveGame game, ZoneMoveIntent? entry, ReplacementBus? replacements = null,
        TypeOrigins? typeOrigins = null, ManaPaymentState? payment = null, Sublayer through = Sublayer.PtSwitch, bool forCombat = false,
        bool entryOnly = false, bool reuseEntryBoard = false)
    {
        ArgumentNullException.ThrowIfNull(game);
        var layers = game.Services.Effects;

        var objects = new List<Captured>();
        var byRef = new Dictionary<ObjectRef, Captured>();
        // A bounded type inquiry reads the battlefield. A payment adds data
        // used by its reachable layer parts.
        var (zones, readsCommanders, countedZones) = entryOnly ? (Array.Empty<ZoneType>(), false, 0)
            : payment is not null ? ManaProjectionNeeds(layers.RegisteredEffects, payment, through)
            : forCombat ? (CombatZones, false, (1 << (int)ZoneType.Hand) | (1 << (int)ZoneType.Library))
            : (typeOrigins is null ? Zones : BattlefieldOnly, false, 0);
        Dictionary<PlayerRef, int>? omittedCommanderManaValues = null;
        var generation = layers.Generation;
        var priorBoard = reuseEntryBoard && layers.EntryBoard is { } boardRows && boardRows.Generation == generation
            ? boardRows : null;
        var newBoard = reuseEntryBoard && !entryOnly && priorBoard is null ? new EntryBoard(generation) : null;
        if (!entryOnly)
        {
            if (entry is not null && priorBoard is null && layers.EntryWork is { } work) work.BoardCaptures++;
            CaptureLiveCards();
            if (newBoard is not null && layers.Generation == generation) layers.EntryBoard = newBoard;
        }

        if (entry?.Card is Permanent entering && Services.EntryCounters.EnteringController(entry, entering) is { } controller)
        {
            var captured = Captured.Of(entering, ZoneType.Battlefield, controller, layers, controller.Ref, entry);
            if (!entering.IsFaceDown)
            {
                var registered = (replacements ?? game.Services.Replacements).All;
                for (var i = 0; i < registered.Count; i++)
                    if (registered[i] is IReplacementEffect<ZoneMoveIntent> ability &&
                        ReferenceEquals(ability.EntryAbilitySource, entering))
                        captured.AddEntryReplacement(i, ability);
            }
            objects.Add(captured);
            byRef.Add(entering.Ref, captured);
        }

        // CR 607.2a: a projection that captures no exile zone still has the cards a permanent's abilities read.
        for (var i = 0; !forCombat && i < objects.Count; i++)
            foreach (var linked in objects[i].ExiledWithIt)
            {
                if (linked is not Card card || byRef.ContainsKey(card.Ref)) continue;
                var captured = Captured.Of(card, ZoneType.Exile, card.Owner!, layers, null);
                objects.Add(captured);
                byRef.Add(card.Ref, captured);
            }

        var permanents = objects.Where(o => o.Permanent is not null).ToList();
        var created = new List<ActiveEffect>();
        List<DefinedEffect>? copies = null;
        List<ManaCharacteristics.Effect>? uncertain = null;
        var opaque = 0;
        IReadOnlyList<ContinuousEffect> effects = entryOnly ? layers.CopyEffectsOn((Permanent)entry!.Card) : layers.RegisteredEffects;
        foreach (var effect in effects)
        {
            if (typeOrigins is not null && effect.Layer > Layer.Type) continue;
            // Live callbacks are outside a public forecast. Its consumers keep the unchanged live values.
            if (forCombat && (effect is not IDefinedEffect dataForCombat || !dataForCombat.Def.Affects.CanProjectMana
                || effect is DefinedStaticEffect { HasOpaqueGrantCondition: true }
                || dataForCombat.Def.Parts.Any(part => part is LayerPart.Opaque))) continue;
            if (payment is not null)
            {
                if (!WritesThrough(effect, through)) continue;
                if (effect.StaticAbilityOf is { } staticSource
                    && (payment.Unavailable.Contains(staticSource)
                        || staticSource.Zone is ZoneType.Hand or ZoneType.Library
                        || !staticSource.IsPresentOnBattlefield && !effect.IsLive())
                    || !payment.Unavailable.IsEmpty && effect.TrackedCards.Any(payment.Unavailable.Contains)) continue;
                if (effect is DefinedEffect { Condition: { } duration })
                {
                    var holds = duration.HoldsDuringManaPayment(payment);
                    if (holds is null && effect.IsLive()) NoteUncertain(effect);
                    if (holds != true) continue;
                }
                if (effect is DefinedStaticEffect { HasOpaqueGrantCondition: true })
                {
                    NoteUncertain(effect);
                    continue;
                }
            }
            var appliesToEntry = ReferenceEquals(effect.StaticAbilityOf, entry?.Card)
                    && effect.StaticAbilityOf is Permanent { IsFaceDown: false };
            if (entry is { } move && effect is DefinedEffect { Anchor: { } target } defined && ReferenceEquals(target, move.Card))
            {
                // CR 400.7a, 614.12: a spell grant that follows the object supplies an
                // ability to the prospective permanent. A grant to the old object ends.
                if (defined.Copy is not null || BloodthirstReplacement.Grants(defined) || UnleashReplacement.Grants(defined)
                    || RiotReplacement.Grants(defined))
                {
                    if (defined.Copy is null && !defined.FollowsOntoBattlefieldFrom(move.FromZone)) continue;
                    appliesToEntry = !effect.TrackedObjectGone() && effect.IsActive();
                }
            }
            var projectedDefinition = payment is not null || typeOrigins is not null ? effect.PaymentDefinition : null;
            if (projectedDefinition is not null)
            {
                // CR 613.8: keep the actual type change in the pass. Other layer-four
                // selectors can depend on it, even when the payment only reads lands.
                if (!effect.HasCurrentObjectsAndAbility() || effect.Source is not { } projectedSource
                    || !byRef.TryGetValue(projectedSource.Ref, out var projectedBearer)) continue;
                if (effect is StaticAbilityEffect stat)
                {
                    if (effect.StaticAbilityOf is not null) AddStatic(projectedBearer, stat, projectedDefinition);
                }
                else if (effect.PaymentRecipient is { } recipient && byRef.ContainsKey(recipient.Ref))
                    AddCreated(new ActiveEffect(projectedDefinition, projectedSource.Ref, default, effect.Timestamp,
                        [recipient.Ref], ExpiresAt.Never), effect);
                continue;
            }
            if (payment is not null && effect is not IDefinedEffect)
            {
                if (effect.StaticAbilityOf is { IsPresentOnBattlefield: true } || effect.IsLive())
                    NoteUncertain(effect);
                continue;
            }
            if (!appliesToEntry && !effect.IsLive()) continue;
            var stamp = effect.Timestamp;

            if (!effect.ChangesCharacteristics) continue;

            // A copied static can register after its copy effect, including during entry. Capture
            // the layer 1 values once all the statics supplied by that copy have been seen.
            if (effect is DefinedEffect { Copy: not null, Anchor: not null } copy)
            {
                (copies ??= []).Add(copy);
                continue;
            }

            // #4588: an effect that is data goes to the engine as it is.
            if (effect is IDefinedEffect data)
            {
                if (payment is not null && !data.Def.Affects.CanProjectMana)
                {
                    NoteUncertain(effect);
                    continue;
                }
                if (effect.StaticAbilityOf is { } holder && byRef.TryGetValue(holder.Ref, out var holding))
                {
                    AddStatic(holding, (StaticAbilityEffect)effect, AsGivenFromTheTypeLayer(effect, holder, data.Def));
                    continue;
                }
                // CR 611.2c: bound to one object, its set is locked to it.
                if (data.Anchor is { } anchor && !byRef.ContainsKey(anchor.Ref)) continue;
                AddCreated(new ActiveEffect(
                    data.Def, data.Anchor?.Ref ?? default, data.You?.Ref ?? default, stamp,
                    data.Anchor is { } bound ? [bound.Ref] : null, ExpiresAt.Never), effect);
                continue;
            }

            opaque++;
            LayerPart part = new LayerPart.Opaque(
                SublayerOf(effect.Layer), effect.GetType().Name,
                (row, obj) => byRef.TryGetValue(obj.Ref, out var captured) ? Rewrite(effect, row, captured, stamp) : row);
            var def = new ContinuousEffectDef(new AffectedByLegacyEffect(effect, permanents), [part], DurationDef.Indefinite);

            if (effect.StaticAbilityOf is { } source && byRef.TryGetValue(source.Ref, out var bearer))
            {
                AddStatic(bearer, (StaticAbilityEffect)effect, def);
            }
            else
            {
                var from = effect.Source;
                AddCreated(new ActiveEffect(
                    def, from?.Ref ?? default, (from?.Controller ?? from?.Owner)?.Ref ?? default, stamp, null, ExpiresAt.Never), effect);
            }
        }

        var entryPlayerReads = GrantMutation.None;
        if (entry is { Card: Permanent projectedEntrant } && byRef.TryGetValue(projectedEntrant.Ref, out var enteringRow))
        {
            var statics = EntryStaticsOf(projectedEntrant, entry);
            enteringRow.AddEntryStatics(statics);
            if (statics is not null)
                foreach (var ability in statics.Abilities)
                    entryPlayerReads |= StaticPlayerPolicy.Reads(ability.Effect.Affects);
        }

        if (copies is not null)
            foreach (var copy in copies)
            {
                var source = copy.Anchor!.Ref;
                if (byRef.TryGetValue(source, out var holder))
                    AddCreated(new ActiveEffect(holder.DefinitionFor(copy), source, ((IDefinedEffect)copy).You?.Ref ?? default,
                        copy.Timestamp, [source], ExpiresAt.Never), copy);
            }

        if (entry is { KeywordsOnEntry: { Count: > 0 } given, Card: Permanent entrant } && byRef.ContainsKey(entrant.Ref))
            created.Add(new ActiveEffect(EntryKeywords.Grant(given), entrant.Ref, default,
                TimestampAuthority.ProspectiveEntry, [entrant.Ref], ExpiresAt.Never));

        var board = BoardOf(game, objects, omittedCommanderManaValues, payment,
            readsCommanders && payment!.Unavailable.Any(game.Commanders.IsCommander), HiddenZoneCounts(game, countedZones),
            prospectiveEntry: entry?.Card as Card, entryPlayerReads: entryPlayerReads, includeDepartedNames: !forCombat && !entryOnly);
        return new LegacyCapture(board, created, opaque) { Uncertain = uncertain ?? [] };

        void CaptureLiveCards()
        {
            // CR 112.2 — a spell is controlled by who put it on the stack, which a
            // card another player casts does not say (#5127).
            var spells = new Dictionary<ObjectRef, (PlayerRef Caster, int? CommanderManaValue)>();
            Dictionary<ObjectRef, PlayerRef>? controlBases = null;
            if (payment is not null)
                foreach (var effect in layers.RegisteredEffects)
                    if (effect is DefinedEffect { Control.WithoutThisLayer: { } original, Anchor: { } target } && effect.IsLive())
                        (controlBases ??= []).TryAdd(target.Ref, original.Ref);
            if (!entryOnly && !forCombat && typeOrigins is null && (payment is null || readsCommanders || zones.Contains(ZoneType.Stack)))
            {
                foreach (var cast in game.Services.Stack.BeingCast)
                {
                    if (cast.Card is not Card { HasLeftTheGame: false } proposed || ReferenceEquals(proposed, entry?.Card))
                        continue;
                    if (game.Commanders.IsCommander(proposed) && payment?.Unavailable.Contains(proposed) != true)
                    {
                        // CR 601.2a, 903.3e. Count the designated object as its proposed spell.
                        // Its original zone may still hold it, or it may have been lifted from the library.
                        if (byRef.ContainsKey(proposed.Ref)) continue;
                        var captured = Captured.Of(proposed, ZoneType.Stack, cast.Caster, layers, cast.Caster.Ref,
                            commanderManaValue: Rules.SpellManaValue.Of(cast));
                        objects.Add(captured);
                        byRef.Add(proposed.Ref, captured);
                    }
                    else
                    {
                        spells[proposed.Ref] = (cast.Caster.Ref, null);
                    }
                }
                foreach (var spell in game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>())
                    if (!spell.IsCopy && spell.Card is Card onStack)
                        spells[onStack.Ref] = (spell.Controller.Ref, game.Commanders.IsCommander(onStack) ? Rules.SpellManaValue.Of(spell) : null);
            }
            foreach (var player in game.Players)
            {
                foreach (var zone in zones)
                {
                    if (zone == ZoneType.Battlefield && priorBoard is not null)
                    {
                        foreach (var row in priorBoard.RowsOf(player))
                        {
                            if (ReferenceEquals(row.Card, entry?.Card) || byRef.ContainsKey(row.Card.Ref)) continue;
                            var rowCopy = row.CopyPrinted();
                            objects.Add(rowCopy);
                            byRef.Add(rowCopy.Card.Ref, rowCopy);
                        }
                        continue;
                    }
                    var zoneView = player.Zones.GetZone(zone);
                    var cards = zoneView.CardsView;
                    for (var i = 0; i < cards.Count; i++)
                    {
                        if (cards[i] is not Card card || byRef.ContainsKey(card.Ref)) continue;
                        var entrant = ReferenceEquals(card, entry?.Card);
                        var keepRow = zone == ZoneType.Battlefield && newBoard is not null;
                        if ((entrant && !keepRow) || payment?.Unavailable.Contains(card) == true) continue;
                        var captured = zone == ZoneType.Stack && spells.TryGetValue(card.Ref, out var spell)
                            ? Captured.Of(card, zone, player, layers, spell.Caster, commanderManaValue: spell.CommanderManaValue)
                            : Captured.Of(card, zone, player, layers,
                                zone == ZoneType.Battlefield && controlBases?.TryGetValue(card.Ref, out var initial) == true ? initial : null,
                                forCombat: forCombat);
                        if (keepRow)
                        {
                            newBoard!.Add(player, captured.CopyPrinted());
                            if (entrant) continue;
                        }
                        objects.Add(captured);
                        byRef.Add(card.Ref, captured);
                    }

                    // CR 601.2a, 903.3e. The projected library exposes the next
                    // card. Keep the omitted commander's mana value separately.
                    if (payment is not null || zone != ZoneType.Library || game.Commanders.Commanders.Count == 0
                        || zoneView is not Zone { HasProjectedCards: true } library) continue;
                    foreach (var physical in library.ActualCardsView)
                    {
                        if (physical is not Card { HasLeftTheGame: false } omitted || byRef.ContainsKey(omitted.Ref)
                            || ReferenceEquals(omitted, entry?.Card) || game.Commanders.Of(omitted) is not { } commander)
                            continue;
                        AddOmittedCommanderValue(new PlayerRef(commander.Owner), Rules.SpellManaValue.Of(omitted));
                    }
                }
            }

            // CR 903.3e. Keep only the value the layer needs when the commander is
            // outside the captured zones. A battlefield commander uses its row.
            if (readsCommanders)
                foreach (var player in game.Players)
                    foreach (var commander in game.CommanderCardsForEffects(player))
                        if (!byRef.ContainsKey(commander.Ref) && !payment!.Unavailable.Contains(commander))
                            AddOmittedCommanderValue(player.Ref, Rules.SpellManaValue.CurrentOf(commander, game.Services.Stack));
        }

        void AddOmittedCommanderValue(PlayerRef owner, int value)
        {
            omittedCommanderManaValues ??= [];
            omittedCommanderManaValues[owner] = Math.Max(omittedCommanderManaValues.GetValueOrDefault(owner), value);
        }

        void NoteUncertain(ContinuousEffect effect)
        {
            var data = effect as IDefinedEffect;
            var shape = data?.Def ?? effect.PaymentFootprint;
            var source = (data?.Anchor ?? effect.Source)?.Ref ?? default;
            var locked = effect is DefinedEffect { Anchor: { } target } ? ImmutableArray.Create(target.Ref)
                : (ImmutableArray<ObjectRef>?)null;
            var you = effect.StaticAbilityOf is not null ? (PlayerRef?)null : data?.You?.Ref;
            if (shape is null)
                (uncertain ??= []).Add(new(null, source, you, locked, SublayerOf(effect.Layer),
                    CharacteristicSet.All, CharacteristicSet.All, Opaque: true));
            else
                foreach (var part in shape.Parts)
                    if (part.Sublayer <= through)
                        (uncertain ??= []).Add(new(shape.Affects, source, you, locked, part.Sublayer,
                            part.Changes, part.Reads, Opaque: true, AbilityEdit: (part as LayerPart.Abilities)?.Change));
        }
        // CR 613.6: what a creature symbol gives (CR 722.2) belongs to an effect that started in layer 4, so "loses all
        // abilities" takes it only when it is later (CR 613.7). The part that changes no type is that start. A static
        // ability is given in layer 6 like any other: it is an ability of the object from then on.
        static ContinuousEffectDef AsGivenFromTheTypeLayer(ContinuousEffect effect, Permanent bearer, ContinuousEffectDef def)
        {
            if (effect is DefinedStaticEffect { SelfGrant: { } own })
                return own.StartsAt == Layer.Type ? new(def.Affects, [StartsInTypeLayer, .. def.Parts], def.Duration) : def;
            return effect.RequiredAbility is { Ability: var marker } && bearer.SelfGrantOf(marker) is { StartsAt: Layer.Type }
                ? new(Selector.Source, [StartsInTypeLayer, new LayerPart.Abilities(AbilityChange.Add(new AbilityDef.Static(def)))], def.Duration)
                : def;
        }
        void AddCreated(ActiveEffect definition, ContinuousEffect effect)
        {
            created.Add(definition);
            typeOrigins?.Created.Add(effect);
        }

        void AddStatic(Captured holder, StaticAbilityEffect effect, ContinuousEffectDef definition)
        {
            var ability = holder.AddStatic(effect, definition);
            typeOrigins?.Statics.Add(ability, effect);
        }
    }

    private static (ZoneType[] Zones, bool ReadsCommanders, int CountedZones) ManaProjectionNeeds(
        IReadOnlyList<ContinuousEffect> effects, ManaPaymentState payment, Sublayer through)
    {
        var zones = 1 << (int)ZoneType.Battlefield;
        var readsCommanders = false;
        var countedZones = 0;
        int previous;
        do
        {
            previous = zones;
            foreach (var effect in effects)
            {
                var source = effect.StaticAbilityOf;
                if (source is not null && (source.Zone is ZoneType.Hand or ZoneType.Library || payment.Unavailable.Contains(source))
                    || !WritesThrough(effect, through)
                    || ((effect as IDefinedEffect)?.Def ?? effect.PaymentDefinition) is not { } definition
                    || !AffectsCapturedZone(definition)
                    || source is not { IsPresentOnBattlefield: true } && !effect.IsLive()) continue;
                if (source is not null) zones |= 1 << (int)source.Zone;
                Include(definition);
            }
        } while (previous != zones);
        return (zones == 1 << (int)ZoneType.Battlefield ? BattlefieldOnly : Zones.Where(Includes).ToArray(),
            readsCommanders, countedZones);

        bool Includes(ZoneType zone) => (zones & (1 << (int)zone)) != 0;

        bool AffectsCapturedZone(ContinuousEffectDef definition) => definition.Affects.CanProjectMana
            && (definition.Affects is not ZoneSelector selected || Includes(selected.Zone));

        void Include(ContinuousEffectDef definition)
        {
            if (!AffectsCapturedZone(definition)) return;
            FilterQuantities(definition.Affects switch
            {
                SourceSelector source => source.Filter,
                ZoneSelector zone => zone.Filter,
                AttachedToSelector attached => attached.Filter,
                _ => null,
            });
            foreach (var part in definition.Parts)
            {
                if (part.Sublayer > through) continue;
                if (ManaCharacteristics.FormulaOf(part) is { } formula)
                {
                    Quantities(formula.Power);
                    Quantities(formula.Toughness);
                }
                if (part is LayerPart.Copy copy)
                    foreach (var ability in copy.Spec.Values.Abilities)
                        if (ability.Def is AbilityDef.Static carried) Include(carried.Effect);
                if (part is LayerPart.Abilities { Change: AbilityChange.AddAbilities grant })
                    foreach (var ability in grant.Added)
                        if (ability is AbilityDef.Static gained) Include(gained.Effect);
            }
        }

        void FilterQuantities(ObjectFilter? filter)
        {
            switch (filter)
            {
                case ObjectFilter.GraveyardQuantity:
                    // The projection must hold the actual graveyards even when other moves are prospective.
                    zones |= 1 << (int)ZoneType.Graveyard;
                    break;
                case ObjectFilter.And(var left, var right):
                    FilterQuantities(left);
                    FilterQuantities(right);
                    break;
                case ObjectFilter.Or(var left, var right):
                    FilterQuantities(left);
                    FilterQuantities(right);
                    break;
                case ObjectFilter.Not(var inner):
                    FilterQuantities(inner);
                    break;
                case ObjectFilter.ReadAs(_, var condition):
                    FilterQuantities(condition);
                    break;
            }
        }

        void Quantities(Quantity? quantity)
        {
            if (quantity is Quantity.GreatestCommanderManaValueOfYou) readsCommanders = true;
            if (payment.Unavailable.IsEmpty && quantity is Quantity.CountOf { PublicHiddenCount: { } hidden })
            {
                countedZones |= 1 << (int)hidden.Zone;
                return;
            }
            var selector = quantity switch
            {
                Quantity.CountOf count => count.Selector,
                Quantity.CardTypesOf types => types.Selector,
                Quantity.ManaValuesOf values => values.Selector,
                Quantity.DistinctOf distinct => distinct.Selector,
                Quantity.BasicLandTypesOf types => types.Selector,
                Quantity.GreatestPowerOf power => power.Selector,
                Quantity.GreatestManaValueOf greatest => greatest.Selector,
                Quantity.TotalManaValueOf total => total.Selector,
                _ => null,
            };
            if (payment.Unavailable.IsEmpty && selector is ZoneSelector { CanProjectMana: true } selected)
                zones |= 1 << (int)selected.Zone;
            if (quantity is Quantity.Sum(var first, var second))
            {
                Quantities(first);
                Quantities(second);
            }
            if (quantity is Quantity.Negated(var inner)) Quantities(inner);
            if (quantity is Quantity.AtLeastZero(var unclamped)) Quantities(unclamped);
            if (quantity is Quantity.Product(var each, _)) Quantities(each);
        }
    }

    private static IReadOnlyDictionary<ZoneType, IReadOnlyDictionary<PlayerRef, int>>? HiddenZoneCounts(LiveGame game, int zones)
    {
        if (zones == 0) return null;
        var counts = new Dictionary<ZoneType, IReadOnlyDictionary<PlayerRef, int>>();
        foreach (var zone in Zones)
            if ((zones & (1 << (int)zone)) != 0)
                counts.Add(zone, game.Players.ToDictionary(player => player.Ref, player => player.Zones.GetZone(zone).CardsView.Count));
        return counts;
    }

    private static bool WritesThrough(ContinuousEffect effect, Sublayer through)
    {
        if (!effect.ChangesCharacteristics) return false;
        var definition = (effect as IDefinedEffect)?.Def ?? effect.PaymentDefinition;
        if (definition is null) return SublayerOf(effect.Layer) <= through;
        foreach (var part in definition.Parts)
            if (part.Sublayer <= through) return true;
        return false;
    }

    private static BoardState BoardOf(LiveGame game, List<Captured> objects,
        IReadOnlyDictionary<PlayerRef, int>? omittedCommanderManaValues = null, ManaPaymentState? payment = null,
        bool hasUnprojectedCommanderMoves = false,
        IReadOnlyDictionary<ZoneType, IReadOnlyDictionary<PlayerRef, int>>? hiddenZoneCounts = null,
        Card? prospectiveEntry = null, GrantMutation entryPlayerReads = GrantMutation.None, bool includeDepartedNames = true) =>
        new(objects.Select(o => o.ToBoardObject(payment)), game.Players.Select(p => CapturePlayer(game, p, payment, prospectiveEntry, entryPlayerReads)))
        {
            ActivePlayer = game.Services.Effects.ActivePlayer?.Ref,
            TeamsByPlayer = game.TeamsByPlayer,
            IsManaProjection = payment is not null,
            HasUnprojectedManaMoves = payment?.Unavailable.IsEmpty == false,
            HasUnprojectedCommanderMoves = hasUnprojectedCommanderMoves,
            CreatureTypes = EveryCreatureType.Value,
            DepartedNames = includeDepartedNames ? game.Memory.DepartedNames() : null,
            OmittedCommanderManaValues = omittedCommanderManaValues,
            HiddenZoneCounts = hiddenZoneCounts,
            ProspectiveEntry = prospectiveEntry?.Ref,
        };

    private static BoardPlayer CapturePlayer(LiveGame game, Player player, ManaPaymentState? payment, Card? entering, GrantMutation entryPlayerReads)
    {
        var paying = ReferenceEquals(player, payment?.Payer);
        var turn = game.Services.TurnState;
        var snapshot = new BoardPlayer(player.Ref, paying ? payment!.Life - payment.Damage : player.LifeTotal,
            player.SpellsCastThisTurn, paying ? payment!.Pool.Counts : player.ManaPool.Counts, player.HasMaxSpeed,
            player.PoisonCounters > 0, ReferenceEquals(game.Monarch, player), player.HasCitysBlessing,
            turn.NonlandEntriesOf(player))
        {
            IsInGame = player.IsInGame,
            CompletedDungeon = Abilities.DungeonConditions.CompletedAny(player),
            HoldsInitiative = ReferenceEquals(game.Initiative, player),
        };
        const GrantMutation extended = GrantMutation.Hand | GrantMutation.Poison | GrantMutation.Draws | GrantMutation.SpellsCast;
        if (((game.Services.Effects.PlayerFactReads | entryPlayerReads) & extended) == 0) return snapshot;
        // CR 614.12. The projected entrant has already left its old zone.
        var hand = player.Zones.Hand.Count - (ReferenceEquals(entering?.HeldBy, player.Zones.Hand) ? 1 : 0);
        if (payment is { Unavailable.IsEmpty: false })
            foreach (var card in payment.Unavailable)
                if (player.Zones.Hand.CardsView.Contains(card)) hand--;
        return new BoardPlayerFacts(snapshot, hand, player.PoisonCounters, turn.CardsDrawnByPlayer(player),
            turn.InstantOrSorcerySpellsCastByPlayer(player), turn.NoncreatureSpellsCastByPlayer(player), turn.HistoricSpellsCastByPlayer(player));
    }

    private static readonly Lazy<ImmutableHashSet<CardSubtype>> EveryCreatureType =
        new(() => CreatureTypes.AllSubtypes.ToImmutableHashSet());

    private static Sublayer SublayerOf(Layer layer) => layer switch
    {
        Layer.Copy => Sublayer.Copy,
        Layer.Control => Sublayer.Control,
        Layer.Text => Sublayer.Text,
        Layer.Type => Sublayer.Type,
        Layer.Color => Sublayer.Color,
        Layer.Abilities => Sublayer.Abilities,
        Layer.PT_SetBase => Sublayer.PtSet,
        Layer.PT_Modify => Sublayer.PtModify,
        Layer.PT_Switch => Sublayer.PtSwitch,
        // No registered effect declares layer 7a (PowerToughnessSublayerGuardTests): only a
        // characteristic-defining ability applies there (CR 613.4a), and that is an ability
        // of the object, captured below.
        _ => throw new ArgumentOutOfRangeException(nameof(layer), layer, "No registered effect applies in this layer (CR 613.1, 613.4a)."),
    };

    /// <summary>
    /// One legacy effect applied to one row: the row as the legacy working set,
    /// the effect's own <c>Apply</c>, and the working set back as a row.
    /// </summary>
    private static ObjectCharacteristics Rewrite(ContinuousEffect effect, ObjectCharacteristics row, Captured obj, Timestamp stamp)
    {
        // The legacy pipeline gives a power and toughness slot to an object of
        // the creature class and to one that layers 1 to 4 made a creature
        // (0/0, or the printed numbers of a Vehicle, CR 301.7a).
        CreatureCharacteristics? creature = obj.HasCreatureRow || row.Is(CardType.Creature)
            ? new CreatureCharacteristics { Power = row.Power ?? 0, Toughness = row.Toughness ?? 0 }
            : null;
        var chars = creature ?? new PermanentCharacteristics();
        chars.Names = row.Names;
        chars.ManaCost = row.ManaCost;
        foreach (var type in row.Types) chars.Types.Add(type);
        foreach (var subtype in row.Subtypes) chars.Subtypes.Add(subtype);
        foreach (var supertype in row.Supertypes) chars.Supertypes.Add(supertype);
        foreach (var color in row.Colors) chars.Colors.Add(color);
        foreach (var ability in row.Abilities)
            if (ability.Def.NameAsKeyword is { } keyword) chars.Keywords.Add(keyword);

        effect.Apply(chars);

        var abilities = row.Abilities.RemoveAll(a => a.Def.NameAsKeyword is { } keyword && !chars.Keywords.Contains(keyword));
        foreach (var keyword in chars.Keywords)
            if (!row.HasKeyword(keyword)) abilities = abilities.Add(AbilityInstance.Granted(new AbilityDef.Keyword(keyword), stamp));

        return row with
        {
            Names = chars.Names,
            ManaCost = chars.ManaCost,
            Types = row.Types.SetEquals(chars.Types) ? row.Types : chars.Types.ToImmutableHashSet(),
            Subtypes = row.Subtypes.SetEquals(chars.Subtypes) ? row.Subtypes : chars.Subtypes.ToImmutableHashSet(),
            Supertypes = row.Supertypes.SetEquals(chars.Supertypes) ? row.Supertypes : chars.Supertypes.ToImmutableHashSet(),
            Colors = row.Colors.SetEquals(chars.Colors) ? row.Colors : chars.Colors.ToImmutableHashSet(),
            Abilities = abilities,
            Power = creature is null ? row.Power : creature.Power,
            Toughness = creature is null ? row.Toughness : creature.Toughness,
        };
    }

    /// <summary>
    /// An object's own power and toughness abilities as static abilities, bound to
    /// <paramref name="bearer"/>: the card's, or the ones a copy effect gives it.
    /// </summary>
    internal static IEnumerable<AbilityInstance> OwnPowerToughness(
        CharacteristicPowerToughness? defining, PowerToughnessModifier? modifier,
        Permanent bearer, ContinuousEffectsService? layers)
    {
        if (defining is not null)
        {
            // CR 604.3, 613.4a: it defines the numbers in every zone, in layer 7a.
            var formula = defining.SourceIndependentCount is { } count
                ? new PtFormula(count, count)
                : defining.Formula ?? new PtFormula(
                    defining.Power is { } power ? new LegacyQuantity(power, bearer, layers) : null,
                    defining.Toughness is { } toughness ? new LegacyQuantity(toughness, bearer, layers) : null);
            yield return AbilityInstance.Printed(new AbilityDef.Static(
                ContinuousEffectDef.Of(Selector.Source, new LayerPart.PtCda(formula)), characteristicDefining: true));
        }
        if (modifier is not null)
        {
            // CR 613.4c, 113.6: its own "gets +N/+N", on the battlefield only.
            var formula = new PtFormula(
                new LegacyQuantity(modifier.Power, bearer, layers), new LegacyQuantity(modifier.Toughness, bearer, layers));
            yield return AbilityInstance.Printed(new AbilityDef.Static(
                ContinuousEffectDef.Of(Selector.Source, new LayerPart.PtModify(formula))));
        }
    }

    // CR 614.12. Keep the live battlefield rows separate from prospective rows.
    // Each intent sees the same pre-entry battlefield until a game write changes it.
    internal sealed class EntryBoard(long generation)
    {
        private readonly Dictionary<Player, List<Captured>> _rows = new(ReferenceEqualityComparer.Instance);

        internal long Generation { get; } = generation;

        internal IReadOnlyList<Captured> RowsOf(Player player) =>
            _rows.TryGetValue(player, out var rows) ? rows : Array.Empty<Captured>();

        internal void Add(Player player, Captured row)
        {
            if (!_rows.TryGetValue(player, out var rows)) _rows.Add(player, rows = []);
            rows.Add(row);
        }
    }

    /// <summary>A card of the game and what its board object is built from.</summary>
    internal sealed class Captured
    {
        private int? CommanderManaValue { get; init; }
        private Captured(Card card, ZoneType zone, PlayerRef owner, ObjectCharacteristics printed, List<AbilityInstance>? abilities = null)
        {
            Card = card;
            Zone = zone;
            Owner = owner;
            Printed = printed;
            _abilities = abilities;
        }

        internal Captured CopyPrinted() => new(Card, Zone, Owner, Printed, _abilities is null ? null : new(_abilities))
        {
            CommanderManaValue = CommanderManaValue,
            HasCreatureRow = HasCreatureRow,
        };

        public Card Card { get; }
        public Permanent? Permanent => Card as Permanent;
        public ZoneType Zone { get; }
        public PlayerRef Owner { get; }
        public ObjectCharacteristics Printed { get; }

        /// <summary>CR 607.2a — the cards a permanent on the battlefield has exiled that are still there.</summary>
        public IReadOnlyList<ICard> ExiledWithIt => Zone == ZoneType.Battlefield && Entry is null && Permanent is { } it
            && it.HasAnyExileLink(it.Ref) ? it.ExiledWithActiveAbilities() : [];

        /// <summary>The legacy pipeline seeds this object with a power and toughness slot.</summary>
        public bool HasCreatureRow { get; private init; }

        /// <summary>Its keywords, then the static abilities the capture finds for it.</summary>
        private List<AbilityInstance>? _abilities;
        private List<AbilityInstance> Abilities => _abilities ??= Printed.Abilities.ToList();

        private List<AbilityInstance>? _copiedStatics;
        private ZoneMoveIntent? Entry { get; init; }
        private List<(AbilityInstance Ability, IReplacementEffect Effect)>? _entryReplacements;

        public void AddEntryReplacement(int registration, IReplacementEffect effect)
        {
            // The pure layer engine carries a value local to this capture. Live registrations stay here.
            var ability = AbilityInstance.Printed(new AbilityDef.EntryReplacement(registration));
            Abilities.Add(ability);
            (_entryReplacements ??= []).Add((ability, effect));
        }

        public void AddEntryStatics(Definitions.EntryStaticAbilities? statics)
        {
            if (statics is { Abilities.IsEmpty: false })
                Abilities.AddRange(Unregistered(statics.Abilities, Abilities));
        }

        // Match each registration once. Two separate printed abilities with the same effect still apply twice.
        private static IEnumerable<AbilityInstance> Unregistered(IEnumerable<AbilityDef.Static> statics,
            IEnumerable<AbilityInstance> existing)
        {
            var remaining = existing.Select(ability => ability.Def).OfType<AbilityDef.Static>().ToList();
            foreach (var ability in statics)
                if (!remaining.Remove(ability)) yield return AbilityInstance.Printed(ability);
        }

        public AbilityDef.Static AddStatic(StaticAbilityEffect effect, ContinuousEffectDef def)
        {
            var ability = new AbilityDef.Static(def)
            {
                FunctionsIn = effect.StaticSourceZone == ZoneType.Battlefield
                    ? null : ImmutableHashSet.Create(effect.StaticSourceZone),
            };
            if (effect.GainedAt == default) Abilities.Add(AbilityInstance.Printed(ability));
            else (_copiedStatics ??= []).Add(AbilityInstance.Copied(ability, effect.GainedAt));
            return ability;
        }

        public ContinuousEffectDef DefinitionFor(DefinedEffect copy)
        {
            var definition = copy.DefinitionForEntry(Entry);
            if (_copiedStatics is null && Entry is null) return definition;
            var part = (LayerPart.Copy)definition.Parts[0];
            var values = part.Spec.Values;
            var abilities = values.Abilities;
            if (_copiedStatics is not null)
                abilities = abilities.AddRange(_copiedStatics.Where(a => a.Since == copy.Timestamp));
            if (Entry is not null && part.Spec.Faces is { } supplied)
                abilities = abilities.AddRange(Unregistered(supplied.Faces.SelectMany(f => f.EntryStatics.Abilities), abilities));
            if (_entryReplacements is not null && copy.Copy is { } gifts)
                foreach (var (ability, effect) in _entryReplacements)
                    if (gifts.Carries(effect)) abilities = abilities.Add(ability);
            var spec = part.Spec with { Values = values with { Abilities = abilities } };
            return new ContinuousEffectDef(definition.Affects, [new LayerPart.Copy(spec)], definition.Duration);
        }

        private static string? ManaValueBasisFor(Permanent permanent, ZoneMoveIntent? entry)
        {
            if (permanent.IsFaceDown || permanent.PrintedDefinition is not { Faces.Count: 2 } print) return null;

            if (entry is not null && print.Layout == Definitions.Layout.Split
                && print.Faces[0].Printed.Subtypes.Contains(CardSubtype.Room) && entry.RoomDoorsOnEntry is { } doors)
                return new Definitions.SelectedFaces(print, doors).Cost;

            if ((entry?.EnteringFaceOrdinal ?? permanent.UpFaceOrdinal) != 1) return null;
            return print.Layout switch
            {
                Definitions.Layout.Flip => print.Faces[0].Printed.ManaCost, // CR 710.1c
                Definitions.Layout.Transform => permanent.IsToken ? "" : print.Faces[0].Printed.ManaCost, // CR 202.3b
                _ => null,
            };
        }

        public static Captured Of(Card card, ZoneType zone, Player holder, ContinuousEffectsService layers, PlayerRef? caster,
            ZoneMoveIntent? entry = null, int? commanderManaValue = null, bool forCombat = false)
        {
            var owner = (card.Owner ?? holder).Ref;
            var controller = caster ?? (card.Controller ?? card.Owner ?? holder).Ref;
            // CR 406.3a, 903.3e: the exile object has no characteristics. Keep the
            // commander's projected spell value during a cast quotation.
            if (zone == ZoneType.Exile && card.IsExiledFaceDown)
                return new Captured(card, zone, owner, ObjectCharacteristics.Blank with { Controller = controller })
                { CommanderManaValue = card.IsProjectingCastFace ? Rules.SpellManaValue.Of(card) : 0 };

            if (card is not Permanent permanent)
            {
                // An instant or sorcery card: no layer effect reaches it, so its
                // values are the ones every other read of it uses.
                return new Captured(card, zone, owner, new ObjectCharacteristics
                {
                    Names = CardNames.Printed(card),
                    ManaCost = card.ManaCost,
                    Colors = CardColors.GetColors(card).ToImmutableHashSet(),
                    Types = CurrentCharacteristics.Types(card).ToImmutableHashSet(),
                    Subtypes = CurrentCharacteristics.Subtypes(card).ToImmutableHashSet(),
                    Supertypes = card.Supertypes.ToImmutableHashSet(),
                    Abilities = card.Abilities.OfType<KeywordAbility>()
                        .Select(k => AbilityInstance.Printed(new AbilityDef.Keyword(k.Keyword))).ToImmutableArray(),
                    Controller = controller,
                }) { CommanderManaValue = commanderManaValue };
            }

            // The keywords a grant put on the permanent come from the grant's own
            // effect, with its stamp (CR 613.7), not from what the object has itself.
            var seed = ContinuousEffectsService.SeedPrintedCharacteristics(permanent, layers.GrantedAbilityObjects(permanent));
            var enteringFace = entry?.EntryFace?.ToCharacteristics();
            var seededCreature = seed as CreatureCharacteristics;
            var printedNumbers = permanent.PrintedPowerToughness;
            var keywords = PrintedKeywords(permanent, seed, entry);
            var captured = new Captured(card, zone, owner, new ObjectCharacteristics
            {
                Names = enteringFace?.Names ?? seed.Names,
                ManaCost = enteringFace?.ManaCost ?? seed.ManaCost,
                ManaValueBasis = ManaValueBasisFor(permanent, entry),
                // CR 604.3, 702.114a: a devoid card is colorless as it enters too, read where the live board reads it.
                // The pool's one devoid card with a second face has a land there, which is colorless as well.
                Colors = enteringFace is not null && !permanent.IsDevoid ? enteringFace.Colors : seed.Colors.ToImmutableHashSet(),
                Types = enteringFace?.Types ?? seed.Types.ToImmutableHashSet(),
                Subtypes = enteringFace?.Subtypes ?? seed.Subtypes.ToImmutableHashSet(),
                Supertypes = enteringFace?.Supertypes ?? seed.Supertypes.ToImmutableHashSet(),
                Abilities = keywords,
                Power = enteringFace?.Power ?? seededCreature?.Power ?? printedNumbers?.Power,
                Toughness = enteringFace?.Toughness ?? seededCreature?.Toughness ?? printedNumbers?.Toughness,
                Controller = controller,
            })
            {
                HasCreatureRow = seededCreature is not null,
                Entry = entry,
                CommanderManaValue = commanderManaValue,
            };

            // CR 708.2: a face-down permanent has none of its card's abilities.
            if (permanent.IsFaceDown || CharacteristicContext.For(permanent, layers) is null) return captured;
            var defining = permanent.CharacteristicPowerToughness;
            if (forCombat && defining is not ({ Formula: not null } or { SourceIndependentCount: not null })) defining = null;
            foreach (var ability in OwnPowerToughness(defining, forCombat ? null : permanent.PowerToughnessModifier, permanent, layers))
                captured.Abilities.Add(ability);
            return captured;
        }

        private static ImmutableArray<AbilityInstance> PrintedKeywords(Permanent permanent,
            PermanentCharacteristics seed, ZoneMoveIntent? entry)
        {
            var names = entry is not null && entry.EnteringFaceOrdinal != permanent.UpFaceOrdinal
                ? permanent.AbilitiesOnEntryFace(entry.EnteringFaceOrdinal).Select(KeywordAbility.NameOf).OfType<string>().Distinct()
                : seed.Keywords.AsEnumerable();
            // CR 702.98a: each Unleash instance of the entering face offers its own choice. Only the
            // entrant is asked, so a permanent already there needs no count.
            if (entry is not null && permanent.HasUnleashMarker)
            {
                var count = permanent.AbilitiesOnEntryFace(entry.EnteringFaceOrdinal).Count(a =>
                    a is KeywordAbility marker && UnleashReplacement.IsMarker(marker) && !marker.FromCountedGrant);
                names = names.Where(name => !UnleashReplacement.IsKeyword(name))
                    .Concat(Enumerable.Repeat(UnleashReplacement.Keyword, count));
            }
            if (entry is not null && permanent.HasRiotMarker)
            {
                var count = permanent.AbilitiesOnEntryFace(entry.EnteringFaceOrdinal).Count(a =>
                    a is KeywordAbility { Arg: null, FromCountedGrant: false } marker && RiotReplacement.IsKeyword(marker.Keyword));
                names = names.Where(name => !RiotReplacement.IsKeyword(name))
                    .Concat(Enumerable.Repeat(RiotReplacement.Keyword, count));
            }
            IEnumerable<int?>? bloodthirst = seed.PrintedBloodthirst;
            if (entry is not null && permanent.HasBloodthirstMarker)
                bloodthirst = permanent.AbilitiesOnEntryFace(entry.EnteringFaceOrdinal).OfType<KeywordAbility>()
                    .Where(k => BloodthirstReplacement.IsMarker(k) && !k.FromCountedGrant).Select(k => k.Arg);

            if (bloodthirst is null)
                return names.Select(name => AbilityInstance.Printed(new AbilityDef.Keyword(name))).ToImmutableArray();

            return [.. names.Where(name => !BloodthirstReplacement.IsKeyword(name))
                .Select(name => AbilityInstance.Printed(new AbilityDef.Keyword(name))),
                .. bloodthirst.Select(n => AbilityInstance.Printed(new AbilityDef.Keyword(BloodthirstReplacement.Keyword) { Value = n }))];
        }

        public BoardObject ToBoardObject(ManaPaymentState? payment)
        {
            var permanent = Permanent;
            var onBattlefield = permanent is not null && Zone == ZoneType.Battlefield;
            var combat = onBattlefield && Entry is null ? CombatStatus.Of(permanent) : null;
            var attacking = combat?.IsAttacking(permanent) == true;
            var blocking = combat?.IsBlocking(permanent) == true;
            var printed = _abilities is null || _abilities.Count == Printed.Abilities.Length
                ? Printed
                : Printed with { Abilities = _abilities.ToImmutableArray() };
            // CR 613.7d-g: the stamp the game's authority gave the object, in every zone.
            return new BoardObject(Card.Ref, Owner, Zone, printed,
                Entry is null ? Card.Timestamp : TimestampAuthority.ProspectiveEntry)
            {
                // CR 613.7c: each kind of counter with the stamp it was last put on with.
                Counters = Entry is not null
                    ? Services.EntryCounters.Requested(Entry)
                        .Select(c => new CounterOnObject(c.Type, c.Amount, TimestampAuthority.ProspectiveEntry)).ToImmutableArray()
                    : LivingCounters(permanent, payment),
                AttachedTo = onBattlefield && Entry is null && permanent!.AttachedTo is { } host
                    && payment?.Unavailable.Contains(host) != true ? host.Ref : null,
                ChosenCreatureType = CreatureTypes.CurrentSubtypeFor(Card),
                // CR 614.12: paid for the object as it enters too, so its own abilities are read with it.
                PricePaid = Entry?.PricePaidOnEntry ?? permanent?.PricePaid,
                ChosenColor = onBattlefield && Card.ChoicesMade?.Color is not null ? CardData.ColorChoice.CurrentOf(permanent!) : null,
                ExiledWithIt = [.. ExiledWithIt.Select(c => ((Card)c).Ref)],
                Tapped = Entry?.EntersTapped ?? (onBattlefield && (permanent!.IsTapped || payment?.Tapped.Contains(Card) == true)),
                Monstrous = onBattlefield && Entry is null && permanent!.IsMonstrous,
                Suspected = onBattlefield && Entry is null && permanent!.IsSuspected,
                Transformed = onBattlefield && CurrentCharacteristics.IsTransformed(permanent!),
                EnteredThisTurn = Entry is not null || onBattlefield
                    && (permanent!.Controller ?? permanent.Owner)?.Game?.Services.TurnState.DidEnterThisTurn(permanent) == true,
                IsToken = permanent is { IsToken: true },
                Attacking = attacking,
                Blocking = blocking,
                AttackingAlone = attacking && combat!.IsAttackingAlone(permanent!),
                BlockedAttackers = blocking ? [.. combat!.AttackerRefsBlockedBy(permanent!)] : [],
                Commander = (Card.Controller ?? Card.Owner)?.Game?.Commanders.IsCommander(Card) == true,
                CommanderManaValueOverride = CommanderManaValue,
                Blocked = onBattlefield && Entry is null && permanent!.IsBlocked(),
                FaceDown = onBattlefield && permanent!.IsFaceDown || Zone == ZoneType.Exile && Card.IsExiledFaceDown,
            };
        }

        private static ImmutableArray<CounterOnObject> LivingCounters(Permanent? permanent, ManaPaymentState? payment)
        {
            if (permanent is null) return [];
            var counters = permanent.Counters.All;
            if (payment is null || payment.CounterChanges.IsEmpty)
                return counters.Where(c => c.Value > 0)
                    .Select(c => new CounterOnObject(c.Key, c.Value, permanent.Counters.Since(c.Key))).ToImmutableArray();

            var result = ImmutableArray.CreateBuilder<CounterOnObject>();
            foreach (var (kind, count) in counters)
            {
                var delta = payment.CounterChanges.GetValueOrDefault((permanent, kind));
                if (count + delta > 0)
                    result.Add(new CounterOnObject(kind, count + delta,
                        delta > 0 ? TimestampAuthority.ProspectiveEntry : permanent.Counters.Since(kind)));
            }
            foreach (var ((source, kind), delta) in payment.CounterChanges)
                if (ReferenceEquals(source, permanent) && delta > 0 && !counters.ContainsKey(kind))
                    result.Add(new CounterOnObject(kind, delta, TimestampAuthority.ProspectiveEntry));
            return result.ToImmutable();
        }
    }

    /// <summary>The objects a legacy effect says it applies to, asked of the effect itself.</summary>
    [DefinitionRuntimeOnly("A legacy effect and its captured candidates are bound to a game.")]
    private sealed record AffectedByLegacyEffect(ContinuousEffect Effect, IReadOnlyList<Captured> Candidates) : ViewSelector
    {
        /// <summary>It asks the live game, never the view.</summary>
        internal override CharacteristicSet Reads => CharacteristicSet.None;

        public override IReadOnlyList<ObjectRef> Select(EffectScope scope)
        {
            List<ObjectRef>? affected = null;
            foreach (var candidate in Candidates)
            {
                if (!Effect.AppliesTo(candidate.Permanent!)) continue;
                (affected ??= new List<ObjectRef>()).Add(candidate.Card.Ref);
            }
            return affected ?? (IReadOnlyList<ObjectRef>)Array.Empty<ObjectRef>();
        }
    }

    /// <summary>A number a legacy closure computes from the live game.</summary>
    [DefinitionRuntimeOnly("A legacy ability calculation bound to a live permanent.")]
    private sealed record LegacyQuantity(
        Func<CharacteristicContext, int> Value, Permanent Bearer, ContinuousEffectsService? Layers) : Quantity
    {
        public override int Evaluate(EffectScope scope, ObjectRef affected) =>
            CharacteristicContext.For(Bearer, Layers) is { } context ? Value(context) : 0;

        /// <summary>It asks the live game, never the view.</summary>
        internal override CharacteristicSet Reads => CharacteristicSet.None;
        internal override bool CanProjectMana(BoardState board) => false;
    }
}
