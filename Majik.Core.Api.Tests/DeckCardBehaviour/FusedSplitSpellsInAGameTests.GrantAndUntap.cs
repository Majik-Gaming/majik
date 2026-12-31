using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed partial class FusedSplitSpellsInAGameTests
{
    private static bool GrantsAndUntaps(CardDefinition? definition) => definition is
    {
        HasFusableSpellFaces: true,
        Faces: [
            { Spell.Effect: EffectDef.Instructions { Steps: [EffectDef.GrantKeywords, EffectDef.Untap] } },
            { Spell.Effect: EffectDef.GrantKeywords }]
    };

    private static async Task PlayGrantAndUntap(TestGame game, Card card, string way)
    {
        var you = game.Alice;
        var mine = (Permanent)game.Place(you, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        mine.Tap();
        theirs.Tap();
        var faces = card.Definition!.Faces;
        var left = (EffectDef.GrantKeywords)((EffectDef.Instructions)faces[0].Spell!.Effect).Steps[0];
        var right = (EffectDef.GrantKeywords)faces[1].Spell!.Effect;
        var chosen = way switch
        {
            CastOptions.SplitLeftId => new[] { faces[0] },
            CastOptions.SplitRightId => new[] { faces[1] },
            _ => faces.ToArray(),
        };
        var allNames = faces.Select(face => face.Printed.Name).ToArray();
        Assert.Equal(allNames, CardNames.Of(card));
        var price = chosen.Select(face => ManaCost.Parse(face.Printed.ManaCost)).Aggregate((a, b) => a.Combine(b));
        game.AddMana(you, price.ToBraceString());
        var option = Assert.Single(CastOptions.Candidates(you, game.Context(you)),
            candidate => ReferenceEquals(candidate.Card, card) && candidate.Id == way);
        var keywordsAtUntap = new List<string>();
        game.Services.EventBus.Subscribe<PermanentUntappedEvent>(e =>
        {
            if (ReferenceEquals(e.Permanent, mine))
                keywordsAtUntap.AddRange(left.Keywords.Concat(right.Keywords).Select(keyword => keyword.Name)
                    .Where(keyword => CombatAbilities.HasKeyword(mine, keyword)));
        });

        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(card, [], AlternativeCost: option.Alternative)));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Equal(price.TotalValue, SpellManaValue.Of(spell));
        Assert.Equal(price.TotalValue, spell.ManaSpent.Total);
        Assert.Equal(chosen.Select(face => face.Printed.Name), CardNames.Of(card));
        Assert.Equal(chosen.SelectMany(face => CardColors.OfManaCost(face.Printed.ManaCost)).Distinct().Order(),
            CardColors.GetColors(card).Order());
        await game.ResolveAsync();

        var didLeft = way != CastOptions.SplitRightId;
        var didRight = way != CastOptions.SplitLeftId;
        Assert.Equal(didLeft ? left.Keywords.Select(keyword => keyword.Name) : [], keywordsAtUntap);
        Assert.Equal(!didLeft, mine.IsTapped);
        Assert.True(theirs.IsTapped);
        Assert.All(left.Keywords, keyword => Assert.Equal(didLeft, CombatAbilities.HasKeyword(mine, keyword.Name)));
        Assert.All(right.Keywords, keyword => Assert.Equal(didRight, CombatAbilities.HasKeyword(mine, keyword.Name)));
        Assert.All(left.Keywords.Concat(right.Keywords), keyword => Assert.False(CombatAbilities.HasKeyword(theirs, keyword.Name)));
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Equal(allNames, CardNames.Of(card));
    }
}
