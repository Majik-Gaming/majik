using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily("static-goad")]
public sealed class StaticGoadLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    private static readonly StaticGoadFamily Family = new();

    public static TheoryData<string> Cards() => Family.Cards();

    public static IPlaysLine LineGame => new CardLineGame(Play);

    public static bool Plays(CardEntity card, PrintedLine line) =>
        NamedCardFactory.DefinitionOf(card.Name)?.Faces is [var face]
        && Family.Read(card, line) is { } reading
        && Family.Define(reading) is [RuleEffects.GoadDesignation frame]
        && frame.Definition.Affects is AttachedToSelector or ZoneSelector { Filter: ObjectFilter.HasCardSubtype }
        && face.Abilities.Contains(frame);

    [Theory]
    [MemberData(nameof(Cards))]
    public Task EveryClaimedLineAppliesOnceAndEndsWithItsSource(string name) => Play(name, Family.LinesOf(name));

    private static Task Play(string name, IReadOnlyList<FoundLine> lines)
    {
        Assert.NotEmpty(lines);
        foreach (var line in lines)
        {
            var frame = Assert.IsType<RuleEffects.GoadDesignation>(Assert.Single(Family.Define(line.Reading)!.Value));
            using var game = new TestGame();
            var member = (Permanent)game.Place(game.Bob, "Grizzly Bears");
            var bystander = (Permanent)game.Place(game.Bob, "Grizzly Bears");
            if (frame.Definition.Affects is ZoneSelector { Filter: ObjectFilter.HasCardSubtype subtype })
                game.Services.Effects.Register(TypeEffects.AddSubtype(member, subtype.Subtype));
            var source = (Permanent)game.Place(game.Alice, name);
            if (frame.Definition.Affects is AttachedToSelector) source.AttachTo(member);

            var (power, toughness) = frame.Bonus ?? (0, 0);
            Assert.Equal((2 + power, 2 + toughness), (member.GetEffectivePower(), member.GetEffectiveToughness()));
            Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(member));
            Assert.Equal((2, 2), (bystander.GetEffectivePower(), bystander.GetEffectiveToughness()));
            Assert.Null(game.Game.GoaderIdsInTurnOrder(bystander));
            game.Leave(source, ZoneType.Graveyard);
            Assert.Equal((2, 2), (member.GetEffectivePower(), member.GetEffectiveToughness()));
            Assert.Null(game.Game.GoaderIdsInTurnOrder(member));
        }
        return Task.CompletedTask;
    }
}
