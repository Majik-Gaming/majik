using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OrderedStepsSpellInAGameTests
{
    [GeneratedRegex(@"^(?:Destroy target (?<destroy>land|creature with flying)\. |(?<exile>Exile target creature or planeswalker)\. )?"
        + @"(?<damage>[^.]+? deals \d+ damage to (?:(?<opponents>each opponent)|each [^.]+?))(?: and you gain (?<life>\d+) life)?\."
        + @"(?<scry> Scry 1\.)?(?<blood> Create a Blood token\.)?$")]
    private static partial Regex GroupDamageAmongSteps();

    // CR 608.2c, 120.4: what the sentence before destroyed is gone before the group is read, and the group is hit at once.
    private static async Task DealsGroupDamageAmongItsSteps(string name, int seats, Match words)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var (you, foe) = (game.Alice, game.Bob);
        var opponentsOnly = words.Groups["opponents"].Success;
        var damage = opponentsOnly ? null : FixedGroupDamageWords.Read(words.Groups["damage"].Value);
        Assert.True(opponentsOnly || damage is not null, $"'{words.Groups["damage"].Value}' is no group these games know.");
        damage?.Arrange(game, you);
        Permanent? target = words.Groups["destroy"].Value switch
        {
            "land" => (Permanent)game.Place(foe, "Forest"),
            "creature with flying" => (Permanent)game.Place(foe, "Serra Angel"),
            _ when words.Groups["exile"].Success => (Permanent)game.Place(foe, "Grizzly Bears"),
            _ => null,
        };
        var hits = game.Record<DamageDealtEvent>();
        var scries = new List<KeywordActionEvent>();
        game.Services.EventBus.Subscribe<KeywordActionEvent>(action =>
        {
            if (action.Action != KeywordActionFamilies.Scry) return;
            // CR 608.2c: the damage is dealt before the scry.
            Assert.NotEmpty(hits);
            scries.Add(action);
        });
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var card = await ScenarioKit.Cast(game, you, name, FaceCast.PoolMana(row.ManaCost), target is null ? [] : [target]);
        var expected = damage?.Recipients(game, you, null)
            .Where(hit => !ReferenceEquals(hit, target)).ToArray()
            ?? game.Players.Where(seat => seat != you).Cast<object>().ToArray();
        await game.ResolveAsync();

        var amount = int.Parse(Regex.Match(words.Groups["damage"].Value, @"deals (\d+)").Groups[1].Value,
            System.Globalization.CultureInfo.InvariantCulture);
        Assert.NotEmpty(expected);
        Assert.Equal(expected.Length, hits.Count);
        Assert.All(expected, hit => Assert.Equal(amount,
            Assert.Single(hits, dealt => ReferenceEquals((object?)dealt.TargetPlayer ?? dealt.TargetCard, hit)).Amount));
        if (target is not null)
            Assert.Equal(words.Groups["exile"].Success ? ZoneType.Exile : ZoneType.Graveyard, target.Zone);
        var gain = words.Groups["life"].Success ? PrintedNumber(words, "life") : 0;
        Assert.Equal(20 + gain - hits.Where(hit => hit.TargetPlayer == you).Sum(hit => hit.Amount), you.LifeTotal);
        Assert.Equal(words.Groups["scry"].Success ? 1 : 0, scries.Count);
        Assert.Equal(words.Groups["blood"].Success ? 1 : 0,
            you.Zones.Battlefield.CardsView.Count(permanent => permanent.Name == "Blood Token"));
        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }
}
