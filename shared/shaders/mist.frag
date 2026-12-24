// Ocean Mist / Fire Storm: bars that evaporate. Each frame lifts and blurs the last one, then new light is laid at the base.
in vec2 vUv;
out vec4 oColor;
uniform sampler2D uPrev;
uniform vec4 uBars;   // bar count, gap, rise per frame (screen heights), turbulence
uniform vec4 uFade;   // decay, unused, sideways blur (pixels), black floor

void main() {
    vec2 px = 1.0 / uRes;
    float sway = sin(vUv.y * 9.0 + uTime * 1.3 + vUv.x * 5.0) + sin(vUv.y * 17.0 - uTime * 2.1 + vUv.x * 11.0) * 0.5;
    vec2 uv = vUv - vec2(sway * uBars.w * vUv.y, uBars.z) * uStep;
    float s = uFade.z * (0.4 + vUv.y);
    vec3 c = texture(uPrev, uv).rgb * 0.40
           + texture(uPrev, uv + vec2(px.x * s, 0.0)).rgb * 0.22 + texture(uPrev, uv - vec2(px.x * s, 0.0)).rgb * 0.22
           + texture(uPrev, uv - vec2(0.0, px.y * s)).rgb * 0.16;
    c = max(c * pow(uFade.x, uStep) - uFade.w * uStep, 0.0) * step(0.0, uv.y);

    float x = vUv.x * uBars.x;
    float body = smoothstep(uBars.y * 0.5, uBars.y * 0.5 + 0.15, fract(x)) * smoothstep(1.0 - uBars.y * 0.5, 0.85 - uBars.y * 0.5, fract(x));
    float level = bar((floor(x) + 0.5) / uBars.x).x * 0.72;
    float inside = smoothstep(level, level * 0.6, vUv.y) * step(0.01, level);
    vec3 ink = mix(uPal0, uPal1, smoothstep(0.0, 0.5, vUv.y / max(level, 0.01)));
    ink = mix(ink, uPal2, smoothstep(0.5, 1.0, vUv.y / max(level, 0.01)) * uBand.w);
    c = max(c, ink * inside * body * (0.55 + 0.45 * level));
    c += uPal3 * uBeat * 0.05 * exp(-vUv.y * 14.0) * uStep;
    oColor = vec4(c, 1.0);
}
