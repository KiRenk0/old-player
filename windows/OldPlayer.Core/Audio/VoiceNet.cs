using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace OldPlayer.Core.Audio;

/// <summary>
/// The network that tells the voice from the rest: Spleeter's two 2-stem U-Nets (Deezer, MIT) out of shared/sing/voice.bin.
/// Takes the magnitudes of 64 stereo frames, 1024 bins each, and gives the share of the voice in every bin, 0 to 1.
/// Written out by hand instead of adding a runtime of tens of megabytes. Ports: voicenet.cpp for Android, VoiceNet.swift for iOS.
/// All must agree with shared/testdata/voice.json, which ONNX Runtime computed; native/make-voice-model.py makes both files.
/// </summary>
public sealed unsafe class VoiceNet
{
    public const int Frames = 64, Bins = 1024, Size = 2 * Frames * Bins;

    /// <summary>Opens voice.bin. The app may point this elsewhere.</summary>
    public static Func<Stream> Open { get; set; } = () => File.OpenRead(Path.Combine(AppContext.BaseDirectory, "shared", "sing", "voice.bin"));

    private const int Rows = 6, Columns = 16, Depth = 256, K = 5;
    private static readonly int[] Down = [2, 16, 32, 64, 128, 256, 512];
    private static readonly int[] UpIn = [512, 512, 256, 128, 64, 32], UpOut = [256, 128, 64, 32, 16, 1];

    /// <summary>Weights as one matrix, stored in strips of six rows. Down: out x (in*25). Up: (out*25) x in, padded for every six outputs.</summary>
    private sealed record Layer(int In, int Out, float[] Strips, float[] Bias, float[]? Factor, float[]? Offset);
    private sealed record Net(Layer[] Down, Layer[] Up, float[] Last, float[] LastBias);

    private readonly Net[] _nets;
    private readonly float[][] _down = new float[6][], _up = new float[6][];
    private readonly float[] _next = new float[16 * Frames * Bins / 4], _columns = new float[32 * Frames * Bins / 4], _first = new float[Size];
    private readonly ParallelOptions _threads = new() { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) };

    public VoiceNet() : this(ReadAll()) { }

    private static byte[] ReadAll()
    {
        using var file = Open();
        using var copy = new MemoryStream();
        file.CopyTo(copy);
        return copy.ToArray();
    }

    public VoiceNet(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4 || !data[..4].SequenceEqual("OPV1"u8)) throw new InvalidDataException("voice.bin");
        var at = 4;
        _nets = [ReadNet(data, ref at), ReadNet(data, ref at)];
        if (at != data.Length) throw new InvalidDataException("voice.bin");
        for (var i = 0; i < 6; i++)
        {
            var size = (Frames >> (i + 1)) * (Bins >> (i + 1));
            _down[i] = new float[Down[i + 1] * size];
            // What goes up is joined with what came down at the same size, so room for both: down first.
            _up[i] = new float[(i < 5 ? UpIn[i + 1] : 1) * (Frames >> (5 - i)) * (Bins >> (5 - i))];
        }
    }

    private static float[] Floats(ReadOnlySpan<byte> data, ref int at, int count)
    {
        var a = new float[count];
        for (var i = 0; i < count; i++) a[i] = BinaryPrimitives.ReadSingleLittleEndian(data[(at + i * 4)..]);
        at += count * 4;
        return a;
    }

    private static Net ReadNet(ReadOnlySpan<byte> data, ref int at)
    {
        var down = new Layer[6];
        for (var i = 0; i < 6; i++) down[i] = ReadLayer(data, ref at, Down[i], Down[i + 1], false, i < 5);
        var up = new Layer[6];
        for (var i = 0; i < 6; i++) up[i] = ReadLayer(data, ref at, UpIn[i], UpOut[i], true, true);
        return new Net(down, up, Floats(data, ref at, 2 * 16), Floats(data, ref at, 2));
    }

    private static Layer ReadLayer(ReadOnlySpan<byte> data, ref int at, int inputs, int outputs, bool up, bool norm)
    {
        var scale = Floats(data, ref at, outputs);
        var q = MemoryMarshal.Cast<byte, sbyte>(data.Slice(at, inputs * outputs * K * K));
        at += q.Length;
        var bias = Floats(data, ref at, outputs);
        var factor = norm ? Floats(data, ref at, outputs) : null;
        var offset = norm ? Floats(data, ref at, outputs) : null;
        int depth, rows;
        float[] strips;
        if (!up)
        {
            (depth, rows) = (inputs * K * K, outputs);
            strips = new float[(rows + Rows - 1) / Rows * Rows * depth];
            for (var o = 0; o < outputs; o++)
                for (var k = 0; k < depth; k++) strips[o / Rows * Rows * depth + k * Rows + o % Rows] = q[o * depth + k] * scale[o];
        }
        else
        {
            // PyTorch order here is in, out, y, x.
            (depth, rows) = (inputs, outputs * K * K);
            strips = new float[(rows + Rows - 1) / Rows * Rows * depth];
            for (var i = 0; i < inputs; i++)
                for (var r = 0; r < rows; r++) strips[r / Rows * Rows * depth + i * Rows + r % Rows] = q[i * rows + r] * scale[r / (K * K)];
        }
        return new Layer(inputs, outputs, strips, bias, factor, offset);
    }

    /// <summary>Both hold [channel][frame][bin]. Not thread safe.</summary>
    public void Run(ReadOnlySpan<float> magnitudes, Span<float> mask)
    {
        if (magnitudes.Length != Size || mask.Length != Size) throw new ArgumentException("size");
        fixed (float* x = magnitudes, y = mask, first = _first)
        {
            RunNet(_nets[0], x, first);
            RunNet(_nets[1], x, y);
            for (var i = 0; i < Size; i++)
            {
                float v = first[i] * first[i], a = y[i] * y[i];
                y[i] = v / (v + a + 1e-10f);
            }
        }
    }

    private void RunNet(Net net, float* input, float* output)
    {
        fixed (float* scratch = _next)
        {
            var x = input;
            for (var i = 0; i < 6; i++)
            {
                int h = Frames >> i, w = Bins >> i, size = h * w / 4;
                var layer = net.Down[i];
                fixed (float* y = _down[i])
                {
                    GoDown(layer, x, y, h, w);
                    if (i == 5) break;
                    // The joins further up take the plain result; only the way down goes through this.
                    for (var o = 0; o < layer.Out; o++)
                    {
                        float f = layer.Factor![o], add = layer.Offset![o];
                        float* from = y + o * size, to = scratch + o * size;
                        for (var n = 0; n < size; n++) { var v = from[n] * f + add; to[n] = v < 0 ? v * .2f : v; }
                    }
                }
                x = scratch;
            }
            for (var i = 0; i < 6; i++)
            {
                int h = Frames >> (6 - i), w = Bins >> (6 - i);
                fixed (float* from = i == 0 ? _down[5] : _up[i - 1], to = _up[i])
                {
                    var skip = i < 5 ? _down[4 - i].Length : 0;
                    if (i < 5) _down[4 - i].CopyTo(_up[i], 0);
                    GoUp(net.Up[i], from, to + skip, h, w);
                }
            }
        }
        fixed (float* x = _up[5], w = net.Last)
            for (var o = 0; o < 2; o++)
                for (var t = 0; t < Frames; t++)
                {
                    var y = output + (o * Frames + t) * Bins;
                    new Span<float>(y, Bins).Fill(net.LastBias[o]);
                    for (var ky = 0; ky < 4; ky++)
                    {
                        var ty = t + 2 * ky - 3;
                        if (ty is < 0 or >= Frames) continue;
                        for (var kx = 0; kx < 4; kx++)
                        {
                            var shift = 2 * kx - 3;
                            var weight = w[(o * 4 + ky) * 4 + kx];
                            var from = x + ty * Bins + shift;
                            for (int f = Math.Max(0, -shift), end = Math.Min(Bins, Bins - shift); f < end; f++) y[f] += from[f] * weight;
                        }
                    }
                    for (var f = 0; f < Bins; f++) y[f] = 1 / (1 + MathF.Exp(-y[f]));
                }
    }

    /// <summary>5x5 convolution, every second place, "same" padding: half the size in both directions.</summary>
    private void GoDown(Layer layer, float* x, float* y, int h, int w)
    {
        int ho = h / 2, wo = w / 2, depth = layer.In * K * K, strips = (layer.Out + Rows - 1) / Rows;
        Parallel.For(0, ho * wo / Columns, _threads, () => new float[(depth + strips * Rows) * Columns], (block, _, room) =>
        {
            int row = block / (wo / Columns), left = block % (wo / Columns) * Columns;
            fixed (float* b = room, a = layer.Strips)
            {
                var to = b;
                for (var c = 0; c < layer.In; c++)
                    for (var ky = 0; ky < K; ky++)
                    {
                        var yi = 2 * row + ky - 1;
                        if (yi < 0 || yi >= h) { new Span<float>(to, K * Columns).Clear(); to += K * Columns; continue; }
                        var line = x + (c * h + yi) * w;
                        for (var kx = 0; kx < K; kx++, to += Columns)
                        {
                            var xi = 2 * left + kx - 1;
                            for (var j = 0; j < Columns; j++, xi += 2) to[j] = (uint)xi < (uint)w ? line[xi] : 0;
                        }
                    }
                Multiply(a, b, to, strips, depth);
                for (var o = 0; o < layer.Out; o++)
                {
                    var into = y + (o * ho + row) * wo + left;
                    var bias = layer.Bias[o];
                    for (var j = 0; j < Columns; j++) into[j] = to[o * Columns + j] + bias;
                }
            }
            return room;
        }, _ => { });
    }

    /// <summary>The reverse: twice the size, then the positive part, scaled and shifted.</summary>
    private void GoUp(Layer layer, float* x, float* y, int h, int w)
    {
        int size = h * w, blocks = size / Columns, wo = 2 * w, ho = 2 * h, rowsEach = Rows * K * K;
        fixed (float* packed = _columns)
        {
            var b = packed;
            for (var block = 0; block < blocks; block++)
                for (var c = 0; c < layer.In; c++)
                    new Span<float>(x + c * size + block * Columns, Columns).CopyTo(new Span<float>(b + (block * layer.In + c) * Columns, Columns));
            Parallel.For(0, (layer.Out + Rows - 1) / Rows, _threads, () => new float[rowsEach * Columns], (group, _, room) =>
            {
                int firstOut = group * Rows, outs = Math.Min(Rows, layer.Out - firstOut), strips = (outs * K * K + Rows - 1) / Rows;
                new Span<float>(y + firstOut * ho * wo, outs * ho * wo).Clear();
                fixed (float* a = layer.Strips, c = room)
                {
                    for (var block = 0; block < blocks; block++)
                    {
                        Multiply(a + firstOut * K * K * layer.In, b + block * layer.In * Columns, c, strips, layer.In);
                        int row = block / (w / Columns), left = block % (w / Columns) * Columns;
                        for (var o = 0; o < outs; o++)
                            for (var ky = 0; ky < K; ky++)
                            {
                                var yo = 2 * row + ky - 1;
                                if (yo < 0 || yo >= ho) continue;
                                var line = y + ((firstOut + o) * ho + yo) * wo;
                                for (var kx = 0; kx < K; kx++)
                                {
                                    var from = c + ((o * K + ky) * K + kx) * Columns;
                                    var xo = 2 * left + kx - 1;
                                    for (var j = 0; j < Columns; j++, xo += 2) if ((uint)xo < (uint)wo) line[xo] += from[j];
                                }
                            }
                    }
                }
                for (var o = firstOut; o < firstOut + outs; o++)
                {
                    float bias = layer.Bias[o], f = layer.Factor![o], add = layer.Offset![o];
                    var into = y + o * ho * wo;
                    for (var n = 0; n < ho * wo; n++) into[n] = Math.Max(0, into[n] + bias) * f + add;
                }
                return room;
            }, _ => { });
        }
    }

    /// <summary>c = a * b, where a comes in strips of 6 rows and b and c are 16 columns wide.</summary>
    private static void Multiply(float* a, float* b, float* c, int strips, int depth)
    {
        new Span<float>(c, strips * Rows * Columns).Clear();
        for (var from = 0; from < depth; from += Depth) // so that what is multiplied stays in the fastest cache
            for (var s = 0; s < strips; s++)
                Strip(a + (s * depth + from) * Rows, b + from * Columns, c + s * Rows * Columns, Math.Min(Depth, depth - from));
    }

    private static void Strip(float* a, float* b, float* c, int depth)
    {
        Vector256<float> a0 = Vector256.Load(c), a1 = Vector256.Load(c + 8), b0 = Vector256.Load(c + 16), b1 = Vector256.Load(c + 24),
            c0 = Vector256.Load(c + 32), c1 = Vector256.Load(c + 40), d0 = Vector256.Load(c + 48), d1 = Vector256.Load(c + 56),
            e0 = Vector256.Load(c + 64), e1 = Vector256.Load(c + 72), f0 = Vector256.Load(c + 80), f1 = Vector256.Load(c + 88);
        for (; depth > 0; depth--, a += Rows, b += Columns)
        {
            Vector256<float> x = Vector256.Load(b), y = Vector256.Load(b + 8), w = Vector256.Create(a[0]);
            a0 = Vector256.MultiplyAddEstimate(w, x, a0); a1 = Vector256.MultiplyAddEstimate(w, y, a1); w = Vector256.Create(a[1]);
            b0 = Vector256.MultiplyAddEstimate(w, x, b0); b1 = Vector256.MultiplyAddEstimate(w, y, b1); w = Vector256.Create(a[2]);
            c0 = Vector256.MultiplyAddEstimate(w, x, c0); c1 = Vector256.MultiplyAddEstimate(w, y, c1); w = Vector256.Create(a[3]);
            d0 = Vector256.MultiplyAddEstimate(w, x, d0); d1 = Vector256.MultiplyAddEstimate(w, y, d1); w = Vector256.Create(a[4]);
            e0 = Vector256.MultiplyAddEstimate(w, x, e0); e1 = Vector256.MultiplyAddEstimate(w, y, e1); w = Vector256.Create(a[5]);
            f0 = Vector256.MultiplyAddEstimate(w, x, f0); f1 = Vector256.MultiplyAddEstimate(w, y, f1);
        }
        a0.Store(c); a1.Store(c + 8); b0.Store(c + 16); b1.Store(c + 24); c0.Store(c + 32); c1.Store(c + 40);
        d0.Store(c + 48); d1.Store(c + 56); e0.Store(c + 64); e1.Store(c + 72); f0.Store(c + 80); f1.Store(c + 88);
    }
}
