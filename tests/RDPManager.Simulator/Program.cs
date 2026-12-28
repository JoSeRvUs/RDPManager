using System.Net;
using System.Net.Sockets;
using RDPManager.Simulator;

// server <behavior> <port> [address]          a fake RDP server; prints every visit
// proxy  <host[:port]> <port> [address]       a fault proxy; commands on stdin and on TCP <port + 1> (127.0.0.1)
if (args.Length < 3 || !int.TryParse(args[2], out var port))
{
    Console.WriteLine("""
        Simulates Remote Desktop faults for testing.
          server <behavior> <port> [address]
          proxy  <host[:port]> <port> [address]
        """);
    Console.WriteLine("Behaviors: " + string.Join(", ", Enum.GetNames<ServerBehavior>()));
    Console.WriteLine("Proxy commands: cut, freeze, resume, refuse, accept, delay <ms>, count");
    return 1;
}

var address = args.Length > 3 ? IPAddress.Parse(args[3]) : IPAddress.Loopback;
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};

switch (args[0])
{
    case "server" when Enum.TryParse<ServerBehavior>(args[1], ignoreCase: true, out var behavior):
    {
        await using var server = new FakeRdpServer(behavior, address: address, port: port);
        Console.WriteLine($"{behavior} on {address}:{server.Port}");
        while (!stop.IsCancellationRequested)
        {
            while (server.Visits.TryDequeue(out var visit))
            {
                Console.WriteLine($"#{visit.Number}: negotiated={visit.Negotiated} certificate={visit.Certificate ?? "-"} client sent: {visit.FirstData}");
            }

            await Task.Delay(100);
        }

        return 0;
    }

    case "proxy":
    {
        var target = args[1].Split(':');
        await using var proxy = new FaultProxy(target[0], target.Length > 1 ? int.Parse(target[1], System.Globalization.CultureInfo.InvariantCulture) : 3389, address, port);
        Console.WriteLine($"{address}:{proxy.Port} -> {args[1]}");
        using var control = new TcpListener(IPAddress.Loopback, proxy.Port + 1);
        control.Start();
        try
        {
            while (true)
            {
                using var client = await control.AcceptTcpClientAsync(stop.Token);
                using var reader = new StreamReader(client.GetStream());
                await using var writer = new StreamWriter(client.GetStream()) { AutoFlush = true };
                if (await reader.ReadLineAsync(stop.Token) is { } command)
                {
                    var result = proxy.Execute(command);
                    Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {command}: {result}");
                    await writer.WriteLineAsync(result);
                }
            }
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
    }

    default:
        Console.WriteLine("Unknown simulation. Behaviors: " + string.Join(", ", Enum.GetNames<ServerBehavior>()));
        return 1;
}
