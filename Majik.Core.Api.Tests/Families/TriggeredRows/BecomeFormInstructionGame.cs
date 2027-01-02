using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The source, whatever it was, has only the new card type, and a creature form its size and creature type
/// (CR 205.1a, 613.1d, 613.4b).</summary>
internal sealed class BecomeFormInstructionGame : TriggerInstructionGame
{
    private const string Enchantment = "this permanent becomes an enchantment";
    private const string Beast = "this permanent becomes a 3/3 Beast creature";
    private const string Sized = "this creature has base power and toughness 4/4 until end of turn";

    internal override string Id => "become-form";
    internal override IReadOnlyList<string> Words => [Enchantment, Beast, Sized];

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) => words != Sized
        ? base.HeadsFor(at, words)
        : at is YourCastEventGame ? ["Whenever you cast a noncreature spell"] : [];

    internal override string? Excludes(TriggerEventGame at, string head, string words) => at.CannotChangeSource;

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        if (words != Enchantment && words != Beast)
            return InstructionGame.WatchBaseSize(source, words);
        var identity = source.Ref;
        var kept = CurrentCharacteristics.Types(source).Order().ToArray();
        return times =>
        {
            if (!source.IsPresentOnBattlefield || source.Ref != identity) return;
            if (times == 0)
            {
                Assert.Equal(kept, CurrentCharacteristics.Types(source).Order().ToArray());
                return;
            }

            Assert.Equal([words == Beast ? CardType.Creature : CardType.Enchantment], CurrentCharacteristics.Types(source));
            if (words != Beast) return;
            Assert.Contains(CardSubtype.Beast, CurrentCharacteristics.Subtypes(source));
        };
    }
}
