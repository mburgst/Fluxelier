namespace VideoMixer.Desktop;

/// <summary>The dedicated launcher shares the UI/render owner and all runtime assets.</summary>
public static class NodeEntryPoint
{
    [STAThread]
    public static void Run(string[] args) => Program.Main(args.Length > 0 &&
        args[0] is "--system-info" or "--smoke-test" ? args : ["--node", .. args]);
}
