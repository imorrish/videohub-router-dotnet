using CushtyUI.Hosting;

int size = 16;
int port = 9990;
string? host = null;

for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--host" when i + 1 < args.Length:
            host = args[++i];
            break;
        case "--port" when i + 1 < args.Length && int.TryParse(args[i + 1], out int parsedPort):
            port = parsedPort;
            i++;
            break;
        case "--size" when i + 1 < args.Length && int.TryParse(args[i + 1], out int parsedSize):
            size = parsedSize;
            i++;
            break;
        case "--headless":
        case "--live":
            break;
        case "-c" or "--ask" when i + 1 < args.Length:
            i++;
            break;
        case "--help":
            Console.WriteLine("videohub-router-dotnet [--host HOST] [--port 9990] [--size 16]");
            return 0;
        default:
            throw new ArgumentException($"Unknown or incomplete option: {args[i]}");
    }
}

if (port is < 1 or > 65535)
{
    throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 1 and 65535.");
}

IRouterBackend backend = host is null
    ? new SimulatorRouter(size)
    : new VideohubClient(host, port);

return DesktopHost.Run(new RouterApp(backend), new WindowOptions
{
    Title = "Videohub Router",
    Width = 1200,
    Height = 760,
    MinWidth = 600,
    MinHeight = 420,
});
