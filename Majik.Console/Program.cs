using DotNetEnv;
using Majik.Console.Commands;

namespace Majik.Console;

/// <summary>
/// Diagnostic CLI shell. Hosts:
/// <list type="bullet">
/// <item><c>export-modern-cards</c> — regenerates the
///   <c>Majik.Core/CardData/Embedded/modern-cards.json.gz</c> seed from a
///   Scryfall bulk export. Replaces the one-shot SQLite dump from
///   PR #511 with a repeatable workflow.</item>
/// <item><c>generate-definitions</c> — writes and checks the generated card
///   definitions under <c>Majik.Core/CardData/Defined/Generated</c>.</item>
/// <item><c>replace-factories</c> — replaces hand-written card factories with
///   generated definitions.</item>
/// </list>
/// The SQLite + EF Core backed card import / keyword-analysis commands
/// were retired alongside the cards.db file in PR #511 — the engine now
/// reads its Modern-legal pool from the embedded gzipped JSON resource
/// in-process via <c>Majik.Core.CardData.EmbeddedCardRepository</c>.
/// </summary>
class Program
{
    static async Task<int> Main(string[] args)
    {
        // Load .env if present (legacy hook; nothing in this shell reads
        // it any more, but keep the side-effect so future commands can
        // pull API keys from a parent-dir .env without re-implementing).
        var currentDir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (currentDir != null)
        {
            var envPath = Path.Combine(currentDir.FullName, ".env");
            if (File.Exists(envPath))
            {
                Env.Load(envPath);
                break;
            }
            currentDir = currentDir.Parent;
        }

        if (args.Length > 0 &&
            args[0].Equals("export-modern-cards", StringComparison.OrdinalIgnoreCase))
        {
            return await ExportModernCardsCommand.RunAsync(args[1..]);
        }

        if (args.Length > 0 &&
            args[0].Equals("tune-bot-weights", StringComparison.OrdinalIgnoreCase))
        {
            return await Majik.Console.Commands.TuneBotWeightsCommand.RunAsync(args[1..]);
        }

        if (args.Length > 0 &&
            args[0].Equals("probe", StringComparison.OrdinalIgnoreCase))
        {
            return await ProbeCommand.RunAsync(args);
        }

        if (args.Length > 0 &&
            args[0].Equals("generate-definitions", StringComparison.OrdinalIgnoreCase))
        {
            return await GenerateDefinitionsCommand.RunAsync(args[1..]);
        }

        if (args.Length > 0 &&
            args[0].Equals("replace-factories", StringComparison.OrdinalIgnoreCase))
        {
            return await ReplaceFactoriesCommand.RunAsync(args[1..]);
        }

        var audit = args.Length > 0 && args[0].Equals("commander-audit", StringComparison.OrdinalIgnoreCase);
        if (audit || (args.Length > 0 && args[0].Equals("commander-acceptance-evidence", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                return audit
                    ? await CommanderAuditCommand.RunAsync(args[1..])
                    : await CommanderAcceptanceEvidenceCommand.RunAsync(args[1..]);
            }
            catch (Exception e) when (e is TypeLoadException or MissingMemberException
                or FileLoadException or FileNotFoundException or BadImageFormatException)
            {
                System.Console.Error.WriteLine("The Commander audit assemblies are incompatible. Rebuild the requested revision.");
                return 2;
            }
        }

        if (args.Length > 0 && args[0].Equals("commander-audit-compare", StringComparison.OrdinalIgnoreCase))
            return await CommanderAuditCompareCommand.RunAsync(args[1..], System.Console.Out, System.Console.Error);

        System.Console.WriteLine("Usage:");
        System.Console.WriteLine("  Majik.Console export-modern-cards <scryfall-bulk-file> [output-path] [--diff <old-seed>]");
        System.Console.WriteLine("  Majik.Console tune-bot-weights <archetype> [--games N] [--rounds R] [--strategy heuristic|mcts] [--step V] [--bad-start]");
        System.Console.WriteLine("  Majik.Console probe panel|<headName> [--n N] [--out DIR] [--concurrency C]");
        System.Console.WriteLine("  Majik.Console generate-definitions (--card <name> | --family <id> --awaiting | --line0 --awaiting | --existing) [--check] [--form cs|data] [--out <folder>]");
        System.Console.WriteLine("  Majik.Console " + CommanderAuditCommand.HelpText);
        System.Console.WriteLine("  Majik.Console " + CommanderAuditCompareCommand.HelpText);
        System.Console.WriteLine("  Majik.Console " + CommanderAcceptanceEvidenceCommand.HelpText);
        System.Console.WriteLine();
        System.Console.WriteLine(ExportModernCardsCommand.HelpText);
        System.Console.WriteLine();
        System.Console.WriteLine(Majik.Console.Commands.TuneBotWeightsCommand.HelpText);
        System.Console.WriteLine();
        System.Console.WriteLine(ProbeCommand.HelpText);
        System.Console.WriteLine();
        System.Console.WriteLine(GenerateDefinitionsCommand.HelpText);
        return 0;
    }
}
