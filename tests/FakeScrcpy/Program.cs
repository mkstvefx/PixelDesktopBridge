using System.Globalization;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

// Stands in for scrcpy in the unit tests. It says and does what the test tells it, over a connection to the test's own ADB server.
int port = int.Parse(Environment.GetEnvironmentVariable("ANDROID_ADB_SERVER_PORT")!, CultureInfo.InvariantCulture);
using var connection = new TcpClient("127.0.0.1", port);
using NetworkStream stream = connection.GetStream();
byte[] request = Encoding.UTF8.GetBytes("fake-scrcpy:" + string.Join('\n', args));
stream.Write(Encoding.ASCII.GetBytes(request.Length.ToString("x4", CultureInfo.InvariantCulture)));
stream.Write(request);

bool isStubborn = false;
using PosixSignalRegistration signal = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
{
    context.Cancel = true;
    if (!isStubborn)
    {
        Environment.Exit(0); // like scrcpy
    }
});

using var reader = new StreamReader(stream);
while (reader.ReadLine() is { } line)
{
    string[] parts = line.Split(' ', 2);
    switch (parts[0])
    {
        case "out":
            Console.Out.WriteLine(parts[1]);
            break;
        case "err":
            Console.Error.WriteLine(parts[1]);
            break;
        case "exit":
            return int.Parse(parts[1], CultureInfo.InvariantCulture);
        case "stubborn":
            isStubborn = true;
            Console.Out.WriteLine("INFO: stubborn");
            break;
        default:
            return 99;
    }
}

return 98; // The test is over.
