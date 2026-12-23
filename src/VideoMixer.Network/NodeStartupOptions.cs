namespace VideoMixer.Network;

public sealed record NodeStartupOptions(string Name, int Port = 45777, bool Discoverable = true)
{
    public static string ValidateName(string name)
    {
        name = name.Trim();
        if (name.Length is < 1 or > 96 || name.Any(char.IsControl))
            throw new ArgumentException("Node name must contain 1–96 characters without control characters.");
        return name;
    }

    public static NodeStartupOptions? Parse(string[] args)
    {
        if (args.Length == 0) return null;
        if (args[0] != "--node") throw new ArgumentException("Use --node [--name \"Screen name\"] [--port 45777] [--no-discovery].");
        var name = Environment.MachineName; var port = 45777; var discoverable = true;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 1; i < args.Length; i++)
        {
            var option = args[i];
            if (!seen.Add(option)) throw new ArgumentException("Duplicate node option.");
            switch (option)
            {
                case "--name" when i + 1 < args.Length: name = ValidateName(args[++i]); break;
                case "--port" when i + 1 < args.Length:
                    if (!int.TryParse(args[++i], out port) || port is < 1024 or > 65535)
                        throw new ArgumentException("Node port must be between 1024 and 65535.");
                    break;
                case "--no-discovery": discoverable = false; break;
                default: throw new ArgumentException("Unknown or incomplete node option. Use --name, --port or --no-discovery.");
            }
        }
        return new(ValidateName(name), port, discoverable);
    }
}
