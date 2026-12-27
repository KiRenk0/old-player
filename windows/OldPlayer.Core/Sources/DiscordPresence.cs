using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace OldPlayer.Core.Sources;

/// <summary>Discord Rich Presence client over local named pipe (Windows-only, strictly off by default).</summary>
public sealed class DiscordPresence : IDisposable
{
    private NamedPipeClientStream? _pipe;

    public static byte[] EncodeFrame(int opcode, string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var buf = new byte[8 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(0, 4), opcode);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(4, 4), body.Length);
        body.CopyTo(buf, 8);
        return buf;
    }

    public static (int Opcode, string Json) DecodeFrame(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 8) throw new InvalidDataException("Short Discord IPC frame");
        var op = BinaryPrimitives.ReadInt32LittleEndian(frame[..4]);
        var len = BinaryPrimitives.ReadInt32LittleEndian(frame.Slice(4, 4));
        if (frame.Length < 8 + len) throw new InvalidDataException("Truncated Discord IPC frame");
        return (op, Encoding.UTF8.GetString(frame.Slice(8, len)));
    }

    public bool Connect(string clientId = "1200000000000000000")
    {
        Disconnect();
        for (var i = 0; i < 10; i++)
        {
            try
            {
                var p = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut);
                p.Connect(150);
                var handshake = EncodeFrame(0, JsonSerializer.Serialize(new { v = 1, client_id = clientId }));
                p.Write(handshake);
                _pipe = p;
                return true;
            }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException) { }
        }
        return false;
    }

    public void Update(string title, string artist, bool playing)
    {
        if (_pipe is not { IsConnected: true }) return;
        try
        {
            var activity = playing ? new { details = title, state = artist, type = 2 } : (object?)null;
            var payload = JsonSerializer.Serialize(new
            {
                cmd = "SET_ACTIVITY",
                args = new { pid = Environment.ProcessId, activity },
                nonce = Guid.NewGuid().ToString("N"),
            });
            _pipe.Write(EncodeFrame(1, payload));
        }
        catch (IOException) { Disconnect(); }
    }

    public void Disconnect()
    {
        try { _pipe?.Dispose(); } catch (IOException) { }
        _pipe = null;
    }

    public void Dispose() => Disconnect();
}
