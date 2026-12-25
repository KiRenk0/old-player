#include <metal_stdlib>
using namespace metal;

constant float TAU = 6.28318530718;

struct CommonUniforms {
    float2 uRes;
    float uTime;
    float uStep;
    float4 uBand;   // bass, mid, treble, level
    float4 uBeat;   // x = beat
    float4 uPal0;
    float4 uPal1;
    float4 uPal2;
    float4 uPal3;
};

struct BarsUniforms {
    float4 uBars;   // count, gap, segments, reflection height
};

struct MistUniforms {
    float4 uBars;   // count, gap, rise per frame, turbulence
    float4 uFade;   // decay, unused, sideways blur px, black floor
};

struct WarpUniforms {
    float4 uWarpA;  // zoom, rotate, twist, kaleidoscope sectors
    float4 uWarpB;  // flow amount, flow scale, ripple amount, ripple freq
    float4 uWarpC;  // mirror, zigzag amount, zigzag teeth, tiles
    float4 uFade;   // decay, hue drift, blur, black floor
    float4 uBack;   // background rgb, sink rate
    float4 uPlace;  // centre offset, slide
};

struct RibbonUniforms {
    float4 uLineA;  // shape, copies, amplitude, radius
    float4 uLineB;  // half width, spin/s, detail, phase
    float4 uAnchor; // xy anchor
    float4 uInk;    // palette pos, spread, brightness, glow
    float4 uPoints; // x = point count
};

struct PresentUniforms {
    float4 uLook;   // exposure, bloom, vignette, palette remap
};

struct QuadOut {
    float4 position [[position]];
    float2 vUv;
};

struct RibbonOut {
    float4 position [[position]];
    float2 vAcross;
    float vCopy [[flat]];
};

// Metal clip space y=+1 is top, texture origin (0,0) is top-left.
// We keep vUv matching OpenGL conventions (0,0 = bottom-left, 1,1 = top-right),
// and flip y ONLY when sampling previous render targets (uPrev).
inline float4 samplePrev(texture2d<float> tex, sampler s, float2 uv) {
    return tex.sample(s, float2(uv.x, 1.0 - uv.y));
}

inline float4 waveSample(texture2d<float> audio, sampler s, float t) {
    return audio.sample(s, float2(clamp(t, 0.0005, 0.9995), 0.25));
}

inline float2 barSample(texture2d<float> audio, sampler s, float t) {
    return audio.sample(s, float2(clamp(t, 0.0005, 0.9995), 0.75)).rg;
}

inline float2 softSample(texture2d<float> audio, sampler s, float t) {
    return audio.sample(s, float2(clamp(t, 0.0005, 0.9995), 0.75)).ba;
}

inline float3 paletteLookup(constant CommonUniforms& u, float t) {
    t = fract(t) * 4.0;
    float3 a = mix(u.uPal0.rgb, u.uPal1.rgb, smoothstep(0.0, 1.0, t));
    a = mix(a, u.uPal2.rgb, smoothstep(1.0, 2.0, t));
    a = mix(a, u.uPal3.rgb, smoothstep(2.0, 3.0, t));
    return mix(a, u.uPal0.rgb, smoothstep(3.0, 4.0, t));
}

inline float2x2 rotMat(float a) {
    float c = cos(a);
    float s = sin(a);
    return float2x2(float2(c, s), float2(-s, c));
}

inline float3 hueShift(float3 c, float a) {
    const float3 k = float3(0.57735);
    return c * cos(a) + cross(k, c) * sin(a) + k * dot(k, c) * (1.0 - cos(a));
}

inline float hash21(float2 p) {
    return fract(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
}

inline float triWave(float x) {
    return abs(fract(x) - 0.5) * 2.0;
}

// MARK: - Fullscreen Quad

vertex QuadOut quadVertex(uint vid [[vertex_id]]) {
    constexpr float2 pos[6] = {
        float2(-1.0, -1.0), float2( 1.0, -1.0), float2(-1.0,  1.0),
        float2(-1.0,  1.0), float2( 1.0, -1.0), float2( 1.0,  1.0)
    };
    QuadOut out;
    out.position = float4(pos[vid], 0.0, 1.0);
    out.vUv = pos[vid] * 0.5 + 0.5;
    return out;
}

// MARK: - Bars

fragment float4 barsFragment(
    QuadOut in [[stage_in]],
    constant CommonUniforms& u [[buffer(0)]],
    constant BarsUniforms& b [[buffer(1)]],
    texture2d<float> uAudio [[texture(0)]],
    sampler samp [[sampler(0)]]
) {
    float floorY = b.uBars.w;
    bool below = in.vUv.y < floorY;
    float y = below ? (floorY - in.vUv.y) / max(floorY, 0.001) * 0.6 : (in.vUv.y - floorY) / max(1.0 - floorY, 0.001);

    float x = in.vUv.x * b.uBars.x;
    float id = floor(x);
    float fx = fract(x);
    float inBar = step(b.uBars.y * 0.5, fx) * step(fx, 1.0 - b.uBars.y * 0.5);
    float2 v = barSample(uAudio, samp, (id + 0.5) / b.uBars.x);

    float cell = 1.0;
    float level = v.x;
    if (b.uBars.z > 0.5) {
        cell = step(0.22, fract(y * b.uBars.z));
        level = ceil(v.x * b.uBars.z) / b.uBars.z * step(0.004, v.x);
    }

    float3 c = mix(u.uPal0.rgb, u.uPal1.rgb, smoothstep(0.0, 0.55, y));
    c = mix(c, u.uPal2.rgb, smoothstep(0.5, 1.0, y));
    float shine = 0.75 + 0.45 * smoothstep(0.5, 0.0, abs(fx - 0.35));
    float3 col = c * shine * step(y, level) * cell * inBar;

    float thick = 2.5 / max(u.uRes.y * (1.0 - floorY), 1.0);
    col += u.uPal3.rgb * inBar * step(abs(y - v.y - thick), thick) * step(0.004, v.y);
    if (below) col *= 0.38 * (1.0 - y / 0.6);
    return float4(col, 1.0);
}

// MARK: - Mist

fragment float4 mistFragment(
    QuadOut in [[stage_in]],
    constant CommonUniforms& u [[buffer(0)]],
    constant MistUniforms& m [[buffer(1)]],
    texture2d<float> uAudio [[texture(0)]],
    texture2d<float> uPrev [[texture(1)]],
    sampler samp [[sampler(0)]]
) {
    float2 px = 1.0 / max(u.uRes, float2(1.0));
    float sway = sin(in.vUv.y * 9.0 + u.uTime * 1.3 + in.vUv.x * 5.0)
               + sin(in.vUv.y * 17.0 - u.uTime * 2.1 + in.vUv.x * 11.0) * 0.5;
    float2 uv = in.vUv - float2(sway * m.uBars.w * in.vUv.y, m.uBars.z) * u.uStep;
    float s = m.uFade.z * (0.4 + in.vUv.y);
    float3 c = samplePrev(uPrev, samp, uv).rgb * 0.40
             + samplePrev(uPrev, samp, uv + float2(px.x * s, 0.0)).rgb * 0.22
             + samplePrev(uPrev, samp, uv - float2(px.x * s, 0.0)).rgb * 0.22
             + samplePrev(uPrev, samp, uv - float2(0.0, px.y * s)).rgb * 0.16;
    c = max(c * pow(m.uFade.x, u.uStep) - m.uFade.w * u.uStep, 0.0) * step(0.0, uv.y);

    float x = in.vUv.x * m.uBars.x;
    float fx = fract(x);
    float body = smoothstep(m.uBars.y * 0.5, m.uBars.y * 0.5 + 0.15, fx)
               * smoothstep(1.0 - m.uBars.y * 0.5, 0.85 - m.uBars.y * 0.5, fx);
    float level = barSample(uAudio, samp, (floor(x) + 0.5) / m.uBars.x).x * 0.72;
    float inside = smoothstep(level, level * 0.6, in.vUv.y) * step(0.01, level);
    float3 ink = mix(u.uPal0.rgb, u.uPal1.rgb, smoothstep(0.0, 0.5, in.vUv.y / max(level, 0.01)));
    ink = mix(ink, u.uPal2.rgb, smoothstep(0.5, 1.0, in.vUv.y / max(level, 0.01)) * u.uBand.w);
    c = max(c, ink * inside * body * (0.55 + 0.45 * level));
    c += u.uPal3.rgb * u.uBeat.x * 0.05 * exp(-in.vUv.y * 14.0) * u.uStep;
    return float4(c, 1.0);
}

// MARK: - Warp Feedback

fragment float4 warpFragment(
    QuadOut in [[stage_in]],
    constant CommonUniforms& u [[buffer(0)]],
    constant WarpUniforms& w [[buffer(1)]],
    texture2d<float> uPrev [[texture(1)]],
    sampler samp [[sampler(0)]]
) {
    float2 aspect = float2(u.uRes.x / max(u.uRes.y, 1.0), 1.0);
    float2 p = (in.vUv - 0.5) * aspect;

    if (w.uWarpC.x > 0.5) p.x = abs(p.x);
    if (w.uWarpC.x > 1.5) p.y = abs(p.y);
    p -= w.uPlace.xy;
    float r = length(p);

    if (w.uWarpA.w > 0.5) {
        float sector = TAU / w.uWarpA.w;
        float a = atan2(p.y, p.x);
        float m = abs(fmod(a + TAU, sector) - sector * 0.5) + floor(a / sector) * sector + sector * 0.5;
        p = mix(p, r * float2(cos(m), sin(m)), 0.10 * min(u.uStep, 2.0));
    }

    float kick = 1.0 + u.uBeat.x;
    p = rotMat((w.uWarpA.y * kick + w.uWarpA.z * exp(-r * 2.2) * (0.6 + u.uBand.x)) * u.uStep) * p;
    p /= pow(max(0.01, w.uWarpA.x + (w.uWarpA.x - 1.0) * u.uBeat.x), u.uStep);
    p += w.uWarpB.x * u.uStep * float2(
        sin(p.y * w.uWarpB.y + u.uTime * 0.71) + 0.5 * sin(p.y * w.uWarpB.y * 2.3 - u.uTime * 1.13),
        cos(p.x * w.uWarpB.y - u.uTime * 0.83) + 0.5 * cos(p.x * w.uWarpB.y * 1.9 + u.uTime * 0.97)
    );
    p += normalize(p + 1e-5) * sin(r * w.uWarpB.w - u.uTime * 3.0) * w.uWarpB.z * (0.3 + u.uBand.x) * u.uStep;
    p.x /= 1.0 + w.uWarpC.y * (triWave(p.y * w.uWarpC.z) - 0.25) * u.uStep;
    p += w.uPlace.zw * u.uStep + w.uPlace.xy;

    float2 uv = p / aspect + 0.5;
    if (w.uWarpC.w > 0.5) {
        float2 cell = fract(in.vUv * w.uWarpC.w * float2(1.0, aspect.y / aspect.x));
        float3 tiled = mix(samplePrev(uPrev, samp, uv).rgb, samplePrev(uPrev, samp, cell).rgb, 1.0 - pow(0.93, u.uStep));
        tiled = mix(tiled, w.uBack.rgb, 1.0 - pow(max(0.0, 1.0 - w.uBack.a), u.uStep));
        return float4(tiled, 1.0);
    }

    float2 px = 1.0 / max(u.uRes, float2(1.0));
    float3 c = samplePrev(uPrev, samp, uv).rgb;
    if (w.uFade.z > 0.0) {
        float3 n = samplePrev(uPrev, samp, uv + float2(px.x, 0.0)).rgb
                 + samplePrev(uPrev, samp, uv - float2(px.x, 0.0)).rgb
                 + samplePrev(uPrev, samp, uv + float2(0.0, px.y)).rgb
                 + samplePrev(uPrev, samp, uv - float2(0.0, px.y)).rgb;
        c = mix(c, n * 0.25, min(w.uFade.z * u.uStep * 0.5, 0.8));
    }
    c = max(hueShift(c, w.uFade.y * u.uStep), 0.0) * pow(w.uFade.x, u.uStep);
    c = max(c - w.uFade.w * u.uStep, 0.0);
    c = mix(c, w.uBack.rgb, 1.0 - pow(max(0.0, 1.0 - w.uBack.a), u.uStep));
    float2 inside = step(float2(0.0), uv) * step(uv, float2(1.0));
    return float4(mix(w.uBack.rgb, c, inside.x * inside.y), 1.0);
}

// MARK: - Ribbons (all 11 shapes)

inline float2 ribbonOrbit(constant CommonUniforms& u, constant RibbonUniforms& r, float copy) {
    float t = u.uTime * 0.55 + r.uLineB.w;
    float side = fmod(copy, 2.0) < 0.5 ? 1.0 : -1.0;
    float2 wide = float2(0.42 * u.uRes.x / max(u.uRes.y, 1.0), 0.40);
    return side * wide * float2(sin(t * 1.3 + 0.6 * sin(t * 0.7)), sin(t * 0.9 + 1.7));
}

inline float2 ribbonCurve(
    constant CommonUniforms& u,
    constant RibbonUniforms& r,
    texture2d<float> uAudio,
    sampler samp,
    float t,
    float copy
) {
    int shape = int(r.uLineA.x + 0.5);
    float amp = r.uLineA.z;
    float radius = r.uLineA.w;
    float phase = r.uLineB.w + u.uTime * r.uLineB.y;
    float2 s = mix(softSample(uAudio, samp, t), softSample(uAudio, samp, t - 0.9), smoothstep(0.9, 1.0, t));
    float mono = (s.x + s.y) * 0.5;
    float a = t * TAU;
    float2 p;

    if (shape == 0) {
        float4 wv = waveSample(uAudio, samp, t);
        float env = smoothstep(0.0, 0.03, t) * smoothstep(1.0, 0.97, t);
        float side = r.uLineA.y < 1.5 ? 0.0 : (copy < 0.5 ? 1.0 : -1.0);
        float val = r.uLineA.y < 1.5 ? (wv.x + wv.y) * 0.5 : (copy < 0.5 ? wv.x : wv.y);
        return float2((t - 0.5) * u.uRes.x / max(u.uRes.y, 1.0), val * amp * env + radius * side);
    } else if (shape == 1) {
        p = (radius + mono * amp) * float2(cos(a), sin(a));
    } else if (shape == 2) {
        p = s * amp + radius * float2(cos(a), sin(a * 2.0) * 0.7);
    } else if (shape == 3) {
        p = float2(radius * t, mono * amp * sin(t * 3.14159));
    } else if (shape == 4) {
        float turns = a * max(r.uLineB.z, 1.0);
        p = (radius * t + mono * amp * t) * float2(cos(turns), sin(turns));
    } else if (shape == 5) {
        p = (radius * (0.65 + 0.35 * cos(a * r.uLineB.z + u.uTime * 0.6)) + mono * amp) * float2(cos(a), sin(a));
    } else if (shape == 6) {
        float x = (t - 0.5) * 2.4;
        float y = radius * sin(x * 2.1 + u.uTime * 0.7 + copy) + 0.5 * radius * sin(x * 4.3 - u.uTime * 1.1 + copy * 2.0);
        return rotMat(0.35 * sin(u.uTime * 0.13 + copy)) * float2(x, y + mono * amp);
    } else if (shape == 7) {
        return r.uAnchor.xy + rotMat(phase + copy * TAU * 0.5 / max(r.uLineA.y, 1.0)) * float2((t - 0.5) * 3.2, mono * amp);
    } else if (shape == 8) {
        float id = copy / max(r.uLineA.y, 1.0);
        float reach = radius + amp * (0.35 + 1.1 * waveSample(uAudio, samp, abs(id * 2.0 - 1.0) * 0.5).z) * (0.7 + 0.6 * hash21(float2(copy, 3.0)));
        float bend = t * t * (0.55 * sin(u.uTime * 1.1 + copy * 2.4) + 0.30 * sin(t * 9.0 + copy * 5.1 - u.uTime * 2.0));
        float dir = id * TAU + phase + bend * r.uLineB.z;
        return r.uAnchor.xy + mix(radius, reach, t) * float2(1.25 * cos(dir), sin(dir));
    } else if (shape == 9) {
        float2 from = ribbonOrbit(u, r, 0.0);
        float2 to = ribbonOrbit(u, r, 1.0);
        float2 d = to - from;
        float2 n = normalize(float2(-d.y, d.x) + 1e-5);
        float tick = floor(u.uTime * 20.0) + copy * 7.0;
        float j = 0.0, k = 6.0, g = 1.0;
        for (int i = 0; i < 4; i++) {
            float c = t * k, f = fract(c);
            j += g * (mix(hash21(float2(floor(c), tick)), hash21(float2(floor(c) + 1.0, tick)), f) - 0.5);
            k *= 2.3; g *= 0.55;
        }
        return from + d * t + n * j * amp * sin(t * 3.14159) * (0.4 + u.uBand.w * 1.4);
    } else {
        float size = radius * (1.0 + 0.5 * u.uBand.x);
        return ribbonOrbit(u, r, copy) + size * float2(cos(a), sin(a));
    }
    return r.uAnchor.xy + rotMat(phase + copy * TAU / max(r.uLineA.y, 1.0)) * p;
}

vertex RibbonOut ribbonVertex(
    uint vid [[vertex_id]],
    uint iid [[instance_id]],
    constant CommonUniforms& u [[buffer(0)]],
    constant RibbonUniforms& r [[buffer(1)]],
    texture2d<float> uAudio [[texture(0)]],
    sampler samp [[sampler(0)]]
) {
    uint corner = vid % 6;
    float seg = float(vid / 6);
    float along = (corner == 0 || corner == 1 || corner == 3) ? 0.0 : 1.0;
    float side = (corner == 0 || corner == 2 || corner == 5) ? -1.0 : 1.0;
    float copy = float(iid);

    float dt = 1.0 / max(r.uPoints.x, 1.0);
    float t = (seg + along) * dt;
    float2 here = ribbonCurve(u, r, uAudio, samp, t, copy);
    float2 nextP = ribbonCurve(u, r, uAudio, samp, min(t + dt, 1.0), copy);
    float2 prevP = ribbonCurve(u, r, uAudio, samp, max(t - dt, 0.0), copy);
    float2 tangent = nextP - prevP;
    float len = length(tangent);
    float2 normal = len > 1e-6 ? float2(-tangent.y, tangent.x) / len : float2(0.0, 1.0);

    float taper = (r.uLineA.x > 7.5 && r.uLineA.x < 8.5) ? (1.0 - 0.75 * t) : 1.0;
    float halfW = max(r.uLineB.x * taper, 1.5 / max(u.uRes.y, 1.0));
    float2 p = here + normal * side * halfW;

    RibbonOut out;
    out.position = float4(p * 2.0 * float2(u.uRes.y / max(u.uRes.x, 1.0), 1.0), 0.0, 1.0);
    out.vAcross = float2(side, t);
    out.vCopy = copy;
    return out;
}

fragment float4 ribbonFragment(
    RibbonOut in [[stage_in]],
    constant CommonUniforms& u [[buffer(0)]],
    constant RibbonUniforms& r [[buffer(1)]]
) {
    float d = abs(in.vAcross.x);
    float3 c = paletteLookup(u, r.uInk.x + in.vAcross.y * r.uInk.y + in.vCopy * r.uInk.y * 0.37);
    float crisp = smoothstep(1.0, 0.45, d);
    float tube = exp(-d * d * 4.0) * smoothstep(1.0, 0.75, d);
    float a = mix(crisp, tube, r.uInk.w);
    c = mix(c, float3(1.0), 0.35 * r.uInk.w * smoothstep(0.4, 0.0, d));
    return float4(c * r.uInk.z * a, a);
}

// MARK: - Present (exposure, bloom, vignette, dither)

fragment float4 presentFragment(
    QuadOut in [[stage_in]],
    constant CommonUniforms& u [[buffer(0)]],
    constant PresentUniforms& p [[buffer(1)]],
    texture2d<float> uPrev [[texture(1)]],
    sampler samp [[sampler(0)]]
) {
    float3 c = samplePrev(uPrev, samp, in.vUv).rgb;
    if (p.uLook.y > 0.0) {
        float2 px = 2.5 / max(u.uRes, float2(1.0));
        float3 b = float3(0.0);
        for (int i = 0; i < 8; i++) {
            float a = float(i) * TAU / 8.0;
            b += samplePrev(uPrev, samp, in.vUv + float2(cos(a), sin(a)) * px * ((i % 2 == 0) ? 1.0 : 2.4)).rgb;
        }
        c += b / 8.0 * p.uLook.y;
    }
    if (p.uLook.w > 0.0) {
        float l = max(c.r, max(c.g, c.b));
        float t = clamp(l, 0.0, 1.0) * 3.0;
        float3 ramp = mix(
            mix(u.uPal0.rgb, u.uPal1.rgb, clamp(t, 0.0, 1.0)),
            mix(u.uPal2.rgb, u.uPal3.rgb, clamp(t - 2.0, 0.0, 1.0)),
            clamp(t - 1.0, 0.0, 1.0)
        );
        c = mix(c, ramp, p.uLook.w);
    }
    if (p.uLook.x > 0.0) c = 1.0 - exp(-c * p.uLook.x);
    float2 v = in.vUv - 0.5;
    c *= 1.0 - p.uLook.z * dot(v, v) * 1.6;
    c += (hash21(in.position.xy + fract(u.uTime)) - 0.5) / 255.0;
    return float4(c, 1.0);
}
