// Pass 1: last frame, moved and faded. Repeating this is what draws the trails.
in vec2 vUv;
out vec4 oColor;
uniform sampler2D uPrev;
uniform vec4 uWarpA;   // zoom per frame, rotate, twist by radius, kaleidoscope sectors (0 = off)
uniform vec4 uWarpB;   // flow amount, flow scale, ripple amount, ripple frequency
uniform vec4 uFade;    // decay per frame, hue drift per frame, blur 0..1, black floor
uniform vec2 uDrift;   // constant slide, in screen heights per frame

void main() {
    vec2 aspect = vec2(uRes.x / uRes.y, 1.0);
    vec2 p = (vUv - 0.5) * aspect;

    float r = length(p);
    float kick = 1.0 + uBeat * 1.5;

    if (uWarpA.w > 0.5) {
        // Pull each point slightly toward its mirrored twin: symmetry builds up without hard seams.
        float sector = TAU / uWarpA.w;
        float a = atan(p.y, p.x) + uTime * 0.05;
        float m = abs(mod(a, sector) - sector * 0.5) + floor(a / sector) * sector + sector * 0.5;
        vec2 q = r * vec2(cos(m - uTime * 0.05), sin(m - uTime * 0.05));
        p = mix(p, q, 0.08 * uStep);
    }

    float angle = (uWarpA.y * kick + uWarpA.z * (r - 0.35) * (0.6 + uBand.x)) * uStep;
    p = rot(angle) * p;
    p /= pow(uWarpA.x + (uWarpA.x - 1.0) * uBeat * 1.5, uStep);

    p += uWarpB.x * uStep * vec2(sin(p.y * uWarpB.y + uTime * 0.71) + 0.5 * sin(p.y * uWarpB.y * 2.3 - uTime * 1.13),
                                 cos(p.x * uWarpB.y - uTime * 0.83) + 0.5 * cos(p.x * uWarpB.y * 1.9 + uTime * 0.97));
    p += normalize(p + 1e-5) * sin(r * uWarpB.w - uTime * 3.0) * uWarpB.z * (0.3 + uBand.x) * uStep;
    p += uDrift * uStep;

    vec2 uv = p / aspect + 0.5;
    vec2 px = 1.0 / uRes;
    vec3 c = texture(uPrev, uv).rgb;
    if (uFade.z > 0.0) {
        vec3 n = texture(uPrev, uv + vec2(px.x, 0.0)).rgb + texture(uPrev, uv - vec2(px.x, 0.0)).rgb
               + texture(uPrev, uv + vec2(0.0, px.y)).rgb + texture(uPrev, uv - vec2(0.0, px.y)).rgb;
        c = mix(c, n * 0.25, uFade.z);
    }
    // Nothing flows in from outside the frame.
    vec2 edge = smoothstep(vec2(0.0), px * 2.0, uv) * smoothstep(vec2(0.0), px * 2.0, 1.0 - uv);
    c *= edge.x * edge.y;
    c = max(hueShift(c, uFade.y * uStep), 0.0) * pow(uFade.x, uStep);
    oColor = vec4(max(c - uFade.w * uStep, 0.0), 1.0);
}
