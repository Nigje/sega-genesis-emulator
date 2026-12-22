namespace SegaGenisius.Emulator;

internal sealed record CommandLineOptions(
    string? CartridgePath,
    string? ScreenshotPath,
    int? FrameLimit,
    bool Trace,
    bool ShowWindow,
    bool ShowHelp = false)
{
    public const string Usage =
        "SegaGenisius.Emulator [ROM.bin|ROM.md|ROM.gen|ROM.zip] [--frames N] [--screenshot FILE.bmp] [--window] [--trace]";

    public static CommandLineOptions Parse(string[] args)
    {
        string? cartridgePath = null;
        string? screenshotPath = null;
        int? frameLimit = null;
        bool trace = false;
        bool showWindow = false;

        for (int i = 0; i < args.Length; i++)
        {
            string argument = args[i];
            switch (argument)
            {
                case "--help":
                case "-h":
                    return new CommandLineOptions(null, null, null, false, false, ShowHelp: true);
                case "--frames":
                    if (++i == args.Length || !int.TryParse(args[i], out int count) || count <= 0)
                        throw new ArgumentException("--frames requires a positive integer.");
                    frameLimit = count;
                    break;
                case "--screenshot":
                    if (++i == args.Length || !Path.GetExtension(args[i]).Equals(".bmp", StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("--screenshot requires a .bmp output path.");
                    screenshotPath = args[i];
                    break;
                case "--window":
                    showWindow = true;
                    break;
                case "--trace":
                    trace = true;
                    break;
                default:
                    if (cartridgePath != null || argument.StartsWith('-'))
                        throw new ArgumentException($"Unexpected argument: {argument}");
                    cartridgePath = argument;
                    break;
            }
        }

        return new CommandLineOptions(cartridgePath, screenshotPath, frameLimit, trace, showWindow);
    }
}
