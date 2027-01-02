using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class BecomeFormSpellGame : BoardSpellGame
{
    internal override string Row => BecomeFormRow.Name;
    internal override string Words => "target creature has base power and toughness 1/1 until end of turn";
    internal override IEnumerable<string> OtherWords =>
    [
        "target creature has power and toughness 1/1 until end of turn",
        "target creature has base toughness and power 1/1 until end of turn",
        "target creature have base power and toughness 1/1 until end of turn",
        "target creature has base power and toughness 1/- until end of turn",
        "target creature has base power and toughness 1/1 until next upkeep",
        "target creature has base power and toughness 1/1 for end of turn",
        "target creature has base power and toughness 1/1 until end of combat",
        "Until end of turn, target creature has base power and toughness 4/4, gains all permanent types, and gains flying",
        "Until end of turn, target creature has base power and toughness 4/4, gains all creature types, and loses flying",
    ];

    [GeneratedRegex(@"base power and toughness (-?\d+|X)/(-?\d+|X)", RegexOptions.CultureInvariant)]
    private static partial Regex PrintedSize();

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var size = PrintedSize().Match(words);
        var setter = $"{Number(1)}/{Number(2)}";
        string Number(int group) => size.Groups[group].Value == "X" ? "3" : size.Groups[group].Value;
        var allied = words.Contains("target creature you control", StringComparison.Ordinal);
        var first = casters[0];
        var target = Place(allied ? first : foe);
        var extra = Place(first);
        var other = Place(foe);
        var all = new[] { target, extra, other };
        var byPlayer = words.Contains("target player controls", StringComparison.Ordinal);
        var chosen = byPlayer ? new object[] { foe }
            : words.Contains("target ", StringComparison.Ordinal) ? new object[] { target } : [];
        var touched = byPlayer ? [target, other] : chosen.Length > 0 ? [target] : all.Where(permanent =>
            words.Contains("your opponents control", StringComparison.Ordinal)
                ? casters.Any(caster => caster != permanent.Controller)
                : casters.Contains(permanent.Controller)).ToArray();
        var loses = words.Contains("loses all abilities", StringComparison.Ordinal);
        var addsArtifact = words.Contains("artifact creature with base power and toughness", StringComparison.Ordinal);
        var addsTypes = words.Contains("in addition to its other types", StringComparison.Ordinal);
        var (colors, types) = InstructionGame.ReadFormShape(words);
        var newColor = colors.Length == 0 ? "green" : string.Join(",", colors);
        var grants = new[] { "First strike", "Flying", "Haste", "Hexproof", "Trample", "Vigilance" };
        var granted = grants.Where(keyword => words.Contains(keyword.ToLowerInvariant(), StringComparison.Ordinal)).ToArray();

        Permanent Place(Player player)
        {
            var permanent = (Permanent)Put(game, player, "Ancient Brontodon");
            game.Services.Effects.Register(AbilityEffects.Grant(permanent, "Vigilance"));
            return permanent;
        }

        string Observe(Permanent permanent)
        {
            if (!permanent.IsPresentOnBattlefield) return "gone";
            return string.Join("/", permanent.GetEffectivePower(), permanent.GetEffectiveToughness(),
                CurrentCharacteristics.HasType(permanent, CardType.Artifact),
                string.Join(",", CurrentCharacteristics.Subtypes(permanent).Select(type => type.ToString()).Order()),
                string.Join(",", CurrentCharacteristics.Colors(permanent).Select(color => color.ToString().ToLowerInvariant()).Order()),
                CombatAbilities.HasKeyword(permanent, "Vigilance"),
                string.Join(",", grants.Where(keyword => keyword != "Vigilance" && CombatAbilities.HasKeyword(permanent, keyword))));
        }

        string Expected(Permanent permanent)
        {
            var changed = touched.Contains(permanent);
            if (changed && setter.EndsWith("/0", StringComparison.Ordinal)) return "gone";
            var type = changed && words.Contains("gains all creature types", StringComparison.Ordinal)
                ? string.Join(",", CreatureTypes.AllSubtypes.Select(value => value.ToString()).Order())
                : !changed || types.Length == 0 ? "Dinosaur" : string.Join(",",
                    types.Concat(addsTypes ? ["Dinosaur"] : []).Distinct().Order());
            return $"{(changed ? setter : "9/9")}/{changed && addsArtifact}/{type}/" +
                $"{(changed ? newColor : "green")}/{!changed || !loses || granted.Contains("Vigilance")}/" +
                (changed ? string.Join(",", granted.Where(keyword => keyword != "Vigilance")) : "");
        }

        return new(() => string.Join(" ", all.Select(Observe)), string.Join(" ", all.Select(Expected)))
        {
            Chosen = chosen,
        };
    }
}

[Trait("Category", "Guard")]
public sealed class BecomeFormSpellProofTests
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = BecomeFormRow.Name;
    private static BoardSpellGame Game => (BoardSpellGame)SpellRowGame.For(Row);

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Row)]
    public Task BaseSizeChanges() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Row};{Game.Words}"));

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Row)]
    public Task AnotherController() => Game.PlayCard("Diminish", Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Row)]
    public Task ThreeSeats() => Game.PlayCard("Diminish", Variant.ThreeSeats);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Row)]
    public Task Copy() => Game.PlayCard("Diminish", Variant.Copy);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Row)]
    public Task Countered() => Game.CounteredThenCastAgain("Diminish", Variant.Plain);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Row)]
    public Task GraveyardReplacement() => Game.Play("Diminish", Variant.Plain, 2, restInPeace: true);
}
