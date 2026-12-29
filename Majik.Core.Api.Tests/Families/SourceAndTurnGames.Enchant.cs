using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SourceAndTurnGames
{
    internal static bool HasActivatedAuraChange(CardEntity card) =>
        card.OracleText?.Contains("Enchanted creature", StringComparison.Ordinal) == true
        && NamedCardFactory.DeclaredDefinitionOf(card.Name) is { } definition
        && definition.Faces[0].Abilities.OfType<EnchantCreatureFamily.EnchantCreatureDef>()
            .Any(enchant => enchant.Allowed == EnchantCreatureFamily.Host.Creature)
        && definition.Faces[0].Abilities.OfType<ActivatedAbilityDef>()
            .Any(ability => TurnChangeRows.Of(ability.Effect)?.Who is Affected.AttachedHost { Attachment: Attachment.Enchanted });

    internal static async Task CastTurnChangeAura(string name)
    {
        using var game = Table.New(Variant.Plain);
        var you = Table.Of(game).You;
        var aura = game.Place(you, name, ZoneType.Hand);
        var ours = (Permanent)game.Place(you, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Players.First(seat => seat != you), "Grizzly Bears");
        game.Place(you, "Sol Ring");
        game.SetTurn(you);
        ManaPayment.Add(game, you, ManaPayment.Pay(aura.ManaCost, 0, 0).Units);
        Assert.True(await game.CastAsync(you, aura, theirs));
        Assert.True(game.Script(you).TargetRequestsSeen.Single().LegalCandidates.ToHashSet().SetEquals([ours, theirs]));
        await game.ResolveAsync();
        Assert.Same(theirs, Assert.IsAssignableFrom<Permanent>(aura).AttachedTo);
        game.Leave(theirs, ZoneType.Exile);
        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
    }
}
