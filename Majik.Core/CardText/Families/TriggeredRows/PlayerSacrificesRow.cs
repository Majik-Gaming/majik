using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The targeting object's controller sacrifices a permanent, or the source's controller sacrifices a land after a hit (CR 603.2, 701.21a).</summary>
internal sealed class PlayerSacrificesRow : TriggerInstructionRow
{
    private const string Verb = NamedPlayerWords.TargetingController + " sacrifices ";
    private const string Choice = " of their choice";
    private const string Self = "sacrifice ";
    private const string Land = Self + "a land";

    internal override string Id => "player-sacrifices";
    internal override bool Joins(EffectDef effect) => false;
    internal override TriggerOffer Needs(EffectDef effect) => NamedPlayerWords.Needs(((EffectDef.PlayerSacrifices)effect).Who);
    internal override bool Records(EffectDef effect) => effect is EffectDef.PlayerSacrifices;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.PlayerSacrifices
        { Who: Drawers.You, What: ObjectFilter.HasCardType { Type: CardType.Land } }
        or EffectDef.PlayerSacrifices
        { Who: Drawers.TriggeringPlayer { Wording: EventPlayerWording.TargetingController } };

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is not EffectDef.PlayerSacrifices { Who: Drawers.You }
        || trigger is TriggerDef.WatchedDamage { By.Kind: DamageSubjectKind.Self, Receiving: false, NamesPlayer: true };

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        if (!phrase.AsStep && text == Land)
            return new EffectDef.PlayerSacrifices(new Drawers.You(), ObjectFilter.Is(CardType.Land));
        if (phrase.AsStep || text.Length <= Verb.Length + Choice.Length || !text.StartsWith(Verb, StringComparison.Ordinal)
            || !text.EndsWith(Choice, StringComparison.Ordinal)) return null;
        var noun = text[Verb.Length..^Choice.Length];
        return OpponentsSacrificeNontokenEffectFamily.KindOf(noun) is { } what
            && OpponentsSacrificeNontokenEffectFamily.Noun(what) == noun
            ? new EffectDef.PlayerSacrifices(new Drawers.TriggeringPlayer(EventPlayerWording.TargetingController), what)
            : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.PlayerSacrifices { Who: var who, What: var what }
            && OpponentsSacrificeNontokenEffectFamily.Noun(what) is { } noun
            ? who is Drawers.You ? Self + noun : Verb + noun + Choice : null;
}
