namespace Glance;

internal static partial class Cli
{
    static int CompareCommand(Options o) => throw new CliError("not_yet", "Compare is not built yet.", ExitUsage);
    static int Describe(Options o) => throw new CliError("not_yet", "Describe is not built yet.", ExitUsage);
    static string HelpText() => "glance-cli facts <model> [--material KEY | --density G_PER_CM3] [--units mm|in|cm|m|ft]\n";
}
