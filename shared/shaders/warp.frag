// Pass 1: the last committed frame, moved and faded. Repeating this is what draws the trails.
// uStep is the time since that commit, so motion stays smooth between the 30 commits per second.
in vec2 vUv;
out vec4 oColor;
uniform sampler2D uPrev;
uniform vec4 uWarpA;   // zoom per frame, rotate, twist by radius, kaleidoscope sectors (0 = off)
uniform vec4 uWarpB;   // flow amount, flow scale, ripple amount, ripple frequency
uniform vec4 uWarpC;   // mirror (0 off, 1 left-right, 2 four-way), zigzag amount, zigzag teeth, tiles (0 = off)
uniform vec4 uFade;    // decay per frame, hue drift per frame, blur 0..1, black floor
uniform vec4 uBack;    // background colour, how fast the picture sinks into it per frame
uniform vec4 uPlace;   // centre of the motion (screen heights), constant slide per frame

float tri(float x) { return abs(fract(x) - 0.5) * 2.0; }

void main() {
    vec2 aspect = vec2(uRes.x / uRes.y, 1.0);
    vec2 p = (vUv - 0.5) * aspect;

    if (uWarpC.x > 0.5) p.x = abs(p.x);
    if (uWarpC.x > 1.5) p.y = abs(p.y);
    p -= uPlace.xy;
    float r = length(p);

    if (uWarpA.w > 0.5) {
        float sector = TAU / uWarpA.w;
        float a = atan(p.y, p.x);
        float m = abs(mod(a, sector) - sector * 0.5) + floor(a / sector) * sector + sector * 0.5;
        p = mix(p, r * vec2(cos(m), sin(m)), 0.10 * min(uStep, 2.0));
    }

    float kick = 1.0 + uBeat;
    p = rot((uWarpA.y * kick + uWarpA.z * exp(-r * 2.2) * (0.6 + uBand.x)) * uStep) * p;
    p /= pow(uWarpA.x + (uWarpA.x - 1.0) * uBeat, uStep);
    p += uWarpB.x * uStep * vec2(sin(p.y * uWarpB.y + uTime * 0.71) + 0.5 * sin(p.y * uWarpB.y * 2.3 - uTime * 1.13),
                                 cos(p.x * uWarpB.y - uTime * 0.83) + 0.5 * cos(p.x * uWarpB.y * 1.9 + uTime * 0.97));
    p += normalize(p + 1e-5) * sin(r * uWarpB.w - uTime * 3.0) * uWarpB.z * (0.3 + uBand.x) * uStep;
    p.x /= 1.0 + uWarpC.y * (tri(p.y * uWarpC.z) - 0.25) * uStep;
    p += uPlace.zw * uStep + uPlace.xy;

    vec2 uv = p / aspect + 0.5;
    if (uWarpC.w > 0.5) {
        // A shrunken copy of the whole picture leaks into every tile.
        vec2 cell = fract(vUv * uWarpC.w * vec2(1.0, aspect.y / aspect.x));
        oColor = vec4(mix(texture(uPrev, uv).rgb, texture(uPrev, cell).rgb, 1.0 - pow(0.93, uStep)), 1.0);
        oColor.rgb = mix(oColor.rgb, uBack.rgb, 1.0 - pow(1.0 - uBack.a, uStep));
        return;
    }

    vec2 px = 1.0 / uRes;
    vec3 c = texture(uPrev, uv).rgb;
    if (uFade.z > 0.0) {
        vec3 n = texture(uPrev, uv + vec2(px.x, 0.0)).rgb + texture(uPrev, uv - vec2(px.x, 0.0)).rgb
               + texture(uPrev, uv + vec2(0.0, px.y)).rgb + texture(uPrev, uv - vec2(0.0, px.y)).rgb;
        c = mix(c, n * 0.25, min(uFade.z * uStep * 0.5, 0.8));
    }
    c = max(hueShift(c, uFade.y * uStep), 0.0) * pow(uFade.x, uStep);
    c = max(c - uFade.w * uStep, 0.0);
    c = mix(c, uBack.rgb, 1.0 - pow(1.0 - uBack.a, uStep));
    // Whatever would flow in from outside the frame is background.
    vec2 inside = step(vec2(0.0), uv) * step(uv, vec2(1.0));
    oColor = vec4(mix(uBack.rgb, c, inside.x * inside.y), 1.0);
}
