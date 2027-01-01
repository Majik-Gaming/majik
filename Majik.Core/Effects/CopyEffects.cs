using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Targeting;

namespace Majik.Core.Effects;

// Rule 205.1a. When a copy exception sets card types, retain only subtypes
// of those types unless the exception also sets the subtype.
internal sealed record CopyTypeLine(ImmutableHashSet<CardType> Types, ImmutableHashSet<CardSubtype> RetainSubtypes);

/// <summary>
/// CR 707.9 — "…, except …": what a copy effect changes in the values it
/// copies. The result is copiable in turn (CR 707.9b).
/// </summary>
/// <param name="Name">"Its name is …".</param>
/// <param name="PowerToughness">"It's N/N". A characteristic-defining power and
/// toughness ability is then not copied (CR 707.9d).</param>
/// <param name="AddTypes">"It's a [type] in addition to its other types".</param>
/// <param name="AddSubtypes">The same for subtypes.</param>
/// <param name="RemoveSupertypes">"It isn't legendary".</param>
/// <param name="AddKeywords">"It has [keyword]" (CR 707.9a).</param>
/// <param name="Colors">The colors the copy instruction sets, if any.</param>
/// <param name="ManaCost">The mana cost the copy instruction sets. An empty string removes the mana cost.</param>
/// <param name="AddSupertypes">"It's legendary in addition to its other types", after any removal (CR 205.4).</param>
public sealed record CopyExceptions(
    string? Name = null,
    (int Power, int Toughness)? PowerToughness = null,
    CardType[]? AddTypes = null,
    CardSubtype[]? AddSubtypes = null,
    CardSupertype[]? RemoveSupertypes = null,
    string[]? AddKeywords = null,
    ValueObjects.ManaColor[]? Colors = null,
    string? ManaCost = null,
    CardSupertype[]? AddSupertypes = null)
{
    // CR 604.3a, 707.9a: the quoted ability defines both stats and is itself copiable. It overrides the copied
    // numbers and does not remove them (CR 604.3, 707.2): a copy that loses its abilities has the size it copied.
    internal Quantity? CountedSize { get; init; }

    internal bool SetsSize => PowerToughness is not null || CountedSize is not null;

    internal CopyTypeLine? SetTypeLine { get; init; }

    internal Seq<FrameDef> AddAbilities { get; init; }

    internal CopySpec ApplyTo(CopySpec copied)
    {
        var values = copied.Values;
        var types = (SetTypeLine?.Types ?? values.Types).Union(AddTypes ?? []);
        var subtypes = SetTypeLine is { } line ? values.Subtypes.Intersect(line.RetainSubtypes) : values.Subtypes;
        if (AddSubtypes is { Length: > 0 } additions)
        {
            // CR 205.3d, 707.2: an animated permanent can qualify as the source,
            // but its copied card types must support any creature type the exception adds.
            subtypes = subtypes.Union(types.CanHaveCreatureTypes()
                ? additions : additions.Where(subtype => !CreatureTypes.IsCreatureType(subtype)));
        }
        // CR 702.73a, 707.9a: the copied rules text can define every creature subtype.
        if (types.CanHaveCreatureTypes() && AddKeywords?.Contains(Changeling.Keyword) == true)
            subtypes = subtypes.Union(CreatureTypes.AllSubtypes);
        // CR 707.9a, 702.136b. Each instance of Riot gives a separate entry choice.
        ImmutableArray<string> addedKeywords = [.. (AddKeywords ?? []).Where(k =>
            RiotReplacement.IsKeyword(k) || KeywordTriggers.ReadsStandalone(k) || !values.Abilities.Any(a => a.Def.NameAsKeyword == k))];
        return copied with
        {
            Values = values with
            {
                Names = Name is null ? values.Names : new(Name),
                ManaCost = ManaCost ?? values.ManaCost,
                Colors = Colors?.ToImmutableHashSet() ?? values.Colors,
                Power = PowerToughness?.Power ?? values.Power,
                Toughness = PowerToughness?.Toughness ?? values.Toughness,
                Types = types,
                Subtypes = subtypes,
                Supertypes = values.Supertypes.Except(RemoveSupertypes ?? []).Union(AddSupertypes ?? []),
                Abilities = values.Abilities.AddRange(addedKeywords
                    .Select(k => AbilityInstance.Printed(new AbilityDef.Keyword(k)))),
            },
            // CR 707.9d: replace the old size CDA, keeping the other printed abilities.
            DefinedPowerToughness = CountedSize is { } count
                ? new CountedPowerToughnessDef(count, count).Bind()
                : SetsSize ? null : copied.DefinedPowerToughness,
            ExceptionKeywords = addedKeywords.RemoveAll(KeywordTriggers.ReadsStandalone),
        };
    }
}

/// <summary>
/// CR 613.2a, 707 — the engine's copy effects (layer 1), each a
/// <see cref="ContinuousEffectDef"/> with a <see cref="LayerPart.Copy"/> part
/// (#5158): the permanent takes the copiable values of another object, taken as
/// the effect is made. Later layers apply on top (CR 613).
///
/// <para>The abilities of a card built from its definition are its definition's frames, which a
/// copy materializes bound to itself (<see cref="Majik.Core.Definitions.CopiedFace"/>, the same
/// call that builds the card). The activated and triggered abilities of any other object are
/// code, so they are re-created bound to the copy by a rebind. Both are installed by the layer 1
/// effect that owns them (<see cref="CopyGifts"/>).</para>
/// </summary>
public static class CopyEffects
{
    // The layer consumes Spec. Its winning effect carries the printed build or the
    // instruction that creates the intrinsic abilities of a token or an assembled permanent.
    internal sealed record Snapshot(CopySpec Spec, IPrintedCardBuild? PrintedBuild = null,
        Func<Permanent, Players.Player, IEnumerable<IAbility>>? CreateAbilities = null)
    {
        // CR 707.8a: a token created as a copy of a physical double-faced object can turn over.
        internal bool? BackFaceUp { get; init; }
        internal bool SameOnBothFaces { get; init; }
        internal ImmutableArray<CopyExceptions> FaceExceptions { get; init; } = [];

        // CR 707.9a, 707.9b: each triggered keyword is an independent occurrence.
        private ImmutableArray<string> AddedTriggerKeywords { get; init; } = [];
        internal Seq<FrameDef> AddedFrames { get; init; }

        // CR 707.9a: "except it has this ability". The copier has its own; the next copy is given its own of it.
        private ImmutableArray<Func<Permanent, Players.Player, IEnumerable<IAbility>>> KeptAbilities { get; init; } = [];

        internal IEnumerable<IAbility> AddedAbilities(Permanent bearer, Players.Player controller) =>
            AddedTriggerKeywords.Select(keyword => (IAbility)KeywordTriggers.Build(keyword, bearer, controller))
                .Concat(KeptAbilities.SelectMany(make => make(bearer, controller)));

        internal Snapshot Keeping(Permanent copier, IAbility ability) => this with
        {
            KeptAbilities = KeptAbilities.Add((target, player) => BindPrinted(copier, target, player,
                Simulation.SimRebinder.ForCopiedAbility(copier, target, copier.Owner ?? player, player), [ability])),
            // As in Apply: an object with no build must not have the added ability read as its own too.
            CreateAbilities = CreateAbilities ?? (PrintedBuild is null ? static (_, _) => [] : null),
        };

        internal Snapshot Apply(CopyExceptions except) => this with
        {
            Spec = except.ApplyTo(Spec) with { Faces = Spec.Faces?.WithExceptions(except) },
            FaceExceptions = BackFaceUp.HasValue ? FaceExceptions.Add(except) : [],
            AddedTriggerKeywords = except.AddKeywords is { Length: > 0 } keywords
                ? AddedTriggerKeywords.AddRange(keywords.Where(KeywordTriggers.ReadsStandalone)) : AddedTriggerKeywords,
            AddedFrames = except.AddAbilities.Count == 0 ? AddedFrames : new(AddedFrames.Concat(except.AddAbilities)),
            // An object with no build and no ability of its own: the next copy must not read the added ones as such.
            CreateAbilities = CreateAbilities ?? (PrintedBuild is null ? static (_, _) => [] : null),
        };
    }

    private sealed record BackFaceBuild(IPrintedCardBuild Front) : IPrintedCardBuild
    {
        public ICard Build(Players.Player owner, Game.GameServices services)
        {
            var front = (Card)Front.Build(owner, services);
            if (front.MdfcState?.CastableBackFace is { } face)
            {
                var back = (Card)face.BuildCard(owner, services.Replacements);
                back.PrintedDefinition = front.PrintedDefinition;
                back.PrintedBuild = this;
                return back;
            }
            var card = (Permanent)front;
            card.MdfcState!.TurnBackFaceUpToEnter();
            return card;
        }
    }

    /// <summary>
    /// <paramref name="target"/> becomes a copy of <paramref name="source"/>
    /// (CR 707.2).
    /// </summary>
    /// <param name="expiresAtEndOfTurn">"Until end of turn" (CR 514.2); else for
    /// as long as the object stays on the battlefield.</param>
    /// <param name="except">The effect's own "except …" (CR 707.9).</param>
    /// <param name="sourceObject">The object an ability refers to, when <paramref name="source"/>'s card may have left
    /// and become another since: its last known copiable values are used (CR 400.7, 608.2h).</param>
    /// <param name="keeps">"Except it has this ability": the ability of <paramref name="target"/> the copy leaves it.
    /// It is one of the copy's copiable values (CR 707.9a).</param>
    /// <returns>The registered effect.</returns>
    public static DefinedEffect RegisterCopy(
        ContinuousEffectsService effects,
        Permanent target,
        Permanent source,
        bool expiresAtEndOfTurn = false,
        ObjectTracking tracking = ObjectTracking.ThisObject,
        CopyExceptions? except = null,
        ObjectRef? sourceObject = null,
        IAbility? keeps = null)
    {
        ArgumentNullException.ThrowIfNull(effects);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);

        var copied = CopiableValuesOf(source, except, sourceObject);
        return RegisterCopy(effects, target, source, copied,
            expiresAtEndOfTurn ? DurationDef.UntilEndOfTurn : DurationDef.Indefinite, tracking, sourceObject, keeps);
    }

    internal static DefinedEffect RegisterCopy(
        ContinuousEffectsService effects, Permanent target, Permanent source, Snapshot copied,
        DurationDef duration, ObjectTracking tracking, ObjectRef? sourceObject = null, IAbility? keeps = null)
    {
        var departed = sourceObject is { } referred && referred != source.Ref;

        var gifts = new CopyGifts(target, tracking);
        if (keeps is not null) gifts.Keep(keeps, effects);

        // CR 712.6, 306.5b — a copy of a transforming card with a planeswalker
        // back face up needs that face's loyalty body and loyalty abilities.
        // Rule 306.5b, 306.5c: any other needs the printed loyalty of a planeswalker front. One that enters gets its counters
        // from it; one already on the battlefield gets none, so with none of its own it goes to the graveyard (704.5i).
        var loyalty = copied.Spec.BackFaceLoyalty ?? source.PrintedLoyalty;
        if (loyalty is { } startingLoyalty && target is not Planeswalker && copied.Spec.Values.Types.Contains(CardType.Planeswalker))
        {
            gifts.Add(() => target.SetTransientLoyalty(startingLoyalty),
                () => target.SetTransientLoyalty(target.UpBackFace?.Loyalty));
        }

        // CR 707.2 — the copied object's abilities are the copy's: a definition card's frames, bound to
        // the copy, else the source's printed abilities re-created for it. (An object with no owner is
        // in no game: there is nothing to bind an ability to.)
        if ((target.Controller ?? target.Owner) is not null)
        {
            if (copied.Spec.Faces is { } selected &&
                (copied.PrintedBuild is CardDefinition || selected.IsRoom || selected.IsFlip || selected.Faces.Any(f => f.Abilities.Count > 0)))
            {
                CopiedFace.Give(target, selected.IsRoom || selected.IsFlip ? selected with { Selection = FaceSelection.Both } : selected, gifts);
            }
            else
            {
                var build = copied.PrintedBuild is { } printed ? CopiedRegistrations.Build(target, printed) : null;
                foreach (var ability in BindAbilities(source, target, copied, build, departed))
                    gifts.Add(ability);
                build?.Give(gifts);
                // CR 717.2b: a hand-built Class's level bars read the level kept here. It is the copier's own, not copied.
                if (build?.Printed.ClassState is { } bars && build.Binding.Rebind(bars) is CardData.Classes.ClassState own)
                    gifts.Add(() => target.AdoptClassState(own), () => target.ReturnClassState(own));
            }
            foreach (var ability in copied.AddedAbilities(target, (target.Controller ?? target.Owner)!))
                gifts.Add(ability);
            CopiedFace.GiveAdded(target, copied.AddedFrames, gifts);
        }

        if (keeps is not null) copied = copied.Keeping(target, keeps);

        // Becoming a copy changes this object's visible characteristics. It does not give it another face.
        return RegisterValues(effects, target, copied with { BackFaceUp = null, SameOnBothFaces = false, FaceExceptions = [] },
            duration, tracking, gifts);
    }

    /// <summary>The layer 1 effect that gives <paramref name="target"/> the copiable values <paramref name="copied"/>.</summary>
    internal static DefinedEffect RegisterValues(
        ContinuousEffectsService effects, Permanent target, Snapshot copied, bool expiresAtEndOfTurn, ObjectTracking tracking,
        CopyGifts gifts, Snapshot? otherFace = null) =>
        RegisterValues(effects, target, copied,
            expiresAtEndOfTurn ? DurationDef.UntilEndOfTurn : DurationDef.Indefinite, tracking, gifts, otherFace);

    private static DefinedEffect RegisterValues(
        ContinuousEffectsService effects, Permanent target, Snapshot copied, DurationDef duration, ObjectTracking tracking,
        CopyGifts gifts, Snapshot? otherFace = null)
    {
        var def = new ContinuousEffectDef(
            Selector.Source,
            [new LayerPart.Copy(OnCopier(copied.Spec, target))],
            duration);
        var copy = new DefinedEffect(def, Layer.Copy, target, tracking: tracking)
        {
            Copy = gifts,
        };
        gifts.Values = copied;
        if (otherFace is not null)
            gifts.OtherFace = (otherFace, new ContinuousEffectDef(def.Affects,
                [new LayerPart.Copy(OnCopier(otherFace.Spec, target))], def.Duration));
        gifts.Stamp(copy.Timestamp);
        target.ActiveEffects ??= effects;
        effects.Register(copy);
        return copy;
    }

    /// <summary>
    /// CR 707.2, 707.3 — the copiable values of <paramref name="source"/> now:
    /// the face-down values if it is face down (CR 708.2a), else what it is a
    /// copy of, else what its card prints on the face that is up (CR 712.6d).
    /// Never what another effect, a counter or damage did to it.
    /// </summary>
    internal static Snapshot CopiableValuesOf(Permanent source, CopyExceptions? except = null, ObjectRef? sourceObject = null)
    {
        // Rule 608.2h: a trigger still refers to the particular object that left, even after a return.
        var snapshot = sourceObject is { } reference && reference != source.Ref
            ? source.Memory?.Of(reference)?.Copiable ?? throw new InvalidOperationException($"Missing copiable values for departed object {reference}.")
            : sourceObject is not null && source.PhaseOutSnapshot?.Copiable is { } phased ? phased : ReadSnapshot(source);
        return except is null ? snapshot : snapshot.Apply(except);
    }

    private static Snapshot ReadSnapshot(Permanent source)
    {
        if (source.IsFaceDown) return new Snapshot(FaceDownValues(source));

        var copying = source.ActiveEffects is { } service ? CopyGifts.Latest(service, source) : null;
        if (copying?.Def.Parts[0] is LayerPart.Copy { Spec: var spec })
        {
            // The power and toughness abilities are bound to a bearer: the next
            // copy binds its own.
            var active = copying.Copy?.ActiveValues ?? new Snapshot(spec);
            if (active.BackFaceUp is null && source.MdfcState is { } physical && (physical.BackFaceCharacteristics is not null || source.PrintedDefinition?.Layout == Layout.ModalDfc))
                active = active with { BackFaceUp = physical.IsBackFace, SameOnBothFaces = true };
            return active with
            {
                Spec = spec with
                {
                    // CR 707.9b — the exceptions are copiable values of what is copied next.
                    ExceptionKeywords = [],
                    Values = spec.Values with
                    {
                        Abilities = spec.Values.Abilities.RemoveAll(static a => a.Def.NameAsKeyword is null),
                    },
                },
            };
        }

        // CR 707.10f, 712.6: a spell cast with its back face up has only that face's
        // characteristics, but its card is turned as it enters. Read the turned print.
        var build = source.BackFaceOf?.PrintedBuild ?? source.PrintedBuild;
        if (build is not null && source is { Zone: Zones.ZoneType.Stack, MdfcState.IsBackFace: false, CastFace.Selection: FaceSelection.Back }
            && (source.Owner ?? source.Controller)?.Game is { } game)
            return ReadSnapshot(CopiedRegistrations.BuildInTemplate(game, new BackFaceBuild(build)).Printed);

        // "AttacksThisCombat" represents an instruction for this combat, outside the copiable values.
        var granted = source.ActiveEffects?.GrantedAbilityObjects(source);
        var keywords = source.AbilitiesOnUpFace
            .Where(ability => granted?.Contains(ability) != true
                && (ability is not KeywordAbility marker || !BloodthirstReplacement.IsKeyword(marker.Keyword)
                    || BloodthirstReplacement.IsMarker(marker)))
            .Select(ability => (Ability: ability, Name: KeywordAbility.NameOf(ability)))
            .Where(printed => printed.Name is not null and not "AttacksThisCombat")
            .Select(printed => printed.Ability is KeywordAbility marker
                ? (AbilityDef)new AbilityDef.Keyword(printed.Name!) { Value = marker.Arg }
                : new AbilityDef.NamedStatic(printed.Name!)).ToList();
        var numbers = source.PrintedPowerToughness;
        var faces = SelectedFaces.Physical(source);
        var printed = new CopySpec(new ObjectCharacteristics
        {
            Names = CardNames.Printed(source, faces),
            // A copy of a back face has no mana cost: mana value 0 (CR 202.3b).
            ManaCost = source.UpBackFace is not null
                || faces is { Selection: FaceSelection.Back, Definition.Layout: Layout.Transform } ? "" : source.ManaCost,
            Colors = CardColors.GetColors(source).ToImmutableHashSet(),
            Types = source.PrintedCardTypes.ToImmutableHashSet(),
            Subtypes = source.PrintedSubtypes.ToImmutableHashSet(),
            Supertypes = source.Supertypes.ToImmutableHashSet(),
            Abilities = [.. keywords.Select(AbilityInstance.Printed),
                .. Keywords((source.UpBackFace?.Keywords ?? Array.Empty<string>()).Where(name =>
                    !BloodthirstReplacement.IsKeyword(name)
                    && !keywords.Any(k => string.Equals(k.NameAsKeyword, name, StringComparison.OrdinalIgnoreCase))))],
            Power = numbers?.Power,
            Toughness = numbers?.Toughness,
        })
        {
            KeywordValues = keywords.OfType<AbilityDef.Keyword>().Where(k => k.Value is not null)
                .Select(k => (k.Name, k.Value!.Value)).ToImmutableArray(),
            DefinedPowerToughness = source.CharacteristicPowerToughness,
            PowerToughnessModifier = source.PowerToughnessModifier,
            Enchant = source.PrintedSubtypes.Contains(CardSubtype.Aura) && CardData.AuraEnchant.Printed(source) is { } enchant
                ? "Enchant " + enchant.Description["target ".Length..] : null,
            Faces = faces,
            PrintedDefense = faces is null ? (source as Battle)?.StartingDefense : faces.Printed.FirstOrDefault()?.Defense,
            BackFaceLoyalty = source is not Planeswalker ? source.UpBackFace?.Loyalty : null,
        };
        var doubleFaced = build is not null && (source.MdfcState?.BackFaceCharacteristics is not null
            || source.PrintedDefinition?.Layout == Layout.ModalDfc && source.MdfcState is not null);
        if (doubleFaced && source.MdfcState!.IsBackFace && build is not BackFaceBuild)
            build = new BackFaceBuild(build!);
        return new Snapshot(printed, build, IntrinsicAbilitiesOf(source))
        {
            AddedFrames = source.TokenDefinition?.CopyFrames ?? default,
            BackFaceUp = doubleFaced ? source.MdfcState!.IsBackFace : null,
        };
    }

    /// <summary>CR 707.2, 708.2a — the copiable values of a face-down
    /// permanent: what the layers start it from, with nothing a grant gave it.</summary>
    private static CopySpec FaceDownValues(Permanent source)
    {
        var values = (CreatureCharacteristics)ContinuousEffectsService.SeedPrintedCharacteristics(
            source, source.ActiveEffects?.GrantedAbilityObjects(source));
        var anonymous = new PrintedFace("", "", new(values.Types), default, default, values.Power, values.Toughness);
        var print = new CardDefinition("Face-down permanent", Layout.Normal,
            Seq.Of(new FaceDef(anonymous, default)), "generated:face-down");
        return new CopySpec(new ObjectCharacteristics
        {
            Names = values.Names,
            ManaCost = values.ManaCost,
            Types = values.Types.ToImmutableHashSet(),
            Abilities = Keywords(values.Keywords),
            Power = values.Power,
            Toughness = values.Toughness,
        })
        {
            KeywordValues = values.KeywordValues.ToImmutableArray(),
            Faces = new SelectedFaces(print, FaceSelection.Front),
        };
    }

    private static ImmutableArray<AbilityInstance> Keywords(IEnumerable<string> names) =>
        names.Select(n => AbilityInstance.Printed(new AbilityDef.Keyword(n))).ToImmutableArray();

    /// <summary>The copied values with their power and toughness abilities bound to the copy.</summary>
    private static CopySpec OnCopier(CopySpec copied, Permanent copier)
    {
        var own = LegacyBoard.OwnPowerToughness(
            copied.DefinedPowerToughness, copied.PowerToughnessModifier, copier, layers: null);
        return copied with
        {
            Values = copied.Values with { Abilities = copied.Values.Abilities.AddRange(own) },
        };
    }

    /// <summary>
    /// CR 707.2 — the intrinsic ability objects on the visible face, including its loyalty
    /// and static abilities. Keywords are represented in the copiable characteristics.
    /// </summary>
    public static IReadOnlyList<IAbility> RebindablePrintedAbilities(Permanent source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.IsFaceDown) return [];
        var current = source.ActiveEffects is { } service ? CopyGifts.Latest(service, source) : null;
        var fromCopy = current?.Copy?.Abilities;
        var granted = fromCopy is null ? source.ActiveEffects?.GrantedAbilityObjects(source) : null;
        return (fromCopy ?? source.AbilitiesOnUpFace)
            .Where(a => granted?.Contains(a) != true)
            .Where(a => a is not KeywordAbility)
            .ToList();
    }

    // Rule 111.4: a token can have a creation instruction, or already-built abilities
    // such as the mana abilities of a Treasure. Freeze the latter before another copy covers it.
    private static Func<Permanent, Players.Player, IEnumerable<IAbility>>? IntrinsicAbilitiesOf(Permanent source)
    {
        if (source.PrintedBuild is not null) return null;
        if (source.TokenDefinition?.Abilities is { } make) return make;
        var abilities = RebindablePrintedAbilities(source);
        return abilities.Count == 0 ? null : (target, player) => BindPrinted(source, target, player,
            Simulation.SimRebinder.ForCopiedAbility(source, target, source.Owner ?? player, player), abilities);
    }

    /// <summary>
    /// CR 707.2, 607.5 — give a copy the abilities of the same printed build.
    /// Links among its abilities and registrations belong to the new permanent.
    /// </summary>
    public static IEnumerable<IAbility> DefaultAbilityRebind(Permanent source, Permanent target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        var copied = CopiableValuesOf(source);
        // CopiedFace materializes definition frames directly on the target.
        if (copied.PrintedBuild is CardDefinition) return [];
        var build = copied.PrintedBuild is { } printed ? CopiedRegistrations.Build(target, printed) : null;
        return BindAbilities(source, target, copied, build, departed: false);
    }

    private static IEnumerable<IAbility> BindAbilities(Permanent source, Permanent target, Snapshot copied,
        CopiedRegistrations.BoundBuild? build, bool departed)
    {
        var controller = target.Controller ?? target.Owner
            ?? throw new InvalidOperationException("Copy target has no controller/owner to rebind abilities to.");
        // CR 608.2h: what a departed source had is in its copied values. Its card is another object now.
        if (!departed && source.IsFaceDown) return [];
        // CR 717.2a: the build is a new Class, level 1. The copy has what is under every level bar, each under its bar.
        if (build is not null)
            return BindPrinted(build.Printed, target, controller, build.Binding,
                [.. RebindablePrintedAbilities(build.Printed), .. build.Printed.AbilitiesInClosedSections]);

        if (copied.CreateAbilities is { } make)
            return make(target, controller).Where(a => a is not KeywordAbility);
        if (departed) return [];

        return BindPrinted(source, target, controller,
            Simulation.SimRebinder.ForCopiedAbility(source, target, source.Owner ?? controller, controller));
    }

    internal static IEnumerable<IAbility> BindPrinted(Permanent source, Permanent target, Players.Player controller,
        Simulation.SimRebinder binding, IEnumerable<IAbility>? printed = null)
    {
        var otherKind = !source.GetType().IsInstanceOfType(target);
        foreach (var ability in printed ?? RebindablePrintedAbilities(source))
        {
            // Legacy rebuilders can construct an equivalent ability when their graph
            // cannot be rebound. Every other binding must succeed (Rule 707.2).
            var canRebuild = ability is ManaAbility { RebuildFor: not null } or ActivatedAbility { RebindSafe: true };
            var copy = binding.TryCopy(ability, otherKind && canRebuild);
            switch (copy)
            {
                case TriggeredAbility trigger: trigger.StartAsCopiedAbility(); break;
                case ActivatedAbility activated: activated.StartAsCopiedAbility(); break;
                case ConditionalSelfGrant grant: grant.StartAsCopiedAbility(); break;
            }
            copy ??= ability switch
            {
                ManaAbility { RebuildFor: { } rebuild } => rebuild(target, controller),
                ActivatedAbility { RebindSafe: true } safe => safe.RebindTo(target, controller),
                _ => null,
            };
            if (copy is null) continue;
            if (source.PrintedSectionGate(ability) is { } gate) target.GateAbility(copy, gate);
            yield return copy;
        }
    }
}
