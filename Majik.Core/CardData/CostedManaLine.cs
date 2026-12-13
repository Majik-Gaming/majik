using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData;

/// <summary>
/// #4074 — a printed mana ability whose whole cost the engine lowers
/// (CR 605.1a, 602.2b): "{T}, Pay {E}: Add one mana of any color." (CR 107.14).
/// The line is read whole or not at all: an unread cost, output or tail leaves
/// it unbound and in the mana inventory, never bound in part or for free.
/// </summary>
/// <param name="Energy">The energy the line's "Pay {E}" asks for.</param>
/// <param name="Outputs">The mana the line can add; one ability for each.</param>
internal sealed record CostedManaLine(int Energy, IReadOnlyList<ManaCost> Outputs)
{
    private const string EnergySymbol = "{E}";

    private static readonly Regex WholeLine = new(
        @"^\{T\}, Pay (?<energy>(?:\{E\})+): Add (?<output>[^.]+)\.$", RegexOptions.CultureInvariant);

    /// <summary>Reads one printed line; null when the engine does not lower all of it.</summary>
    internal static CostedManaLine? Read(string line)
    {
        var match = WholeLine.Match(line.Trim());
        if (!match.Success || OracleManaBinder.ManaAndTapOutputs(match.Groups["output"].Value) is not { } outputs)
            return null;
        return new(match.Groups["energy"].Length / EnergySymbol.Length, outputs);
    }

    /// <summary>Gives <paramref name="permanent"/> the line's abilities. The tap
    /// is the mana ability's own check and the energy is paid by the ability, so
    /// nothing captures the permanent: a copy re-homes them (CR 707.2).</summary>
    internal void Bind(Permanent permanent, Player controller)
    {
        foreach (var output in Outputs)
            permanent.AddAbility(new ManaAbility(permanent, controller, output,
                canActivateCheck: null, additionalCostPayer: ManaAbilityCosts.PayEnergy(Energy)));
    }
}
