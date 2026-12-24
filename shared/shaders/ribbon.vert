// Pass 2: the living curves. Each segment is a quad built here from the audio texture, so no vertex data is uploaded.
// Draw uPoints*6 vertices, one instance per copy.
out vec2 vAcross;   // x: -1..1 across the line, y: position along it
flat out float vCopy;
uniform vec4 uLineA;   // shape, copies, amplitude, radius
uniform vec4 uLineB;   // half width (screen heights), spin per second, detail, phase
uniform vec4 uAnchor;  // where chords, bolts and orbs are, in screen heights from the centre
uniform float uPoints;

vec2 orbit(float copy) {
    float t = uTime * 0.55 + uLineB.w;
    float side = mod(copy, 2.0) < 0.5 ? 1.0 : -1.0;
    vec2 wide = vec2(0.42 * uRes.x / uRes.y, 0.40);
    return side * wide * vec2(sin(t * 1.3 + 0.6 * sin(t * 0.7)), sin(t * 0.9 + 1.7));
}

vec2 curve(float t, float copy) {
    int shape = int(uLineA.x + 0.5);
    float amp = uLineA.z, radius = uLineA.w;
    float phase = uLineB.w + uTime * uLineB.y;
    // Blend the loop's two ends so closed shapes have no visible join.
    vec2 s = mix(soft(t), soft(t - 0.9), smoothstep(0.9, 1.0, t));
    float mono = (s.x + s.y) * 0.5;
    float a = t * TAU;
    vec2 p;

    if (shape == 0) {            // oscilloscope, left to right
        vec4 w = wave(t);
        float env = smoothstep(0.0, 0.03, t) * smoothstep(1.0, 0.97, t);
        float side = uLineA.y < 1.5 ? 0.0 : (copy < 0.5 ? 1.0 : -1.0);
        float v = uLineA.y < 1.5 ? (w.x + w.y) * 0.5 : (copy < 0.5 ? w.x : w.y);
        return vec2((t - 0.5) * uRes.x / uRes.y, v * amp * env + radius * side);
    } else if (shape == 1) {     // circle
        p = (radius + mono * amp) * vec2(cos(a), sin(a));
    } else if (shape == 2) {     // left against right, folded round a figure of eight
        p = s * amp + radius * vec2(cos(a), sin(a * 2.0) * 0.7);
    } else if (shape == 3) {     // spoke
        p = vec2(radius * t, mono * amp * sin(t * 3.14159));
    } else if (shape == 4) {     // spiral
        float turns = a * max(uLineB.z, 1.0);
        p = (radius * t + mono * amp * t) * vec2(cos(turns), sin(turns));
    } else if (shape == 5) {     // flower
        p = (radius * (0.65 + 0.35 * cos(a * uLineB.z + uTime * 0.6)) + mono * amp) * vec2(cos(a), sin(a));
    } else if (shape == 6) {     // slack ribbon with travelling waves
        float x = (t - 0.5) * 2.4;
        float y = radius * sin(x * 2.1 + uTime * 0.7 + copy) + 0.5 * radius * sin(x * 4.3 - uTime * 1.1 + copy * 2.0);
        return rot(0.35 * sin(uTime * 0.13 + copy)) * vec2(x, y + mono * amp);
    } else if (shape == 7) {     // chord: a long line through the anchor, sweeping round
        return uAnchor.xy + rot(phase + copy * TAU * 0.5 / max(uLineA.y, 1.0)) * vec2((t - 0.5) * 3.2, mono * amp);
    } else if (shape == 8) {     // vines growing out of a ring, longer where the spectrum is louder
        float id = copy / uLineA.y;
        float reach = radius + amp * (0.35 + 1.1 * wave(abs(id * 2.0 - 1.0) * 0.5).z) * (0.7 + 0.6 * hash(vec2(copy, 3.0)));
        float bend = t * t * (0.55 * sin(uTime * 1.1 + copy * 2.4) + 0.30 * sin(t * 9.0 + copy * 5.1 - uTime * 2.0));
        float dir = id * TAU + phase + bend * uLineB.z;
        return uAnchor.xy + mix(radius, reach, t) * vec2(1.25 * cos(dir), sin(dir));
    } else if (shape == 9) {     // lightning between two corners
        vec2 from = orbit(0.0), to = orbit(1.0);
        vec2 d = to - from, n = normalize(vec2(-d.y, d.x) + 1e-5);
        float tick = floor(uTime * 20.0) + copy * 7.0;
        float j = 0.0, k = 6.0, g = 1.0;
        for (int i = 0; i < 4; i++) {
            float c = t * k, f = fract(c);
            j += g * (mix(hash(vec2(floor(c), tick)), hash(vec2(floor(c) + 1.0, tick)), f) - 0.5);
            k *= 2.3; g *= 0.55;
        }
        return from + d * t + n * j * amp * sin(t * 3.14159) * (0.4 + uBand.w * 1.4);
    } else {                     // orb
        float size = radius * (1.0 + 0.5 * uBand.x);
        return orbit(copy) + size * vec2(cos(a), sin(a));
    }
    return uAnchor.xy + rot(phase + copy * TAU / max(uLineA.y, 1.0)) * p;
}

void main() {
    int corner = gl_VertexID % 6;
    float seg = float(gl_VertexID / 6);
    float along = (corner == 0 || corner == 1 || corner == 3) ? 0.0 : 1.0;
    float side = (corner == 0 || corner == 2 || corner == 5) ? -1.0 : 1.0;
    float copy = float(gl_InstanceID);

    float dt = 1.0 / uPoints;
    float t = (seg + along) * dt;
    vec2 here = curve(t, copy);
    vec2 tangent = curve(min(t + dt, 1.0), copy) - curve(max(t - dt, 0.0), copy);
    float len = length(tangent);
    vec2 normal = len > 1e-6 ? vec2(-tangent.y, tangent.x) / len : vec2(0.0, 1.0);

    float taper = uLineA.x > 7.5 && uLineA.x < 8.5 ? 1.0 - 0.75 * t : 1.0;
    // Never thinner than about a pixel and a half, or lines break up on small views.
    float half_ = max(uLineB.x * taper, 1.5 / uRes.y);
    vec2 p = here + normal * side * half_;
    vAcross = vec2(side, t);
    vCopy = copy;
    gl_Position = vec4(p * 2.0 * vec2(uRes.y / uRes.x, 1.0), 0.0, 1.0);
}
