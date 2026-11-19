namespace Glance;

internal static partial class Cli
{
    static int PictureCommand(Options o) => throw new CliError("not_yet", "Pictures are not built yet.", ExitUsage);
    static int CompareCommand(Options o) => throw new CliError("not_yet", "Compare is not built yet.", ExitUsage);
    static int Describe(Options o) => throw new CliError("not_yet", "Describe is not built yet.", ExitUsage);
    static string HelpText() => "glance-cli facts <model> [--material KEY | --density G_PER_CM3] [--units mm|in|cm|m|ft]\n";
}

internal static class Mcp
{
    public static int Serve(Options o) => throw new CliError("not_yet", "The MCP server is not built yet.", Cli.ExitUsage);
}
