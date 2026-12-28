using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

internal interface IFaceReplacement : IReplacementSource
{
    int FaceOrdinal { get; }

    /// <summary>The wrapped effect is a prevention effect, which "damage can't be prevented" skips
    /// (CR 615.12).</summary>
    bool PreventsDamage { get; }

    /// <summary>The wrapped effect's copy-entry ability, when it is one (CR 614.5).</summary>
    CopyEntryAbility? CopyEntry { get; }
}

/// <summary>CR 712.6c–e, 614.12 and 701.27i. A replacement is eligible only on its printed face.</summary>
internal sealed class FaceReplacement<TIntent>(
    Card card, int faceOrdinal, IReplacementEffect<TIntent> effect, bool copiedFlip = false, IAbility? requirement = null) : IReplacementEffect<TIntent>, IFaceReplacement
    where TIntent : class
{
    internal IReplacementEffect<TIntent> Inner => effect;
    public int FaceOrdinal { get; } = faceOrdinal;
    public ICard Source => card;
    public bool PreventsDamage => effect is IDamagePrevention;
    public CopyEntryAbility? CopyEntry => (effect as ICopyEntryReplacement)?.Ability;
    public string? SourceName => card.Name;

    public bool Applies(TIntent intent, IReadOnlyList<object> history) =>
        IsAvailableFor(intent) && effect.Applies(intent, history);

    // The face and attached ability can be checked without judging the effect's event condition.
    internal bool IsAvailableFor(TIntent intent) =>
        card is not Permanent { IsFaceDown: true } and not Permanent { IsPhasedOut: true } && (requirement is null || card.HasAttachedAbility(requirement))
        && FaceOrdinal == (intent switch
        {
            _ when copiedFlip => card is Permanent { IsFlipped: true } ? 1 : 0,
            ZoneMoveIntent move when ReferenceEquals(move.Card, card) && move.ToZone == ZoneType.Battlefield
                && move.FromZone != ZoneType.Battlefield => move.EnteringFaceOrdinal,
            FaceTurnIntent turn when ReferenceEquals(turn.Permanent, card) => turn.ToBackFace ? 1 : 0,
            _ => card.UpFaceOrdinal,
        });

    public bool OneShot => effect.OneShot;
    public ReplacementStep Step => effect.Step;
    public ICard? EntryAbilitySource => effect.EntryAbilitySource;
    public object? Tag => effect.Tag;
    public bool RequiresChoice => effect.RequiresChoice;
    public bool AsksOnEveryPath => effect.AsksOnEveryPath;
    public bool MayApplyMoreThanOnce => effect.MayApplyMoreThanOnce;
    public bool IsProhibition => effect.IsProhibition;
    Func<TIntent, ICard, bool>? IReplacementEffect<TIntent>.ExistingMoveContributionClaim => effect.ExistingMoveContributionClaim;
    public string? Instead(TIntent intent) => effect.Instead(intent);
    public TIntent? Replace(TIntent intent, IReadOnlyList<object> history) => effect.Replace(intent, history);
    public TIntent? Preview(TIntent intent, IReadOnlyList<object> history) => effect.Preview(intent, history);
    public TIntent? IfNotAsked(TIntent intent, IReadOnlyList<object> history) => effect.IfNotAsked(intent, history);
    public ValueTask<TIntent?> ReplaceAsync(TIntent intent, IReadOnlyList<object> history, ResolutionContext context) =>
        effect.ReplaceAsync(intent, history, context);
}
