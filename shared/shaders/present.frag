// Last pass: feedback buffer to screen, with a little bloom, a vignette and dithering against banding.
in vec2 vUv;
out vec4 oColor;
uniform sampler2D uPrev;
uniform vec4 uLook;   // exposure, bloom, vignette, remap through the palette 0..1

void main() {
    vec3 c = texture(uPrev, vUv).rgb;
    if (uLook.y > 0.0) {
        vec2 px = 2.5 / uRes;
        vec3 b = vec3(0.0);
        for (int i = 0; i < 8; i++) {
            float a = float(i) * TAU / 8.0;
            b += texture(uPrev, vUv + vec2(cos(a), sin(a)) * px * (i % 2 == 0 ? 1.0 : 2.4)).rgb;
        }
        c += b / 8.0 * uLook.y;
    }
    if (uLook.w > 0.0) {
        float l = max(c.r, max(c.g, c.b));
        // A straight ramp, dark to bright, so the hottest part is always the core.
        float t = clamp(l, 0.0, 1.0) * 3.0;
        vec3 ramp = mix(mix(uPal0, uPal1, clamp(t, 0.0, 1.0)), mix(uPal2, uPal3, clamp(t - 2.0, 0.0, 1.0)), clamp(t - 1.0, 0.0, 1.0));
        c = mix(c, ramp, uLook.w);
    }
    // Exposure 0 shows the colours exactly as drawn.
    if (uLook.x > 0.0) c = 1.0 - exp(-c * uLook.x);
    vec2 v = vUv - 0.5;
    c *= 1.0 - uLook.z * dot(v, v) * 1.6;
    c += (hash(gl_FragCoord.xy + fract(uTime)) - 0.5) / 255.0;
    oColor = vec4(c, 1.0);
}
