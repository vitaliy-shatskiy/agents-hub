using AgentsHub.Cli.Queue;
using AgentsHub.Contracts;

// QueueAppendProbe <queueDir> <barrierFile> <lines> <writer>: waits until the barrier file exists, then appends <lines> queued notes of
// about 300 bytes through LocalQueue.Append; the multi-process append test runs several at once.
if (args.Length != 4 || !int.TryParse(args[2], out var lines))
{
    await Console.Error.WriteLineAsync("usage: QueueAppendProbe <queueDir> <barrierFile> <lines> <writer>");
    return 2;
}

var (dir, barrier, writer) = (args[0], args[1], args[3]);
var queue = new LocalQueue(dir);
var envelope = new Envelope { Session = $"probe-{writer}", Agent = "probe", Cwd = @"C:\work\sandbox" };
while (!File.Exists(barrier))
    await Task.Delay(1);
for (var i = 0; i < lines; i++)
{
    var request = new NoteRequest { Ref = "DM-1", Text = $"writer {writer} line {i} " + new string('x', 120) };
    var key = Guid.CreateVersion7().ToString();
    if (!queue.Append(new QueuedWrite(key, DateTimeOffset.UtcNow, "Note", envelope, request, null)))
    {
        await Console.Error.WriteLineAsync("line too large");
        return 1;
    }
}

return 0;