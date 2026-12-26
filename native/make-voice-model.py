"""Makes shared/sing/voice.bin (what Sing separates voices with) and shared/testdata/voice.json (what all three players must compute).

    make-voice-model.py FOLDER        needs numpy, onnx and onnxruntime; downloads two files of 39 MB into FOLDER

The network is Deezer's Spleeter, 2 stems, MIT: two U-Nets, one for the voice and one for the rest. voice.bin, little endian:
"OPV1", then for each net 6 convolutions, 6 transposed convolutions and the last convolution. A layer is one float scale for
each output channel, the weights as int8 in PyTorch order, the biases, and, where a batch normalisation follows, its factors
and offsets. The last layer keeps float weights."""
import hashlib, json, os, sys, urllib.request
import numpy as np, onnx, onnxruntime as ort
from onnx import helper as h, numpy_helper as nh, TensorProto as TP

FROM = 'https://huggingface.co/csukuangfj/sherpa-onnx-spleeter-2stems/resolve/main/'
FILES = {'vocals.onnx': 'bdc16ab6bf6117ddd4842c19e80e40e2be188fc555295064d424616b0224ac97',
         'accompaniment.onnx': '671ace17acd3720674a2bc14de32ac6292453dec20d9eb0ba4255d4ad8e3d8c0'}
root = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'shared')

blob, nodes, inits = [b'OPV1'], [], []
def const(name, a): inits.append(nh.from_array(np.asarray(a, np.float32), name)); return name
def op(kind, inputs, out, **a): nodes.append(h.make_node(kind, inputs, [out], **a)); return out
def keep(a): blob.append(np.ascontiguousarray(a, '<f4').tobytes())

def net(path, p):
    g = onnx.load(path).graph
    w = {i.name: nh.to_array(i) for i in g.initializer}
    w.update({n.output[0]: w[n.input[0]] for n in g.node if n.op_type == 'Identity' and n.input[0] in w})
    def weights(k, axis):
        a = w[k + '.weight']; other = tuple(i for i in range(4) if i != axis); shape = [-1 if i == axis else 1 for i in range(4)]
        s = (np.maximum(np.abs(a).max(axis=other), 1e-12) / 127).astype(np.float32)
        q = np.clip(np.round(a / s.reshape(shape)), -127, 127).astype(np.int8)
        keep(s); blob.append(q.tobytes()); keep(w[k + '.bias'])
        return [const(f'{p}{k}.w', q * s.reshape(shape)), const(f'{p}{k}.b', w[k + '.bias'])]
    def norm(x, k, out):
        f = w[k + '.weight'] / np.sqrt(w[k + '.running_var'] + 1e-3); o = w[k + '.bias'] - w[k + '.running_mean'] * f
        keep(f); keep(o)
        return op('Add', [op('Mul', [x, const(f'{p}{k}.f', f.reshape(-1, 1, 1))], out + 'm'), const(f'{p}{k}.o', o.reshape(-1, 1, 1))], out)
    x, skips = 'mag', []
    for i in range(6):
        n = str(i or '')
        c = op('Conv', [x] + weights('conv' + n, 0), f'{p}c{i}', strides=[2, 2], pads=[1, 1, 2, 2]); skips.append(c)
        if i < 5: x = op('LeakyRelu', [norm(c, 'bn' + n, f'{p}n{i}')], f'{p}l{i}', alpha=.2)
    x = skips[5]
    for i in range(1, 7):
        x = op('Relu', [op('ConvTranspose', [x] + weights(f'up{i}', 1), f'{p}t{i}', strides=[2, 2], pads=[1, 1, 2, 2])], f'{p}r{i}')
        x = norm(x, f'bn{i + 4}', f'{p}u{i}')
        if i < 6: x = op('Concat', [skips[5 - i], x], f'{p}j{i}', axis=1)
    keep(w['up7.weight']); keep(w['up7.bias'])
    x = op('Conv', [x, const(p + 'last.w', w['up7.weight']), const(p + 'last.b', w['up7.bias'])], p + 'last', dilations=[2, 2], pads=[3, 3, 3, 3])
    s = op('Sigmoid', [x], p + 's'); return op('Mul', [s, s], p + 'p')

def fetch(folder, name):
    path = os.path.join(folder, name)
    if not os.path.exists(path): urllib.request.urlretrieve(FROM + name, path)
    if hashlib.sha256(open(path, 'rb').read()).hexdigest() != FILES[name]: sys.exit(f'{path}: not the file this was made with')
    return path

folder = sys.argv[1]
v, a = net(fetch(folder, 'vocals.onnx'), 'v'), net(fetch(folder, 'accompaniment.onnx'), 'a')
op('Div', [v, op('Add', [op('Add', [v, a], 'sum'), const('tiny', 1e-10)], 'den')], 'mask')
shape = [1, 2, 'frames', 1024]
model = h.make_model(h.make_graph(nodes, 'voice', [h.make_tensor_value_info('mag', TP.FLOAT, shape)], [h.make_tensor_value_info('mask', TP.FLOAT, shape)], inits),
                     opset_imports=[h.make_opsetid('', 13)], ir_version=8)
onnx.checker.check_model(model); onnx.save(model, os.path.join(folder, 'voice-check.onnx'))
os.makedirs(os.path.join(root, 'sing'), exist_ok=True)
data = b''.join(blob); open(os.path.join(root, 'sing', 'voice.bin'), 'wb').write(data)

# The same made-up spectrum is written out by the tests of every player.
c, t, f = np.meshgrid(np.arange(2), np.arange(64), np.arange(1024), indexing='ij')
mag = (40 * np.abs(np.sin(.013 * (f + 1) * (1 + .3 * c) + .21 * t)) * np.exp(-f / 220)).astype(np.float32)
mask = ort.InferenceSession(model.SerializeToString(), providers=['CPUExecutionProvider']).run(None, {'mag': mag[None]})[0][0]
at = [[int(i % 2), int(i * 23 % 64), int(i * i * 7 % 1024)] for i in range(120)]
json.dump({'about': 'mag[c][t][f] = 40*|sin(0.013*(f+1)*(1+0.3c)+0.21t)|*exp(-f/220), 64 frames; mask computed by ONNX Runtime at [c, t, f]',
           'mean': round(float(mask.mean()), 6), 'at': at, 'mask': [round(float(mask[tuple(i)]), 6) for i in at]},
          open(os.path.join(root, 'testdata', 'voice.json'), 'w', newline='\n'))
print(len(data), 'bytes', hashlib.sha256(data).hexdigest(), 'mask', mask.min(), mask.mean(), mask.max())
