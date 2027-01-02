using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Effects;

/// <summary>
/// Rule 613.2a, 707.2. The behaviour materialized from one snapshot of copiable values.
/// Covering the snapshot withdraws its registrations. Uncovering it registers the same objects,
/// including their timestamps, ability identities and linked choices.
/// </summary>
internal sealed class CopyGifts(Permanent target, ObjectTracking tracking)
{
    private readonly List<(Action Give, Action Take)> _registrations = [];
    private readonly List<ContinuousEffect> _effects = [];
    private readonly List<IAbility> _abilities = [];
    private List<IReplacementEffect>? _replacements;
    private bool _active;
    private bool _ownsTokenBuild;
    private bool _tokenLeftBattlefield;

    // Rule 707.5: the physical card chosen for this entry. The copied values do not inherit the choice.
    internal Guid? EntryCopyChoice { get; set; }

    internal IReadOnlyList<IAbility> Abilities => _abilities;
    private IAbility? _kept;
    private bool _suppliesKept;

    /// <summary>CR 707.9a — "except it has this ability": the copier's own ability, which the copy does not take away.
    /// One that an earlier copy gave goes as this copy covers that one, so this copy supplies the same object.</summary>
    internal void Keep(IAbility ability, ContinuousEffectsService service)
    {
        _kept = ability;
        _suppliesKept = service.CopyEffectsOn(target).Any(earlier => earlier.Copy is { } copy
            && (copy._abilities.Contains(ability) || copy._suppliesKept && copy.Keeps(ability)));
        if (_suppliesKept)
            Add(AbilityEffects.Copied(target, GrantedAbility.Of(ability, "the ability the copy keeps"), false, tracking));
    }

    internal bool Keeps(IAbility ability) => ReferenceEquals(_kept, ability);
    internal IReadOnlyList<ContinuousEffect> Effects => _effects;
    internal Timestamp Since { get; private set; }
    internal CopyEffects.Snapshot? Values { get; set; }
    internal (CopyEffects.Snapshot Values, ContinuousEffectDef Definition)? OtherFace { get; set; }
    private bool ShowingOtherFace => OtherFace.HasValue && Values!.BackFaceUp != target.MdfcState!.IsBackFace;
    internal CopyEffects.Snapshot? ActiveValues => ShowingOtherFace ? OtherFace!.Value.Values : Values;
    internal ContinuousEffectDef? OtherFaceDefinition => ShowingOtherFace ? OtherFace!.Value.Definition : null;

    internal void Add(Action give, Action take) => _registrations.Add((give, take));
    internal void Add(ContinuousEffect effect) => _effects.Add(effect);

    internal void RecordReplacement(IReplacementEffect effect) => (_replacements ??= []).Add(effect);

    internal bool Carries(IReplacementEffect replacement) => _replacements?.Contains(replacement) == true;

    internal void OwnBattlefieldEntry(Cards.BattlefieldRegistrations.Entry entry)
    {
        entry.FromCopy = this;
        Add(() => target.InstallBattlefieldRegistration(entry), () => target.RemoveBattlefieldRegistration(entry));
    }

    // Rule 111.4, 707.2: the token was built with these abilities already on it. Its normal
    // entry sees them, including its own enters triggers. Cover and restore those same objects.
    internal void OwnTokenBuild()
    {
        _ownsTokenBuild = true;
        _active = true;
        _abilities.AddRange(target.AbilitiesOfEveryFace);
        if (_abilities.Count == 0) return;
        var triggers = (target.Controller ?? target.Owner)?.Game?.Services.Triggers;
        Add(() => AbilityGrant.Attach(target, _abilities, triggers),
            () =>
            {
                if (!_tokenLeftBattlefield) AbilityGrant.Detach(target, _abilities, triggers);
            });
    }

    // Rules 111.3, 111.7, 707.2. The token's creation text is intrinsic until
    // it ceases to exist. An overlay can hide it only on the battlefield.
    internal static void RestoreTokenText(Permanent token)
    {
        if (token.ActiveEffects is not { HasRegisteredCopyEffect: true } service) return;
        foreach (var effect in service.CopyEffectsOn(token))
        {
            if (effect.Copy is not { _ownsTokenBuild: true } intrinsic) continue;
            intrinsic._tokenLeftBattlefield = true;
            if (!intrinsic._active)
                foreach (var ability in intrinsic._abilities) token.AddAbility(ability);
            return;
        }
    }

    internal void Stamp(Timestamp since)
    {
        Since = since;
        foreach (var ability in _abilities)
        {
            if (ability is TriggeredAbility trigger) trigger.CopyEffect = since;
            if (ability is ActivatedAbility activated) activated.CopyEffect = since;
            if (ability is ConditionalSelfGrant grant)
            {
                // CR 707.7, 722.2: an ability under a copied station symbol belongs to that copy's linked set.
                grant.GainedAt = since;
                if (grant.Ability is TriggeredAbility grantedTrigger) grantedTrigger.CopyEffect = since;
                if (grant.Ability is ActivatedAbility grantedActivation) grantedActivation.CopyEffect = since;
            }
            if (ability is ChosenColorManaAbility mana) mana.StampCopy(since);
            if (ability is Costs.CostModifierAbility modifier) modifier.CopyEffect = since;
        }
        if (_replacements is not null)
            foreach (var registered in _replacements)
            {
                var replacement = registered is Definitions.FaceReplacement<ZoneMoveIntent> face ? face.Inner : registered;
                if (replacement is ChooseColorReplacement choice) choice.StampCopy(since);
                if (replacement is Definitions.AsEntersChoiceReplacement linked) linked.StampCopy(since);
                if (replacement is ChooseCreatureTypeReplacement type) type.StampCopy(since);
            }
        foreach (var effect in _effects) StampStaticAbility(effect);
    }

    internal void StampStaticAbility(ContinuousEffect effect)
    {
        if (effect is StaticAbilityEffect own && ReferenceEquals(own.StaticSource, target))
            own.GainedAt = Since;
    }

    internal Action RegisterOnBattlefield(Func<Action> register) =>
        target.ActiveEffects!.RegisterFromCopy(this, register);

    internal void Add(IAbility ability)
    {
        _abilities.Add(ability);
        // A conditional grant registers its child in layer six. Attach the copied station creature
        // symbol with those grants so their order matches the printed face (CR 707.2, 722.2).
        if (ability is ConditionalSelfGrant or Definitions.StationCreatureMarker)
            Add(() => target.AddAbility(ability), () => target.RemoveAbility(ability));
        else Add(AbilityEffects.Copied(target, GrantedAbility.Of(ability, "a copied ability"), false, tracking));
    }

    // CR 607.5a. A later copy supplies a new pair of linked abilities, even for the same printed face.
    internal static Timestamp CurrentStamp(Card card) =>
        card is Permanent { ActiveEffects: { } service } permanent
            ? Latest(service, permanent)?.Copy?.Since ?? default : default;

    // CR 111.4, 707.2. A one-face token built from its snapshot has no hidden
    // entry face. When it has no static effects, its copy affects only itself.
    internal bool IsLocalTokenSnapshot
    {
        get
        {
            if (!_ownsTokenBuild || OtherFace is not null || Values is not { } values
                || values.Spec.Faces is not (null or { Definition: { Layout: Layout.Normal, Faces.Count: 1 } })
                || _effects.Exists(static effect => effect.ChangesCharacteristics))
                return false;
            foreach (var ability in values.Spec.Values.Abilities)
                if (ability.Def is AbilityDef.Static) return false;
            return true;
        }
    }

    internal static DefinedEffect? Latest(ContinuousEffectsService service, Permanent permanent, bool asEntering = false) =>
        service.HasRegisteredCopyEffect ? LatestOf(service, permanent, asEntering) : null;

    private static DefinedEffect? LatestOf(ContinuousEffectsService service, Permanent permanent, bool asEntering)
    {
        DefinedEffect? latest = null;
        var copies = service.CopyEffectsOn(permanent);
        for (var i = 0; i < copies.Count; i++)
        {
            var copy = copies[i];
            // CR 614.12: the entering object's replacements participate in its move.
            if ((latest is null || copy.Timestamp > latest.Timestamp)
                && (asEntering ? copy.IsActive() && !copy.TrackedObjectGone() : copy.IsLive()))
                latest = copy;
        }
        return latest;
    }

    // An earlier enter-as-copy replacement may already have taken effect before a
    // one-shot replacement. The copy is the snapshot chosen then (CR 707.2).
    internal static Action? RestoreEntryOnRetry(Permanent entrant)
    {
        if (entrant.ActiveEffects is not { HasRegisteredCopyEffect: true } service) return null;
        var copies = service.CopyEffectsOn(entrant).Where(effect => effect.Copy?.AwaitsEntry == true).ToArray();
        if (copies.Length == 0) return null;
        return () =>
        {
            using var change = service.ChangeTogether();
            foreach (var effect in copies)
                if (!service.RegisteredEffects.Contains(effect)) service.Register(effect);
        };
    }

    internal static void AbandonEntry(Permanent permanent, bool keepTokenBuild = false)
    {
        if (permanent.ActiveEffects is not { } service) return;
        using var change = Majik.Core.Primitives.Fx.ChangeTogether(service);
        foreach (var effect in service.CopyEffectsOn(permanent).Where(e => e.Copy is { AwaitsEntry: true } copy && !(keepTokenBuild && copy._ownsTokenBuild)).ToArray())
            service.Unregister(effect);
    }

    private bool AwaitsEntry => tracking == ObjectTracking.NextBattlefieldObject && target.Zone != Zones.ZoneType.Battlefield;

    internal void Begin(ContinuousEffectsService service)
    {
        var winner = Latest(service, target, asEntering: true)?.Copy;
        var previous = service.CopyEffectsOn(target).Select(e => e.Copy).FirstOrDefault(copy => copy is { _active: true });
        if (ReferenceEquals(previous, winner)) return;
        previous?.Withdraw(service);
        winner?.Give(service);
    }

    internal void End(ContinuousEffectsService service)
    {
        if (!_active) return;
        Withdraw(service);
        // A cleanup or a zone change removes all ended effects before it calls their teardown.
        Latest(service, target, asEntering: true)?.Copy?.Give(service);
    }

    private void Give(ContinuousEffectsService service)
    {
        _active = true;
        foreach (var registration in _registrations) registration.Give();
        using (Majik.Core.Primitives.Fx.ChangeTogether(service))
        {
            foreach (var effect in _effects) service.Restore(effect);
        }
        // Rule 603.2: a restored trigger must see the next event, even before a characteristic read.
        foreach (var effect in _effects)
            if (DefinedEffects.GrantOf(effect) is not null) service.SyncAbilityGrant(effect);
        service.SyncSelfAbilityGrants(target);
    }

    private void Withdraw(ContinuousEffectsService service)
    {
        _active = false;
        using (Majik.Core.Primitives.Fx.ChangeTogether(service))
        {
            foreach (var effect in _effects) service.Unregister(effect);
        }
        foreach (var registration in _registrations) registration.Take();
    }

    internal void RestoreInGameCopy(ContinuousEffectsService service)
    {
        if (!_active) return;
        // The game copy already carries some registrations (e.g. life and casting restrictions).
        // Replace those with this bundle's registrations exactly once, on the copy's own services.
        foreach (var registration in _registrations) registration.Take();
        foreach (var effect in _effects) DefinedEffects.GrantOf(effect)?.RevokeAll();
        Give(service);
    }
}
