using System.IO;
using System.IO.Pipes;

namespace Husnexa.Services;

/// <summary>
/// Keeps one Husnexa window. Selecting several files and choosing
/// "Compress with Husnexa" starts one process per file; every extra
/// process hands its file to the first one through a named pipe and exits.
/// </summary>
public static class SingleInstanceService
{
    private static readonly string Id = "Husnexa-" + Environment.UserName;
    private static Mutex? _mutex;

    /// <summary>True when this is the first instance (and now owns the mutex).</summary>
    public static bool TryBecomePrimary()
    {
        _mutex = new Mutex(initiallyOwned: true, name: Id + "-mutex", out var created);
        return created;
    }

    /// <summary>Sends file paths to the running instance. False if it can't be reached.</summary>
    public static bool SendToPrimary(string[] paths)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", Id + "-pipe", PipeDirection.Out);
            client.Connect(5000);
            using var w = new StreamWriter(client);
            foreach (var p in paths) w.WriteLine(p);
            w.Flush();
            return true;
        }
        catch { return false; }
    }

    /// <summary>Listens for paths from later instances for the rest of the app's life.</summary>
    public static void StartListening(Action<string[]> onFiles)
    {
        Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    using var server = new NamedPipeServerStream(Id + "-pipe", PipeDirection.In,
                        NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync();
                    using var r = new StreamReader(server);
                    var lines = new List<string>();
                    string? line;
                    while ((line = await r.ReadLineAsync()) != null)
                        if (!string.IsNullOrWhiteSpace(line)) lines.Add(line.Trim());
                    if (lines.Count > 0) onFiles(lines.ToArray());
                }
                catch { await Task.Delay(200); }
            }
        });
    }
}
