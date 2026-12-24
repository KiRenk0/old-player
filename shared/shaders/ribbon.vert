// Pass 2: the living curve. Each segment is a quad built here from the audio texture, so no vertex data is uploaded.
// Draw POINTS*6 vertices, one instance per symmetric copy.
out vec2 vAcross;   // x: -1..1 across the line, y: position along it
flat out float vCopy;
uniform vec4 uLineA;   // shape, copies, amplitude, radius
uniform vec4 uLineB;   // half width (screen heights), spin per second, petals, phase
uniform float uPoints;

vec2 curve(float t, float copy) {
    int shape = int(uLineA.x + 0.5);
    float amp = uLineA.z, radius = uLineA.w;
    float phase = uLineB.w + uTime * uLineB.y;
    // Blend the loop's two ends so closed shapes have no visible join.
    vec4 w = mix(wave(t), wave(t - 0.9), smoothstep(0.9, 1.0, t));
    float mono = (w.x + w.y) * 0.5;
    float a = t * TAU;
    vec2 p;

    if (shape == 0) {            // oscilloscope, left to right, tapered at the edges
        float env = smoothstep(0.0, 0.04, t) * smoothstep(1.0, 0.96, t);
        float v = copy < 0.5 ? w.x : w.y;
        p = vec2((t - 0.5) * uRes.x / uRes.y, v * amp * env + radius * (copy < 0.5 ? 1.0 : -1.0));
        return p;
    } else if (shape == 1) {     // circle
        p = (radius + mono * amp) * vec2(cos(a), sin(a));
    } else if (shape == 2) {     // left against right
        float d = 0.10;
        vec4 q = wave(fract(t + d));
        p = vec2(w.x + 0.35 * q.y, w.y - 0.35 * q.x) * amp + radius * vec2(cos(a), sin(a * 2.0)) * 0.5;
    } else if (shape == 3) {     // spike thrown out from the centre
        float s = wave(t * 0.5).z;
        p = vec2(radius * t + s * amp * t, mono * amp * 0.6 * sin(t * 3.14159));
    } else if (shape == 4) {     // spiral
        float turns = a * max(uLineB.z, 1.0);
        p = (radius * t + mono * amp * t) * vec2(cos(turns), sin(turns));
    } else if (shape == 5) {     // flower
        float r = radius * (0.65 + 0.35 * cos(a * uLineB.z + uTime * 0.6)) + mono * amp;
        p = r * vec2(cos(a), sin(a));
    } else {                     // slack ribbon with travelling waves
        float x = (t - 0.5) * 2.2;
        float y = radius * sin(x * 2.1 + uTime * 0.7 + copy) + 0.5 * radius * sin(x * 4.3 - uTime * 1.1 + copy * 2.0);
        p = vec2(x, y + mono * amp);
        return rot(0.35 * sin(uTime * 0.13 + copy)) * p;
    }
    return rot(phase + copy * TAU / max(uLineA.y, 1.0)) * p;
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

    vec2 p = here + normal * side * uLineB.x * (1.0 + uBeat * 0.8);
    vAcross = vec2(side, t);
    vCopy = copy;
    gl_Position = vec4(p * 2.0 * vec2(uRes.y / uRes.x, 1.0), 0.0, 1.0);
}
