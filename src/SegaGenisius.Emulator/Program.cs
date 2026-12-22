using System.Diagnostics;
using SegaGenisius.Core.Memory;

namespace SegaGenisius.Emulator;

internal static class Program
{
    private const int DemoFrames = 30;

    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            CommandLineOptions options = CommandLineOptions.Parse(args);
            if (options.ShowHelp)
            {
                Console.WriteLine(CommandLineOptions.Usage);
                return 0;
            }

            return Run(options);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static int Run(CommandLineOptions options)
    {
        string? path = options.CartridgePath;
        string? screenshot = options.ScreenshotPath;
        if (options.ShowWindow && !OperatingSystem.IsWindows())
            throw new ArgumentException("--window requires Windows.");
        if (path != null && screenshot != null && SamePath(path, screenshot))
            throw new ArgumentException("The screenshot path must be different from the cartridge path.");

        CartridgeImage cartridge = CartridgeImage.Load(path);
        Console.WriteLine($"{cartridge.Title} ({(cartridge.IsPal ? "PAL" : "NTSC")})");
        var machine = new EmulatorMachine(cartridge, options.Trace);

        string? saveFile = path != null && machine.Memory.HasSaveRam ? Path.ChangeExtension(path, ".srm") : null;
        if (saveFile != null && screenshot != null && SamePath(saveFile, screenshot))
            throw new ArgumentException("The screenshot path must be different from the cartridge save path.");
        if (saveFile != null && File.Exists(saveFile))
            machine.Memory.LoadSRam(saveFile);
        byte[]? initialSave = saveFile == null ? null : (byte[])machine.Memory.SramData.Clone();
        machine.Cpu.Start(0);

        int? frameLimit = options.FrameLimit;
        bool interactive = options.ShowWindow || (path != null && frameLimit is null);
        if (!interactive && frameLimit is null)
            frameLimit = DemoFrames;
        using var window = interactive && OperatingSystem.IsWindows() ? new GameWindow(cartridge.Title) : null;
        if (interactive && window is null)
            Console.WriteLine("Esc/Q quits, R resets, F1 dumps registers. Ctrl+C also stops the emulator.");

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
        Console.CancelKeyPress += cancel;
        try
        {
            int frames = RunFrames(machine, window, interactive, frameLimit, cancellation.Token);
            Console.WriteLine($"Ran {frames} frame(s). {machine.Cpu.Registers.Dump()}");
            if (screenshot != null)
                BitmapScreenshot.Write(screenshot, machine.Video.FrameBuffer, machine.Video.FrameWidth, machine.Video.FrameHeight);
            return machine.Cpu.Running ? 0 : 1;
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
            if (machine.Cpu.Running && saveFile != null && !machine.Memory.SramData.AsSpan().SequenceEqual(initialSave))
                Save(machine.Memory, saveFile);
        }
    }

    private static int RunFrames(EmulatorMachine machine, GameWindow? window, bool interactive, int? frameLimit,
        CancellationToken cancellation)
    {
        int frames = 0;
        double nextFrame = 0;
        var timer = Stopwatch.StartNew();

        while (machine.Cpu.Running && !cancellation.IsCancellationRequested && (!frameLimit.HasValue || frames < frameLimit.Value))
        {
            if (interactive && !ProcessInput(machine, window))
                break;

            ReadOnlySpan<short> audio = machine.RunFrame();
            window?.Present(machine.Video.FrameBuffer, machine.Video.FrameWidth, machine.Video.FrameHeight, audio);
            frames++;

            if (interactive)
            {
                double now = timer.Elapsed.TotalSeconds;
                nextFrame = Math.Max(nextFrame + machine.FrameSeconds, now);
                if (nextFrame > now)
                    Thread.Sleep(TimeSpan.FromSeconds(nextFrame - now));
            }
        }

        return frames;
    }

    private static bool ProcessInput(EmulatorMachine machine, GameWindow? window)
    {
        if (window != null)
        {
            if (!window.PumpEvents())
                return false;
            if (window.TakeReset())
                machine.Reset();
            machine.SetControllerButtons(window.ReadButtons());
            if (window.TakeDebug())
                Console.WriteLine(machine.Cpu.Registers.Dump());
        }
        else if (!Console.IsInputRedirected && Console.KeyAvailable)
        {
            switch (Console.ReadKey(intercept: true).Key)
            {
                case ConsoleKey.Escape:
                case ConsoleKey.Q:
                    return false;
                case ConsoleKey.R:
                    machine.Reset();
                    break;
                case ConsoleKey.F1:
                    Console.WriteLine(machine.Cpu.Registers.Dump());
                    break;
            }
        }
        return true;
    }

    private static bool SamePath(string first, string second) =>
        string.Equals(Path.GetFullPath(first), Path.GetFullPath(second),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static void Save(MemoryManager memory, string path)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            memory.SaveSRam(temporary);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
