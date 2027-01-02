using Majik.Core.Cards;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    public partial record Sequence
    {
        private static bool IsGroupReference(StepSubject subject) =>
            subject is StepSubject.Them or StepSubject.They or StepSubject.ThoseCreatures or StepSubject.TheOtherControls;

        private static bool HasGroupReference(Seq<StepSubject> subjects)
        {
            for (var i = 0; i < subjects.Count; i++)
                if (IsGroupReference(subjects[i])) return true;
            return false;
        }

        private static (Card Card, ObjectRef Reference)[] RememberGroup(IReadOnlyList<object> named) =>
            [.. named.OfType<Permanent>().Select(card => ((Card)card, card.Ref))];

        // CR 400.7, 608.2c. A pronoun carries the original group across sentences and intervening steps.
        private static IReadOnlyList<object> PresentGroup((Card Card, ObjectRef Reference)[]? named) =>
            named is null ? [] : [.. named.Select(objectRef => TrackedObject.OnBattlefield(objectRef.Card, objectRef.Reference))
                .OfType<Permanent>()];
    }
}
