using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Tokens;

namespace Majik.Core.Effects;

internal sealed class ModifyTokenCreation(Permanent source, IAbility ability, TokenCreationReplacementDef def)
    : IReplacementEffect<TokenCreationIntent>, IReplacementSource
{
    private readonly TokenFactory.TokenSpec? _extra = def.Extra switch
    {
        EffectDef.CreateCreatureTokens creature => creature.TokenSpec(),
        EffectDef.CreatePredefinedTokens predefined => TokenFactory.PredefinedSpec(predefined.Token),
        _ => null,
    };

    public ICard Source => source;
    public bool OneShot => false;
    public object Tag => (this, source.Ref);
    internal bool IsMultiplier => _extra is null;
    internal bool IsUnfilteredMultiplier => IsMultiplier && def.Type is null && def.Kind is null;

    public bool Applies(TokenCreationIntent intent, IReadOnlyList<object> history)
    {
        if (intent.Controller.HasLost || !source.IsPresentOnBattlefield || source.IsFaceDown || !source.HasAttachedAbility(ability)
            || source.Controller is not { HasLost: false } controller
            || def.Wording != TokenCreationWording.AnyPlayer && !ReferenceEquals(controller, intent.Controller)
            || def.Wording == TokenCreationWording.EffectUnderYourControl && !intent.ByEffect)
            return false;

        for (var i = 0; i < intent.PartCount; i++)
            if (Matches(intent.PartAt(i))) return true;
        return false;
    }

    private bool Matches(TokenCreationPart part) =>
        part.Count > 0 && (def.Type is not { } type || part.Spec.HasType(type))
        && (def.Kind is not { } kind || part.Spec.Subtypes?.Contains(kind.Subtype) == true
            && (kind.StatedName is not { } name || part.Spec.Name == name));

    public TokenCreationIntent Replace(TokenCreationIntent intent, IReadOnlyList<object> history)
    {
        if (IsUnfilteredMultiplier) return intent.Multiply(def.Multiplier);
        if (_extra is not { } extra)
        {
            var parts = ImmutableArray.CreateBuilder<TokenCreationPart>(intent.Additional.Length);
            foreach (var part in intent.Additional)
                parts.Add(Matches(part) ? part with { Count = checked(part.Count * def.Multiplier) } : part);
            return intent with
            {
                Count = Matches(intent.PartAt(0)) ? checked(intent.Count * def.Multiplier) : intent.Count,
                Additional = parts.MoveToImmutable(),
                ByEffect = true,
            };
        }

        var added = 0;
        var addedTapped = 0;
        for (var i = 0; i < intent.PartCount; i++)
        {
            var part = intent.PartAt(i);
            if (!Matches(part)) continue;
            if (part.EntersTapped) addedTapped = checked(addedTapped + part.Count);
            else added = checked(added + part.Count);
        }
        var combined = intent.Additional;
        if (def.PerMatchingToken)
        {
            if (added > 0) combined = combined.Add(new(extra, added));
            if (addedTapped > 0) combined = combined.Add(new(extra, addedTapped, EntersTapped: true));
        }
        else combined = combined.Add(new(extra, 1, EntersTapped: added == 0));
        return intent with { Additional = combined, ByEffect = true };
    }
}
